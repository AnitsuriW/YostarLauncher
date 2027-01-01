const crypto = require('crypto')
const fs = require('fs')
const http = require('http')
const https = require('https')
const path = require('path')
const {pipeline} = require('stream/promises')

const exists = file => fs.existsSync(file)
const mkdir = dir => fs.mkdirSync(dir, {recursive: true})
const TRANSIENT_FS_CODES = new Set(['EPERM', 'EBUSY', 'EACCES'])
const TRANSIENT_NET_CODES = new Set([
  'ECONNRESET', 'ECONNREFUSED', 'ETIMEDOUT', 'EPIPE', 'EAI_AGAIN',
  'ENOTFOUND', 'ENETUNREACH', 'EHOSTUNREACH', 'ECONNABORTED', 'UND_ERR_SOCKET'
])

function sleep(ms, signal) {
  if (signal && signal.aborted) return Promise.reject(Error('paused'))
  const delay = Math.max(0, ms)
  return new Promise((resolve, reject) => {
    const onAbort = () => {
      clearTimeout(timer)
      reject(Error('paused'))
    }
    const timer = setTimeout(() => {
      if (signal) signal.removeEventListener('abort', onAbort)
      resolve()
    }, delay)
    if (signal) signal.addEventListener('abort', onAbort, {once: true})
  })
}

function sleepSync(ms) {
  if (ms <= 0) return
  try {
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms)
  } catch (_) {
    const end = Date.now() + ms
    while (Date.now() < end) {}
  }
}

function writeCriticalJson(file, data, retries = 5) {
  const payload = JSON.stringify(data)
  const dir = path.dirname(file)
  mkdir(dir)
  let lastError = null
  for (let attempt = 0; attempt <= retries; attempt++) {
    const tmp = `${file}.${process.pid}.${attempt}.new`
    try {
      if (exists(tmp)) fs.unlinkSync(tmp)
      fs.writeFileSync(tmp, payload, {flag: 'wx'})
      fs.renameSync(tmp, file)
      return
    } catch (error) {
      lastError = error
      try { if (exists(tmp)) fs.unlinkSync(tmp) } catch (_) {}
      if (!TRANSIENT_FS_CODES.has(error && error.code) || attempt === retries) {
        throw error
      }
      sleepSync(30 * (attempt + 1))
    }
  }
  throw lastError
}

