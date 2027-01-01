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
  writeCriticalJson(finalFile, data, retries)
  try {
    writeCriticalJson(outputFile, data, 1)
  } catch (_) {}
  return finalFile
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

  function decorate(snapshot) {
    msgSeq++
    const out = Object.assign({}, snapshot, {seq: msgSeq})
    if (runId && !out.runId) out.runId = runId
    return out
  }

  function tryPublish(snapshot) {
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
      return true
    } catch (error) {
      try { if (exists(tmp)) fs.unlinkSync(tmp) } catch (_) {}
      consecutiveFailures++
      const backoffMs = Math.min(5000, Math.max(50, minIntervalMs) * Math.pow(2, Math.min(consecutiveFailures - 1, 4)))
      nextRetryAt = now + backoffMs
      // Non-fatal: keep latest snapshot in memory so the next tick republishes it after backoff.
      pending = snapshot
      return false
    }
  }

  return {
    report(snapshot, force = false) {
      const payload = decorate(snapshot)
      pending = payload
      const now = Date.now()
      if (now < nextRetryAt) return false
      if (!force && lastState === payload.state && now - lastSentAt < minIntervalMs) {
        return false
      }
      return tryPublish(payload)
    },
    flush() {
      if (!pending || Date.now() < nextRetryAt) return false
      return tryPublish(pending)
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
  if (typeof error.httpStatus === 'number') {
    return error.httpStatus === 408 || error.httpStatus === 429 || error.httpStatus >= 500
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
  let lastError = null
  for (let i = 0; i < attempts; i++) {
    if (signal && signal.aborted) throw Error('paused')
    try {
      return await fn()
    } catch (error) {
      lastError = error
      if (signal && signal.aborted) throw Error('paused')
      if (i === attempts - 1 || !isRetryableMetadataError(error)) throw error
      const base = delays[Math.min(i, delays.length - 1)]
      const extra = jitter > 0 ? Math.floor(Math.random() * jitter) : 0
      await sleep(base + extra, signal)
    }
  }
  throw lastError
}

function parseRetryAfterMs(headerValue) {
  if (headerValue == null) return 0
  const raw = String(headerValue).trim()
  if (!raw) return 0
  if (/^\d+(?:\.\d+)?$/.test(raw)) {
    return Math.max(1000, Math.min(120000, Math.ceil(Number(raw) * 1000)))
  }
  const timestamp = Date.parse(raw)
  if (Number.isFinite(timestamp)) {
    return Math.max(1000, Math.min(120000, timestamp - Date.now()))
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
    const req = transport.get(
      parsed,
      {headers: start ? {Range: 'bytes=' + start + '-'} : {}, signal},
      res => {
        clearConnect()
        if (res.statusCode >= 300 && res.statusCode < 400 && res.headers.location && redirects < 4) {
          settled = true
          res.resume()
          const nextUrl = new URL(res.headers.location, url).href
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
  const match = /^bytes\s+(\d+)-(\d+)\/(\d+|\*)$/i.exec(String(header || '').trim())
  if (!match) return null
  const from = Number(match[1])
  const to = Number(match[2])
  const total = match[3] === '*' ? null : Number(match[3])
  if (!Number.isSafeInteger(from) || !Number.isSafeInteger(to)) return null
  if (from !== expectedStart) return null
  if (to !== expectedSize - 1) return null
  if (total !== null && total !== expectedSize) return null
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
    return
  }
  mkdir(path.dirname(target))
  if (!size) {
    fs.writeFileSync(target, '')
    onProgress(0)
    return
  }

  const res = await requestFn(url, start, signal)
  const status = res.statusCode

  if (status === 416) {
    res.resume()
    const currentSize = fs.statSync(target, {throwIfNoEntry: false})?.size || 0
    if (currentSize >= size) {
      if (currentSize > size) {
        try { fs.unlinkSync(target) } catch (_) {}
        onReset()
        throw makeNetError('network', {httpStatus: 416, nonNodeError: true})
      }
      onProgress(size)
      return
    }
    try { fs.unlinkSync(target) } catch (_) {}
    onReset()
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

  if (status === 200) {
    if (start > 0) {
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
  onProgress(received)
  const writer = await openWriteStreamWithRetry(target, start ? 'a' : 'w', signal)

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
        if (signal && signal.aborted) throw Error('paused')
        if (limiter && limiter.rate > 0) {
          pausedForWait = true
          try {
            await limiter.consume(chunk.length, signal)
          } finally {
            pausedForWait = false
          }
        }
        received += chunk.length
        if (received > size) throw Error('size')
        onProgress(received)
        yield chunk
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
    if (idleFailed && (!error || error.message !== 'paused')) {
      throw makeNetError('network', {code: 'ETIMEDOUT', isTimeout: true})
    }
    if (signal && signal.aborted) throw Error('paused')
    if (error && TRANSIENT_FS_CODES.has(error.code)) {
      error.fatalLocal = true
    }
    throw error
  }

  if (received !== size) throw makeNetError('network', {code: 'ECONNRESET'})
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
    offlineBudgetMs = 10 * 60 * 1000,
    maxOfflineRecoveriesPerTask = 3
  } = options

  if (!tasks.length) return
  if (!hosts.length) throw Error('manifest')

  const hostState = hosts.map((host, index) => ({
    host,
    index,
    failures: 0,
    cooldownUntil: 0,
    rateLimitUntil: 0
  }))
  const hostBlockedUntil = h => Math.max(h.cooldownUntil || 0, h.rateLimitUntil || 0)

  let currentConcurrency = Math.min(maxConcurrency, tasks.length)
  let cleanCompletions = 0
  let lastDegradeAt = 0
  let consecutiveNetFailures = 0
  let offlineActive = false
  let offlinePromise = null
  let authRefreshAttempted = false
  let authRefreshSucceeded = false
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
        cooldownUntil: prev ? prev.cooldownUntil : 0,
        rateLimitUntil: prev ? prev.rateLimitUntil : 0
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
        const res = await onAuthOrMissingRefresh(error)
        if (res && typeof res === 'object' && Array.isArray(res.hosts) && res.hosts.length) {
          syncHosts(res.hosts)
        }
        authRefreshSucceeded = res !== false
        return authRefreshSucceeded
      } catch (_) {
        authRefreshSucceeded = false
        return false
      } finally {
        authRefreshPromise = null
      }
    })()
    return authRefreshPromise
  }

  function pickHost(preferredIndex) {
    const now = Date.now()
    for (let offset = 0; offset < hostState.length; offset++) {
      const idx = (preferredIndex + offset) % hostState.length
      if (hostBlockedUntil(hostState[idx]) <= now) return hostState[idx]
    }
    // All hosts blocked: pick the one whose block expires soonest.
    let best = hostState[0]
    for (let i = 1; i < hostState.length; i++) {
      if (hostBlockedUntil(hostState[i]) < hostBlockedUntil(best)) best = hostState[i]
    }
    return best
  }

  function recordHostSuccess(entry) {
    entry.failures = 0
    entry.cooldownUntil = 0
    // Never clear rateLimitUntil prematurely; server Retry-After must run its course.
    consecutiveNetFailures = 0
    cleanCompletions++
    if (currentConcurrency < maxConcurrency && Date.now() - lastDegradeAt >= 60000 && cleanCompletions >= 4) {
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
      const until = Date.now() + error.retryAfterMs
      entry.rateLimitUntil = Math.max(entry.rateLimitUntil, until)
      if (error.isRateLimit) {
        // 429 often reflects service-wide throttling; cool down related hosts too.
        for (const h of hostState) {
          h.rateLimitUntil = Math.max(h.rateLimitUntil, until)
        }
      }
    } else {
      const healthyOthers = hostState.some(h => h !== entry && hostBlockedUntil(h) <= Date.now() && h.failures < 2)
      if (entry.failures >= 2 && healthyOthers) {
        entry.cooldownUntil = Date.now() + hostCooldownMs
      }
    }
    if (error && (error.isTimeout || error.isRateLimit || consecutiveNetFailures >= 3)) {
      if (currentConcurrency > 1) {
        currentConcurrency = currentConcurrency >= 4 ? 2 : 1
        lastDegradeAt = Date.now()
      }
    }
  }

  function shouldEnterOffline(task, error, activeCount) {
    if (!isConnectivityError(error)) return false
    if (error.isRateLimit || error.httpStatus === 429) return false
    recentOfflineHosts.set(task.lastHostIndex, Date.now())
    const now = Date.now()
    for (const [idx, ts] of recentOfflineHosts) {
      if (now - ts > 15000) recentOfflineHosts.delete(idx)
    }
    const allHostsHit = recentOfflineHosts.size >= hostState.length
    if (allHostsHit && (hostState.length === 1 || activeCount === 1 || consecutiveNetFailures >= Math.max(2, hostState.length))) {
      return true
    }
    return false
  }

  async function waitForNetworkRecovery(probeUrlBuilder) {
    if (offlinePromise) return offlinePromise
    offlineActive = true
    onStateChange('waiting')
    const startedAt = Date.now()
    let probeIndex = 0

    offlinePromise = (async () => {
      try {
        while (true) {
          if (signal && signal.aborted) throw Error('paused')
          const elapsed = Date.now() - startedAt
          if (elapsed >= offlineBudgetMs) {
            throw makeNetError('network', {offlineExhausted: true})
          }
          const delay = offlineProbeDelaysMs[Math.min(probeIndex, offlineProbeDelaysMs.length - 1)]
          probeIndex++
          await sleep(Math.min(delay, Math.max(100, offlineBudgetMs - elapsed)), signal)
          if (signal && signal.aborted) throw Error('paused')
          const ok = await probeAnyHost(probeUrlBuilder)
          if (ok) {
            recentOfflineHosts.clear()
            consecutiveNetFailures = 0
            for (const h of hostState) {
              h.failures = 0
              h.cooldownUntil = 0
            }
            currentConcurrency = 1
            lastDegradeAt = Date.now()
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

  async function probeAnyHost(probeUrlBuilder) {
    for (const entry of hostState) {
      if (signal && signal.aborted) throw Error('paused')
      try {
        if (probeHost) {
          if (await probeHost(entry.host, signal)) return true
        } else if (probeUrlBuilder) {
          const url = probeUrlBuilder(entry.host)
          const res = await defaultRequest(url, 0, signal, 0, {
            connectTimeoutMs: 5000,
            allowInsecure: options.allowInsecure === true
          })
          res.destroy()
          if (res.statusCode < 500 && res.statusCode !== 408 && res.statusCode !== 429) {
            return true
          }
        }
      } catch (error) {
        if (signal && signal.aborted) throw Error('paused')
        if (isHttpStatusHostHealthy(error)) return true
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

        const now = Date.now()
        // If all hosts are blocked by cooldown or explicit Retry-After rate-limit, wait until the earliest expires.
        const soonestBlocked = Math.min(...hostState.map(hostBlockedUntil))
        if (ready.length > 0 && soonestBlocked > now && active === 0) {
          clearWake()
          const wait = Math.max(20, soonestBlocked - now)
          wakeTimer = setTimeout(() => {
            wakeTimer = null
            schedule()
          }, wait)
          return
        }
        while (active < currentConcurrency && ready.length > 0 && !offlineActive && !fatalError) {
          const loopNow = Date.now()
          if (hostState.every(h => hostBlockedUntil(h) > loopNow) && active > 0) {
            break
          }
          // Find first task that is ready to run.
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
            const wait = Math.max(20, soonest - loopNow)
            wakeTimer = setTimeout(() => {
              wakeTimer = null
              schedule()
            }, wait)
            break
          }

          const item = ready.splice(pickIdx, 1)[0]
          const hostEntry = pickHost(item.task.nextHostIndex || 0)
          item.task.lastHostIndex = hostEntry.index
          item.task.nextHostIndex = (hostEntry.index + 1) % hostState.length
          active++

          ;(async () => {
            try {
              await downloadTask(item.task, hostEntry.host, signal)
              const ok = await verifyTask(item.task)
              if (!ok) {
                try { if (exists(item.task.target)) fs.unlinkSync(item.task.target) } catch (_) {}
                onTaskReset(item.task)
                throw makeNetError('checksum', {nonNodeError: true})
              }
              recordHostSuccess(hostEntry)
            } catch (error) {
              if (isFatalError(error)) {
                if (!fatalError) fatalError = signal && signal.aborted ? Error('paused') : error
                return
              }
              recordHostFailure(hostEntry, error)

              // Single merged refresh on 401/403/404/410; otherwise fail fast without burning 8 retries.
              if (error && (error.httpStatus === 401 || error.httpStatus === 403 || error.httpStatus === 404 || error.httpStatus === 410)) {
                const statusReason = (error.httpStatus === 401 || error.httpStatus === 403) ? 'unavailable' : 'manifest'
                error.mappedReason = statusReason
                if (!item.task.authRefreshedOnce) {
                  item.task.authRefreshedOnce = true
                  const refreshed = await tryMergedAuthRefresh(error)
                  if (refreshed) {
                    item.task.totalAttempts = (item.task.totalAttempts || 0) + 1
                    item.readyAt = Date.now()
                    ready.unshift(item)
                    return
                  }
                }
                item.task.lastError = makeNetError(statusReason, {httpStatus: error.httpStatus, nonNodeError: true, failFast: true})
                failed.push(item.task)
                return
              }

              const enteredOffline = shouldEnterOffline(item.task, error, active)
              if (enteredOffline) {
                try {
                  await waitForNetworkRecovery(probeUrlBuilder)
                  item.task.offlineRecoveries = (item.task.offlineRecoveries || 0) + 1
                  if (item.task.offlineRecoveries <= maxOfflineRecoveriesPerTask) {
                    // Do not burn retry budget for bounded offline recovery waits.
                    item.readyAt = Date.now()
                    ready.unshift(item)
                    return
                  }
                } catch (offlineError) {
                  if (!fatalError) fatalError = offlineError
                  return
                }
              }

              item.roundAttempts++
              item.task.totalAttempts = (item.task.totalAttempts || 0) + 1
              item.task.lastError = error

              const canRetry = item.roundAttempts < maxAttemptsInRound && item.task.totalAttempts < maxTotalAttempts
              if (canRetry) {
                const retryIdx = Math.min(item.roundAttempts - 1, retryBackoffMs.length - 1)
                const baseDelay = retryBackoffMs[retryIdx]
                const extra = Math.floor(Math.random() * 250)
                const retryDelay = Math.max(error.retryAfterMs || 0, baseDelay + extra)
                item.readyAt = Date.now() + retryDelay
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

      if (signal) {
        const onAbort = () => {
          clearWake()
          if (active === 0) finish(Error('paused'))
        }
        signal.addEventListener('abort', onAbort, {once: true})
      }

      schedule()
    })

    return failed
  }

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
    onStateChange('downloading')
    const stillFailed = await runRound(nextEligible, catchUpAttemptsPerRound, probeUrlBuilder)
    const permanent = remaining.filter(t => (t.lastError && t.lastError.failFast) || (t.totalAttempts || 0) >= maxTotalAttempts)
    remaining = permanent.concat(stillFailed)
  }

  if (remaining.length > 0) {
    const firstErr = remaining[0].lastError
    if (firstErr) throw firstErr
    throw Error('network')
  }
}

module.exports = {
  TRANSIENT_FS_CODES,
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