function computeManifestHash(files) {
  const normalized = (files || [])
    .map(item => [
      String(item.path || '').replace(/\\/g, '/').replace(/^\//, '').toLowerCase(),
      String(item.size || ''),
      String(item.hash || '')
    ])
    .sort((a, b) => (a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0))
  return crypto.createHash('sha256').update(JSON.stringify(normalized)).digest('hex')
}

function writeFinalResult(outputFile, data, retries = 5) {
  const finalFile = outputFile + '.final'
  let delivered = false
  try {
    writeCriticalJson(finalFile, data, retries)
    delivered = true
  } catch (_) {}
  try {
    writeCriticalJson(outputFile, data, 1)
    delivered = true
  } catch (_) {}
  return delivered
}

function monotonicMs() {
  return Number(process.hrtime.bigint()) / 1e6
}

function createProgressReporter(outputFile, minIntervalMs = 250, meta = {}) {
  const runId = meta && meta.runId ? String(meta.runId) : ''
  let lastSentAt = 0
  let lastAttemptAt = 0
  let nextRetryAt = 0
  let consecutiveFailures = 0
  let lastState = ''
  let pending = null
  let tempSeq = 0
  let msgSeq = 0
  let stopped = false
  let flushTimer = null

  function clearFlushTimer() {
    if (flushTimer) {
      clearTimeout(flushTimer)
      flushTimer = null
    }
  }

  function scheduleFlush(delayMs) {
    if (stopped || flushTimer || !pending) return
    flushTimer = setTimeout(() => {
      flushTimer = null
      if (!stopped && pending) tryPublish(pending)
    }, Math.max(20, delayMs))
    if (flushTimer.unref) flushTimer.unref()
  }

  function decorate(snapshot) {
    msgSeq++
    const out = Object.assign({}, snapshot, {seq: msgSeq})
    if (runId && !out.runId) out.runId = runId
    return out
  }

  function tryPublish(snapshot) {
    if (stopped) return false
    const now = Date.now()
    lastAttemptAt = now
    const tmp = `${outputFile}.${process.pid}.${(++tempSeq) & 0xffff}.progress.new`
    try {
      fs.writeFileSync(tmp, JSON.stringify(snapshot), {flag: 'w'})
      fs.renameSync(tmp, outputFile)
      lastSentAt = now
      consecutiveFailures = 0
      nextRetryAt = 0
      lastState = snapshot.state
      pending = null
      clearFlushTimer()
      return true
    } catch (error) {
      try { if (exists(tmp)) fs.unlinkSync(tmp) } catch (_) {}
      consecutiveFailures++
      const backoffMs = Math.min(5000, Math.max(50, minIntervalMs) * Math.pow(2, Math.min(consecutiveFailures - 1, 4)))
      nextRetryAt = now + backoffMs
      // Non-fatal: keep latest snapshot in memory and schedule a bounded idle flush.
      pending = snapshot
      scheduleFlush(backoffMs)
      return false
    }
  }

  return {
    report(snapshot, force = false) {
      if (stopped) return false
      const payload = decorate(snapshot)
      pending = payload
      const now = Date.now()
      if (now < nextRetryAt) {
        scheduleFlush(nextRetryAt - now)
        return false
      }
      if (!force && lastState === payload.state && now - lastSentAt < minIntervalMs) {
        scheduleFlush(minIntervalMs - (now - lastSentAt))
        return false
      }
      return tryPublish(payload)
    },
    flush() {
      if (stopped || !pending) return false
      const now = Date.now()
      if (now < nextRetryAt) {
        scheduleFlush(nextRetryAt - now)
        return false
      }
      return tryPublish(pending)
    },
    stop() {
      stopped = true
      pending = null
      clearFlushTimer()
    },
    getLast() {
      return pending
    },
    getSeq() {
      return msgSeq
    }
  }
}

function secureUrl(value) {
  const url = new URL(value)
  if (url.protocol !== 'https:' || url.username || url.password) throw Error('network')
  return url
}

function isRetryableMetadataError(error) {
  if (!error) return false
  if (error.message === 'paused' || error.name === 'AbortError') return false
  const status = typeof error.httpStatus === 'number'
    ? error.httpStatus
    : (error.response && typeof error.response.status === 'number' ? error.response.status : null)
  if (status !== null) {
    return status === 408 || status === 429 || status >= 500
  }
  if (error.code && TRANSIENT_NET_CODES.has(error.code)) return true
  const msg = String(error.message || '').toLowerCase()
  return msg === 'network' || msg.includes('timeout') || msg.includes('socket') ||
    msg.includes('econnreset') || msg.includes('etimedout') || msg.includes('enotfound')
}

async function retryMetadata(fn, signal, options = {}) {
  const attempts = options.attempts || 3
  const delays = options.delays || [1000, 3000]
  const jitter = options.jitter != null ? options.jitter : 250
  const maxRetryWaitMs = options.maxRetryWaitMs != null ? options.maxRetryWaitMs : 60000
  let lastError = null
  for (let i = 0; i < attempts; i++) {
    if (signal && signal.aborted) throw Error('paused')
    try {
      return await fn()
    } catch (error) {
      lastError = error
      if (signal && signal.aborted) throw Error('paused')
      if (i === attempts - 1 || !isRetryableMetadataError(error)) throw error
      const headerRetryAfter = error && error.response && error.response.headers
        ? parseRetryAfterMs(error.response.headers['retry-after'])
        : 0
      const retryAfterMs = Math.max(error && error.retryAfterMs ? error.retryAfterMs : 0, headerRetryAfter)
      if (retryAfterMs > maxRetryWaitMs) {
        throw makeNetError('network', {rateLimitExceeded: true, retryAfterMs})
      }
      const base = delays[Math.min(i, delays.length - 1)]
      const extra = jitter > 0 ? Math.floor(Math.random() * jitter) : 0
      await sleep(Math.max(retryAfterMs, base + extra), signal)
    }
  }
  throw lastError
}

function parseRetryAfterMs(headerValue) {
  if (headerValue == null) return 0
  const raw = String(headerValue).trim()
  if (!raw) return 0
  if (/^\d+(?:\.\d+)?$/.test(raw)) {
    const ms = Math.ceil(Number(raw) * 1000)
    return Number.isFinite(ms) ? Math.max(1000, ms) : 0
  }
  const timestamp = Date.parse(raw)
  if (Number.isFinite(timestamp)) {
    return Math.max(1000, timestamp - Date.now())
  }
  return 0
}

function makeNetError(message, extra = {}) {
  const err = Error(message || 'network')
  Object.assign(err, extra)
  return err
}

function isConnectivityError(error) {
  if (!error) return false
  if (error.nonNodeError || error.fatalLocal) return false
  if (error.message === 'paused' || error.message === 'checksum' || error.message === 'size') return false
  if (error.code === 'ENOSPC' || TRANSIENT_FS_CODES.has(error.code)) return false
  if (typeof error.httpStatus === 'number') {
    return error.httpStatus === 408 || error.httpStatus === 429 || error.httpStatus >= 500
  }
  if (error.code && TRANSIENT_NET_CODES.has(error.code)) return true
  return error.message === 'network' || error.message === 'timeout'
}

function isHttpStatusHostHealthy(error) {
  if (!error) return false
  return error.nonNodeError === true || error.httpStatus === 401 ||
    error.httpStatus === 403 || error.httpStatus === 404 || error.httpStatus === 410
}

function defaultRequest(url, start, signal, redirects = 0, options = {}) {
  const connectTimeoutMs = options.connectTimeoutMs || 15000
  const responseTimeoutMs = options.responseTimeoutMs || 30000
  const allowInsecure = options.allowInsecure === true
  return new Promise((resolve, reject) => {
    let parsed
    try {
      parsed = allowInsecure ? new URL(url) : secureUrl(url)
    } catch (error) {
      reject(error)
      return
    }
    const transport = parsed.protocol === 'http:' && allowInsecure ? http : https
    let settled = false
    let connectTimer = null
    const clearConnect = () => {
      if (connectTimer) {
        clearTimeout(connectTimer)
        connectTimer = null
      }
    }
    const headers = {'Accept-Encoding': 'identity'}
    if (start) headers.Range = 'bytes=' + start + '-'
    const req = transport.get(
      parsed,
      {headers, signal},
      res => {
        clearConnect()
        if (res.statusCode >= 300 && res.statusCode < 400 && res.headers.location && redirects < 4) {
          settled = true
          res.resume()
          let nextUrl
          try {
            nextUrl = new URL(res.headers.location, url).href
          } catch (error) {
            res.destroy()
            reject(makeNetError('network', {code: 'EINVAL'}))
            return
          }
          resolve(defaultRequest(nextUrl, start, signal, redirects + 1, options))
        } else {
          settled = true
          resolve(res)
        }
      }
    )
    req.on('socket', socket => {
      if (!socket || !socket.connecting) return
      clearConnect()
      connectTimer = setTimeout(() => {
        if (!settled) req.destroy(makeNetError('network', {code: 'ETIMEDOUT', isTimeout: true, phase: 'connect'}))
      }, connectTimeoutMs)
      socket.once('connect', clearConnect)
      socket.once('close', clearConnect)
    })
    req.setTimeout(responseTimeoutMs, () => {
      clearConnect()
      if (!settled) req.destroy(makeNetError('network', {code: 'ETIMEDOUT', isTimeout: true, phase: 'response'}))
    })
    req.on('error', err => {
      clearConnect()
      if (!settled) reject(err)
    })
  })
}

function parseContentRange(header, expectedStart, expectedSize) {
  const match = /^bytes\s+(\d+)-(\d+)\/(\d+)$/i.exec(String(header || '').trim())
  if (!match) return null
  const from = Number(match[1])
  const to = Number(match[2])
  const total = Number(match[3])
  if (!Number.isSafeInteger(from) || !Number.isSafeInteger(to) || !Number.isSafeInteger(total)) return null
  if (from !== expectedStart) return null
  if (to !== expectedSize - 1) return null
  if (total !== expectedSize) return null
  return {from, to, total}
}

async function openWriteStreamWithRetry(target, flags, signal, retries = 3) {
  for (let attempt = 0; attempt <= retries; attempt++) {
    try {
      const stream = fs.createWriteStream(target, {flags})
      await new Promise((resolve, reject) => {
        stream.once('open', resolve)
        stream.once('error', reject)
      })
      return stream
    } catch (error) {
      if (error.code === 'ENOSPC') throw error
      if (!TRANSIENT_FS_CODES.has(error.code) || attempt === retries) {
        if (TRANSIENT_FS_CODES.has(error.code)) {
          error.fatalLocal = true
        }
        throw error
      }
      await sleep(100 * (attempt + 1), signal)
    }
  }
}

async function downloadFileResilient(options) {
  const {
    url,
    target,
    size,
    signal,
    limiter = null,
    requestFn = defaultRequest,
    idleTimeoutMs = 30000,
    onProgress = () => {},
    onReset = () => {}
  } = options

  let start = fs.statSync(target, {throwIfNoEntry: false})?.size || 0
  if (start > size) {
    fs.unlinkSync(target)
    start = 0
    onReset()
  }
  if (start === size && exists(target)) {
    onProgress(size)
    return {transferredBytes: 0}
  }
  mkdir(path.dirname(target))
  if (!size) {
    fs.writeFileSync(target, '')
    onProgress(0)
    return {transferredBytes: 0}
  }

  const res = await requestFn(url, start, signal)
  const status = res.statusCode

  if (status === 416) {
    const cr = String((res.headers && res.headers['content-range']) || '').trim()
    const totalMatch = /^bytes\s+\*\/(\d+)$/i.exec(cr)
    const serverTotal = totalMatch ? Number(totalMatch[1]) : null
    res.resume()
    const currentSize = fs.statSync(target, {throwIfNoEntry: false})?.size || 0
    if (currentSize === size && (serverTotal === null || serverTotal === size)) {
      onProgress(size)
      return {transferredBytes: 0}
    }
    if (currentSize > size || (serverTotal !== null && serverTotal === size)) {
      try { fs.unlinkSync(target) } catch (_) {}
      onReset()
    }
    throw makeNetError('network', {httpStatus: 416, nonNodeError: true})
  }

  if (status === 429 || status === 503) {
    const retryAfterMs = parseRetryAfterMs(res.headers && res.headers['retry-after'])
    res.destroy()
    throw makeNetError('network', {httpStatus: status, retryAfterMs, isRateLimit: status === 429})
  }

  if (status === 401 || status === 403 || status === 404 || status === 410) {
    res.destroy()
    throw makeNetError('network', {httpStatus: status, nonNodeError: true})
  }

  const contentEncoding = String((res.headers && res.headers['content-encoding']) || '').trim().toLowerCase()
  if (contentEncoding && contentEncoding !== 'identity') {
    res.destroy()
    throw makeNetError('network', {badEncoding: true, nonNodeError: true})
  }

  let useTempFull = false
  if (status === 200) {
    if (start > 0) {
      // Write full restart into a separate temp file so an interrupted 200 does not destroy a valid prefix.
      if (typeof options.verifyFile !== 'function') {
        res.destroy()
        throw makeNetError('checksum', {nonNodeError: true})
      }
      if (fs.statfsSync) {
        let lowSpace = false
        try {
          const disk = fs.statfsSync(path.dirname(target))
          if (disk.bavail * disk.bsize < size) lowSpace = true
        } catch (_) {}
        if (lowSpace) {
          res.destroy()
          const err = Error('space')
          err.code = 'ENOSPC'
          throw err
        }
      }
      useTempFull = true
      start = 0
      onReset()
    }
  } else if (status === 206) {
    if (!parseContentRange(res.headers && res.headers['content-range'], start, size)) {
      res.destroy()
      throw makeNetError('network', {httpStatus: 206, badRange: true, nonNodeError: true})
    }
  } else {
    res.destroy()
    throw makeNetError('network', {httpStatus: status})
  }

  let received = start
  let transferredBytes = 0
  onProgress(received)
  const writeTarget = useTempFull
    ? `${target}.yostar-${process.pid}-${Date.now().toString(36)}.tmp`
    : target
  let writer
  try {
    writer = await openWriteStreamWithRetry(writeTarget, start ? 'a' : 'w', signal)
  } catch (error) {
    res.destroy()
    throw error
  }

  let idleTimer = null
  let pausedForWait = false
  let idleFailed = false

  const clearIdle = () => {
    if (idleTimer) {
      clearTimeout(idleTimer)
      idleTimer = null
    }
  }
  const armIdle = () => {
    clearIdle()
    if (pausedForWait || !idleTimeoutMs || idleTimeoutMs <= 0) return
    idleTimer = setTimeout(() => {
      idleFailed = true
      const err = makeNetError('network', {code: 'ETIMEDOUT', isTimeout: true})
      res.destroy(err)
    }, idleTimeoutMs)
  }

  const throttle = async function* (source) {
    armIdle()
    try {
      for await (const chunk of source) {
        clearIdle()
        let offset = 0
        while (offset < chunk.length) {
          if (signal && signal.aborted) throw Error('paused')
          if (limiter && limiter.rate > 0) {
            const step = Math.max(256, Math.min(chunk.length - offset, Math.floor(limiter.rate / 4) || 256))
            const slice = chunk.subarray(offset, offset + step)
            pausedForWait = true
            try {
              await limiter.consume(slice.length, signal)
            } finally {
              pausedForWait = false
            }
            offset += slice.length
            received += slice.length
            transferredBytes += slice.length
            if (received > size) throw Error('size')
            onProgress(received)
            yield slice
          } else {
            const slice = offset === 0 ? chunk : chunk.subarray(offset)
            offset = chunk.length
            received += slice.length
            transferredBytes += slice.length
            if (received > size) throw Error('size')
            onProgress(received)
            yield slice
          }
        }
        armIdle()
      }
    } finally {
      clearIdle()
    }
  }

  try {
    await pipeline(res, throttle, writer, {signal})
  } catch (error) {
    clearIdle()
    if (useTempFull) {
      try { if (exists(writeTarget)) fs.unlinkSync(writeTarget) } catch (_) {}
    }
    if (idleFailed && (!error || error.message !== 'paused')) {
      throw makeNetError('network', {code: 'ETIMEDOUT', isTimeout: true})
    }
    if (signal && signal.aborted) throw Error('paused')
    if (error && TRANSIENT_FS_CODES.has(error.code)) {
      error.fatalLocal = true
    }
    throw error
  }

  if (received !== size) {
    if (useTempFull) {
      try { if (exists(writeTarget)) fs.unlinkSync(writeTarget) } catch (_) {}
    }
    throw makeNetError('network', {code: 'ECONNRESET'})
  }
  if (useTempFull) {
    try {
      if (signal && signal.aborted) throw Error('paused')
      const ok = await options.verifyFile(writeTarget)
      if (signal && signal.aborted) throw Error('paused')
      if (!ok) throw makeNetError('checksum', {nonNodeError: true})
      fs.renameSync(writeTarget, target)
    } catch (error) {
      try { if (exists(writeTarget)) fs.unlinkSync(writeTarget) } catch (_) {}
      if (signal && signal.aborted) throw Error('paused')
      if (error && TRANSIENT_FS_CODES.has(error.code)) {
        error.fatalLocal = true
      }
      throw error
    }
  }
  return {transferredBytes}
}

async function runDownloadQueue(options) {
  const {
    tasks,
    hosts,
    signal,
    downloadTask,
    verifyTask,
    probeHost = null,
    onAuthOrMissingRefresh = null,
    onStateChange = () => {},
    onTaskReset = () => {},
    maxConcurrency = 4,
    firstPassAttempts = 4,
    catchUpRounds = 2,
    catchUpAttemptsPerRound = 2,
    maxTotalAttempts = 8,
    retryBackoffMs = [1000, 2000, 4000],
    hostCooldownMs = 30000,
    offlineProbeDelaysMs = [2000, 5000, 10000, 20000, 30000],
    offlineBudgetMs = 10 * 60 * 1000
  } = options

  if (!tasks.length) return
  if (!hosts.length) throw Error('manifest')

  const queueAbort = new AbortController()
  const onParentAbort = () => queueAbort.abort()
  if (signal) {
    if (signal.aborted) throw Error('paused')
    signal.addEventListener('abort', onParentAbort, {once: true})
  }

  const hostState = hosts.map((host, index) => ({
    host,
    index,
    failures: 0,
    cooldownUntil: 0
  }))
  const hostRateLimits = new Map()
  let serviceRateLimitUntil = 0
  let addressVersion = 0
  let offlineWaitUsedMs = 0
  const hostBlockedUntil = h => Math.max(h.cooldownUntil || 0, hostRateLimits.get(h.host) || 0, serviceRateLimitUntil)

  let currentConcurrency = Math.min(maxConcurrency, tasks.length)
  let cleanCompletions = 0
  let lastDegradeAt = 0
  let consecutiveNetFailures = 0
  let offlineActive = false
  let offlinePromise = null
  let authRefreshAttempted = false
  let authRefreshPromise = null
  const recentOfflineHosts = new Map()

  function syncHosts(newHosts) {
    if (!Array.isArray(newHosts) || !newHosts.length) return
    const existing = new Map(hostState.map(h => [h.host, h]))
    hostState.length = 0
    for (let i = 0; i < newHosts.length; i++) {
      const host = newHosts[i]
      const prev = existing.get(host)
      hostState.push({
        host,
        index: i,
        failures: prev ? prev.failures : 0,
        cooldownUntil: prev ? prev.cooldownUntil : 0
      })
    }
  }

  async function tryMergedAuthRefresh(error) {
    if (!onAuthOrMissingRefresh) return false
    if (authRefreshPromise) return authRefreshPromise
    if (authRefreshAttempted) return false
    authRefreshAttempted = true
    authRefreshPromise = (async () => {
      try {
        const res = await onAuthOrMissingRefresh(error, queueAbort.signal)
        if (res === false) return false
        if (res && typeof res === 'object' && Array.isArray(res.hosts) && res.hosts.length) {
          syncHosts(res.hosts)
        }
        addressVersion++
        return true
      } catch (err) {
        if (err && (err.message === 'manifest' || err.message === 'paused' || err.rateLimitExceeded)) throw err
        return false
      } finally {
        authRefreshPromise = null
      }
    })()
    return authRefreshPromise
  }

  function pickHost(preferredIndex) {
    const now = monotonicMs()
    for (let offset = 0; offset < hostState.length; offset++) {
      const idx = (preferredIndex + offset) % hostState.length
      if (hostBlockedUntil(hostState[idx]) <= now) return hostState[idx]
    }
    let best = hostState[0]
    for (let i = 1; i < hostState.length; i++) {
      if (hostBlockedUntil(hostState[i]) < hostBlockedUntil(best)) best = hostState[i]
    }
    return best
  }

  function recordHostSuccess(entry, realNetworkSuccess = true) {
    entry.failures = 0
    entry.cooldownUntil = 0
    // Never clear hostRateLimits or serviceRateLimitUntil; server Retry-After must run its course.
    consecutiveNetFailures = 0
    if (realNetworkSuccess) {
      offlineWaitUsedMs = 0
    }
    cleanCompletions++
    if (currentConcurrency < maxConcurrency && monotonicMs() - lastDegradeAt >= 60000 && cleanCompletions >= 4) {
      currentConcurrency = Math.min(maxConcurrency, currentConcurrency * 2)
      cleanCompletions = 0
    }
  }

  function recordHostFailure(entry, error) {
    if (isHttpStatusHostHealthy(error)) return
    entry.failures++
    consecutiveNetFailures++
    cleanCompletions = 0
    if (error && error.retryAfterMs > 0) {
      const until = monotonicMs() + error.retryAfterMs
      hostRateLimits.set(entry.host, Math.max(hostRateLimits.get(entry.host) || 0, until))
      if (error.isRateLimit) {
        serviceRateLimitUntil = Math.max(serviceRateLimitUntil, until)
      }
    } else {
      const now = monotonicMs()
      const healthyOthers = hostState.some(h => h !== entry && hostBlockedUntil(h) <= now && h.failures < 2)
      if (entry.failures >= 2 && healthyOthers) {
        entry.cooldownUntil = now + hostCooldownMs
      }
    }
    if (error && (error.isTimeout || error.isRateLimit || consecutiveNetFailures >= 3)) {
      if (currentConcurrency > 1) {
        currentConcurrency = currentConcurrency >= 4 ? 2 : 1
        lastDegradeAt = monotonicMs()
      }
    }
  }

  function shouldEnterOffline(task, error, activeCount) {
    if (!isConnectivityError(error)) return false
    if (error.isRateLimit || error.httpStatus === 429 || error.retryAfterMs > 0) return false
    if (error.httpStatus === 503 && hostState.length > 1 && consecutiveNetFailures < 2) return false
    const now = monotonicMs()
    const hostKey = task.lastHost || String(task.lastHostIndex)
    recentOfflineHosts.set(hostKey, now)
    for (const [key, ts] of recentOfflineHosts) {
      if (now - ts > 65000) recentOfflineHosts.delete(key)
    }
    const allHostsHit = recentOfflineHosts.size >= hostState.length
    if (allHostsHit && consecutiveNetFailures >= Math.max(2, hostState.length)) {
      return true
    }
    return false
  }

  async function waitForNetworkRecovery(probeUrlBuilder) {
    if (offlinePromise) return offlinePromise
    offlineActive = true
    onStateChange('waiting')
    const startedAt = monotonicMs()
    let probeIndex = 0

    offlinePromise = (async () => {
      try {
        while (true) {
          if (queueAbort.signal.aborted) throw Error('paused')
          const totalElapsed = offlineWaitUsedMs + (monotonicMs() - startedAt)
          if (totalElapsed >= offlineBudgetMs) {
            throw makeNetError('network', {offlineExhausted: true})
          }
          const delay = offlineProbeDelaysMs[Math.min(probeIndex, offlineProbeDelaysMs.length - 1)]
          probeIndex++
          await sleep(Math.min(delay, Math.max(50, offlineBudgetMs - totalElapsed)), queueAbort.signal)
          if (queueAbort.signal.aborted) throw Error('paused')
          if (offlineWaitUsedMs + (monotonicMs() - startedAt) >= offlineBudgetMs) {
            throw makeNetError('network', {offlineExhausted: true})
          }
          const remainingBudgetMs = Math.max(0, offlineBudgetMs - (offlineWaitUsedMs + (monotonicMs() - startedAt)))
          if (remainingBudgetMs <= 0) {
            throw makeNetError('network', {offlineExhausted: true})
          }
          const ok = await probeAnyHost(probeUrlBuilder, remainingBudgetMs)
          if (offlineWaitUsedMs + (monotonicMs() - startedAt) >= offlineBudgetMs) {
            throw makeNetError('network', {offlineExhausted: true})
          }
          if (ok) {
            offlineWaitUsedMs += monotonicMs() - startedAt
            recentOfflineHosts.clear()
            consecutiveNetFailures = 0
            for (const h of hostState) {
              h.failures = 0
              h.cooldownUntil = 0
            }
            // Never clear hostRateLimits or serviceRateLimitUntil here.
            currentConcurrency = 1
            lastDegradeAt = monotonicMs()
            offlineActive = false
            onStateChange('downloading')
            return
          }
        }
      } finally {
        offlinePromise = null
        offlineActive = false
      }
    })()

    return offlinePromise
  }

  async function probeAnyHost(probeUrlBuilder, remainingBudgetMs = 5000) {
    const now = monotonicMs()
    const probeTimeoutMs = Math.max(500, Math.min(5000, Math.floor(remainingBudgetMs)))
    if (remainingBudgetMs <= 0) return false
    for (const entry of hostState) {
      if (queueAbort.signal.aborted) throw Error('paused')
      // Respect active server Retry-After limits even during probes.
      const rlUntil = Math.max(hostRateLimits.get(entry.host) || 0, serviceRateLimitUntil)
      if (rlUntil > now) continue
      try {
        if (probeHost) {
          if (await probeHost(entry.host, queueAbort.signal, probeTimeoutMs)) return true
        } else if (probeUrlBuilder) {
          const url = probeUrlBuilder(entry.host)
          const res = await defaultRequest(url, 0, queueAbort.signal, 0, {
            connectTimeoutMs: probeTimeoutMs,
            responseTimeoutMs: probeTimeoutMs,
            allowInsecure: options.allowInsecure === true
          })
          if (res.statusCode === 429 || res.statusCode === 503) {
            const ra = parseRetryAfterMs(res.headers && res.headers['retry-after'])
            if (ra > 0) {
              const until = monotonicMs() + ra
              hostRateLimits.set(entry.host, Math.max(hostRateLimits.get(entry.host) || 0, until))
              if (res.statusCode === 429) {
                serviceRateLimitUntil = Math.max(serviceRateLimitUntil, until)
              }
            }
            res.destroy()
            continue
          }
          res.destroy()
          if (res.statusCode >= 200 && res.statusCode < 400) {
            return true
          }
        }
      } catch (error) {
        if (queueAbort.signal.aborted) throw Error('paused')
      }
    }
    return false
  }

  function isFatalError(error) {
    if (!error) return false
    if (signal && signal.aborted) return true
    if (error.message === 'paused' || error.message === 'path' || error.message === 'manifest') return true
    if (error.code === 'ENOSPC' || error.message === 'space') return true
    if (error.fatalLocal) return true
    if (error.rateLimitExceeded) return true
    return false
  }

  async function runRound(roundTasks, maxAttemptsInRound, probeUrlBuilder) {
    const ready = roundTasks.map(t => ({task: t, roundAttempts: 0, readyAt: 0}))
    const failed = []
    let active = 0
    let fatalError = null

    await new Promise((resolve, reject) => {
      let wakeTimer = null
      let done = false

      const clearWake = () => {
        if (wakeTimer) {
          clearTimeout(wakeTimer)
          wakeTimer = null
        }
      }
      const finish = err => {
        if (done) return
        done = true
        clearWake()
        if (err) reject(err)
        else resolve()
      }

      const schedule = () => {
        if (done) return
        if (fatalError) {
          if (active === 0) finish(fatalError)
          return
        }
        if (signal && signal.aborted) {
          if (active === 0) finish(Error('paused'))
          return
        }
        if (offlineActive) return

        const now = monotonicMs()
        const soonestBlocked = Math.min(...hostState.map(hostBlockedUntil))
        if (ready.length > 0 && soonestBlocked > now && active === 0) {
          const waitRemaining = soonestBlocked - now
          if (waitRemaining > offlineBudgetMs) {
            if (!fatalError) fatalError = makeNetError('network', {rateLimitExceeded: true})
            finish(fatalError)
            return
          }
          clearWake()
          wakeTimer = setTimeout(() => {
            wakeTimer = null
            schedule()
          }, Math.max(20, waitRemaining))
          return
        }
        while (active < currentConcurrency && ready.length > 0 && !offlineActive && !fatalError) {
          const loopNow = monotonicMs()
          if (hostState.every(h => hostBlockedUntil(h) > loopNow)) {
            if (active === 0) {
              const rem = Math.min(...hostState.map(hostBlockedUntil)) - loopNow
              if (rem > offlineBudgetMs) {
                if (!fatalError) fatalError = makeNetError('network', {rateLimitExceeded: true})
                finish(fatalError)
                return
              }
              clearWake()
              wakeTimer = setTimeout(() => { wakeTimer = null; schedule() }, Math.max(20, rem))
            }
            break
          }
          let pickIdx = -1
          let soonest = Infinity
          for (let i = 0; i < ready.length; i++) {
            if (ready[i].readyAt <= loopNow) {
              pickIdx = i
              break
            }
            if (ready[i].readyAt < soonest) soonest = ready[i].readyAt
          }
          if (pickIdx < 0) {
            clearWake()
            wakeTimer = setTimeout(() => {
              wakeTimer = null
              schedule()
            }, Math.max(20, soonest - loopNow))
            break
          }

          const item = ready.splice(pickIdx, 1)[0]
          const hostEntry = pickHost(item.task.nextHostIndex || 0)
          const reqAddressVersion = addressVersion
          item.task.lastHost = hostEntry.host
          item.task.lastHostIndex = hostEntry.index
          item.task.nextHostIndex = (hostEntry.index + 1) % hostState.length
          // Every actual resource request consumes budget BEFORE dispatch.
          item.roundAttempts++
          item.task.totalAttempts = (item.task.totalAttempts || 0) + 1
          active++

          ;(async () => {
            try {
              const dlResult = await downloadTask(item.task, hostEntry.host, queueAbort.signal)
              const ok = await verifyTask(item.task)
              if (!ok) {
                try { if (exists(item.task.target)) fs.unlinkSync(item.task.target) } catch (_) {}
                onTaskReset(item.task)
                throw makeNetError('checksum', {nonNodeError: true})
              }
              const realNetworkSuccess = !dlResult || typeof dlResult !== 'object'
                ? true
                : dlResult.transferredBytes > 0
              recordHostSuccess(hostEntry, realNetworkSuccess)
            } catch (error) {
              if (fatalError) {
                return
              }
              if (isFatalError(error)) {
                if (!fatalError) {
                  fatalError = (signal && signal.aborted) ? Error('paused') : error
                  queueAbort.abort()
                }
                return
              }
              recordHostFailure(hostEntry, error)

              const canRetry = item.roundAttempts < maxAttemptsInRound && item.task.totalAttempts < maxTotalAttempts
              const hasTotalBudget = item.task.totalAttempts < maxTotalAttempts

              if (error && (error.httpStatus === 401 || error.httpStatus === 403 || error.httpStatus === 404 || error.httpStatus === 410)) {
                const statusReason = (error.httpStatus === 401 || error.httpStatus === 403) ? 'unavailable' : 'manifest'
                error.mappedReason = statusReason
                if (reqAddressVersion < addressVersion && hasTotalBudget) {
                  // Stale address failed after another worker already refreshed; retry with current address within budget.
                  if (canRetry) {
                    item.readyAt = monotonicMs()
                    ready.unshift(item)
                  } else {
                    item.task.lastError = makeNetError(statusReason, {httpStatus: error.httpStatus, nonNodeError: true})
                    failed.push(item.task)
                  }
                  return
                }
                if (!item.task.authRefreshedOnce && hasTotalBudget) {
                  item.task.authRefreshedOnce = true
                  let refreshed = false
                  try {
                    refreshed = await tryMergedAuthRefresh(error)
                  } catch (refreshErr) {
                    if (isFatalError(refreshErr)) {
                      if (!fatalError) {
                        fatalError = (signal && signal.aborted) ? Error('paused') : refreshErr
                        queueAbort.abort()
                      }
                      return
                    }
                    refreshed = false
                  }
                  if (refreshed) {
                    if (canRetry) {
                      item.readyAt = monotonicMs()
                      ready.unshift(item)
                    } else {
                      item.task.lastError = makeNetError(statusReason, {httpStatus: error.httpStatus, nonNodeError: true})
                      failed.push(item.task)
                    }
                    return
                  }
                }
                item.task.lastError = makeNetError(statusReason, {httpStatus: error.httpStatus, nonNodeError: true, failFast: true})
                failed.push(item.task)
                return
              }

              item.task.lastError = error
              const enteredOffline = shouldEnterOffline(item.task, error, active)
              if (enteredOffline && hasTotalBudget) {
                try {
                  await waitForNetworkRecovery(probeUrlBuilder)
                  if (canRetry) {
                    item.readyAt = monotonicMs()
                    ready.unshift(item)
                  } else {
                    // Preserve remaining catch-up attempts after network recovers.
                    failed.push(item.task)
                  }
                  return
                } catch (offlineError) {
                  if (!fatalError) {
                    fatalError = offlineError
                    queueAbort.abort()
                  }
                  return
                }
              }

              if (canRetry) {
                const retryIdx = Math.min(item.roundAttempts - 1, retryBackoffMs.length - 1)
                const baseDelay = retryBackoffMs[retryIdx]
                const extra = Math.floor(Math.random() * 250)
                const retryDelay = Math.max(error.retryAfterMs || 0, baseDelay + extra)
                item.readyAt = monotonicMs() + retryDelay
                ready.push(item)
              } else {
                failed.push(item.task)
              }
            } finally {
              active--
              if (!done) {
                if (fatalError && active === 0) {
                  finish(fatalError)
                } else if (signal && signal.aborted && active === 0) {
                  finish(Error('paused'))
                } else if (!ready.length && active === 0 && !offlineActive) {
                  finish(null)
                } else {
                  schedule()
                }
              }
            }
          })()
        }

        if (!ready.length && active === 0 && !offlineActive && !fatalError) {
          finish(null)
        }
      }

      const onQueueAbort = () => {
        clearWake()
        if (active === 0) finish(fatalError || Error('paused'))
      }
      queueAbort.signal.addEventListener('abort', onQueueAbort, {once: true})

      schedule()
    })

    return failed
  }

  try {
    const probeUrlBuilder = options.probeUrlBuilder || null
    let remaining = tasks.slice()
    for (let i = 0; i < remaining.length; i++) {
      remaining[i].nextHostIndex = i % hostState.length
      remaining[i].totalAttempts = remaining[i].totalAttempts || 0
    }

    remaining = await runRound(remaining, firstPassAttempts, probeUrlBuilder)
    for (let round = 0; round < catchUpRounds && remaining.length > 0; round++) {
      if (signal && signal.aborted) throw Error('paused')
      const nextEligible = remaining.filter(t => !(t.lastError && t.lastError.failFast) && (t.totalAttempts || 0) < maxTotalAttempts)
      if (!nextEligible.length) break
      const eligibleSet = new Set(nextEligible)
      const permanent = remaining.filter(t => !eligibleSet.has(t))
      onStateChange('downloading')
      const stillFailed = await runRound(nextEligible, catchUpAttemptsPerRound, probeUrlBuilder)
      const dedup = new Set(permanent)
      for (const f of stillFailed) dedup.add(f)
      remaining = [...dedup]
    }

    if (remaining.length > 0) {
      const firstErr = remaining[0].lastError
      if (firstErr) throw firstErr
      throw Error('network')
    }
  } finally {
    if (signal) signal.removeEventListener('abort', onParentAbort)
  }
}

module.exports = {
  TRANSIENT_FS_CODES,
  monotonicMs,
  sleep,
  computeManifestHash,
  writeCriticalJson,
  writeFinalResult,
  createProgressReporter,
  secureUrl,
  retryMetadata,
  parseRetryAfterMs,
  isConnectivityError,
  defaultRequest,
  parseContentRange,
  downloadFileResilient,
  runDownloadQueue
}
