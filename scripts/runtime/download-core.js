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
  'ENOTFOUND', 'ENETUNREACH', 'EHOSTUNREACH', 'ECONNABORTED', 'UND_ERR_SOCKET', 'ERR_STREAM_PREMATURE_CLOSE'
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

function tempPath(file) {
  return path.join(path.dirname(file), '.yostar-' + crypto.randomBytes(12).toString('hex') + '.tmp')
}

function publishExclusive(tmp, file, payload, durable = false) {
  const fd = fs.openSync(tmp, 'wx')
  try {
    try {
      fs.writeFileSync(fd, payload)
      if (durable) fs.fdatasyncSync(fd)
    } finally { fs.closeSync(fd) }
    fs.renameSync(tmp, file)
  } catch (error) {
    try { fs.unlinkSync(tmp) } catch (_) {}
    throw error
  }
}

function writeCriticalJson(file, data, retries = 5, durable = false) {
  const payload = JSON.stringify(data)
  const dir = path.dirname(file)
  mkdir(dir)
  let lastError = null
  for (let attempt = 0; attempt <= retries; attempt++) {
    try {
      publishExclusive(tempPath(file), file, payload, durable)
      return
    } catch (error) {
      lastError = error
      if (!TRANSIENT_FS_CODES.has(error && error.code) || attempt === retries) {
        throw error
      }
      sleepSync(30 * (attempt + 1))
    }
  }
  throw lastError
}

// The launcher's lease does not cover another updater or a user's edits.
function fileToken(file, renamed=false) {
  const s=fs.lstatSync(file,{bigint:true,throwIfNoEntry:false})
  if (!s) return null
  if (s.isSymbolicLink()) throw Error('path')
  return [s.dev,s.ino,s.size,s.mtimeNs,renamed?'':s.ctimeNs].join(':')
}

function installGuard(root) {
  const dir=fs.lstatSync(root,{bigint:true})
  const files=['game-launcher-config.json','manifest.json'].map(name=>path.join(root,name))
  const initial=files.map(f=>fileToken(f))
  return () => {
    const now=fs.lstatSync(root,{bigint:true})
    if (!now.isDirectory() || now.dev!==dir.dev || now.ino!==dir.ino ||
        files.some((f,i)=>fileToken(f)!==initial[i])) throw Error('occupied')
  }
}

function computeManifestHash(files) {
  const normalized = (files || [])
    .map(item => [
      String(item.path || '').replace(/\\/g, '/').replace(/^\//, '').toLowerCase(),
      String(item.size ?? ''),
      String(item.hash ?? '')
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
  let firstProgressError = '', progressFailures = 0
  let nextRetryAt = 0
  let consecutiveFailures = 0
  let lastState = ''
  let pending = null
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
      if (!stopped && pending) {
        const remaining = nextRetryAt - monotonicMs()
        if (remaining > 0) scheduleFlush(remaining)
        else tryPublish(pending)
      }
    }, Math.max(20, delayMs))
    if (flushTimer.unref) flushTimer.unref()
  }

  function decorate(snapshot) {
    msgSeq++
    const out = Object.assign({}, snapshot, {seq: msgSeq})
    if (runId && !out.runId) out.runId = runId
    if (meta?.protocol != null) out.protocol = meta.protocol
    return out
  }

  function tryPublish(snapshot) {
    if (stopped) return false
    const now = monotonicMs()
    const tmp = outputFile + '.' + crypto.randomBytes(12).toString('hex') + '.progress.new'
    try {
      publishExclusive(tmp, outputFile, JSON.stringify(snapshot))
      lastSentAt = now
      consecutiveFailures = 0
      nextRetryAt = 0
      lastState = snapshot.state
      pending = null
      clearFlushTimer()
      return true
    } catch (error) {
      if (!progressFailures++) firstProgressError = errorToken(error)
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
      const now = monotonicMs()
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
      const now = monotonicMs()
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
    diagnostics() {
      return progressFailures ? 'progress=' + firstProgressError + ' count=' + progressFailures : ''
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
      // Some provider APIs cannot take a signal. Ignore their late reply after pause.
      let onAbort
      const cancelled = signal && new Promise((_, reject) => {
        onAbort = () => reject(Error('paused'))
        signal.addEventListener('abort', onAbort, {once:true})
      })
      let value
      try {
        const request = (async () => fn(signal))()
        value = cancelled ? await Promise.race([request, cancelled]) : await request
      } finally {
        if (onAbort) signal.removeEventListener('abort', onAbort)
      }
      if (signal?.aborted) throw Error('paused')
      return value
    } catch (error) {
      lastError = error
      if (signal && signal.aborted) throw Error('paused')
      const headerRetryAfter = error && error.response && error.response.headers
        ? parseRetryAfterMs(error.response.headers['retry-after'])
        : 0
      const retryAfterMs = Math.max(error && error.retryAfterMs ? error.retryAfterMs : 0, headerRetryAfter)
      if (retryAfterMs > maxRetryWaitMs || (retryAfterMs > 0 && i === attempts - 1)) {
        throw makeNetError('network', {rateLimitExceeded: true, retryAfterMs})
      }
      if (i === attempts - 1 || !isRetryableMetadataError(error)) throw error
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

function errorToken(error) {
  const status = error.httpStatus || error.response?.status
  const code = status ? 'HTTP_' + status : error.code
  return /^[A-Z0-9_]{1,40}$/.test(code) ? code : 'UNKNOWN'
}

function failureDetails(error, state) {
  const status = error.httpStatus || error.response?.status
  let reason = error.message
  if (error.rateLimitExceeded || status === 429) reason = 'rate_limit'
  else if (error.code === 'ENOSPC' || error.code === 'EDQUOT') reason = 'space'
  else if (TRANSIENT_FS_CODES.has(error.code)) reason = 'access'
  else if (status === 401 || status === 403 || status === 410) reason = 'unavailable'
  else if (status === 404 || reason === 'PREDOWNLOAD_CONFIG_INVALID') reason = 'manifest'
  else if (isConnectivityError(error) || isRetryableMetadataError(error)) reason = 'network'
  else if (!['network','space','access','checksum','path','version','manifest','occupied','size','paused',
             'unavailable','rate_limit','cache_conflict','provider','files','plan_changed','recovery'].includes(reason)) reason = 'files'
  // Keep only diagnostic identifiers, never messages, paths, or signed URLs.
  const operation = error.syscall || error.phase || ''
  const detail = 'phase=' + state + ' code=' + errorToken(error) +
    (/^[a-zA-Z_]{1,32}$/.test(operation) ? ' op=' + operation : '')
  return {reason, detail,shortfall:error.shortfall}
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
    let connectTimer = null, responseTimer = null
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
        clearTimeout(responseTimer)
        if (res.statusCode >= 300 && res.statusCode < 400 && res.headers.location && redirects < 4) {
          settled = true
          res.destroy()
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
    // Include socket allocation, DNS and TLS, then bound time to the response headers.
    const expire = phase => {
      if (!settled) req.destroy(makeNetError('network', {code:'ETIMEDOUT', isTimeout:true, phase}))
    }
    connectTimer = setTimeout(() => expire('connect'), connectTimeoutMs)
    const connected = () => {
      clearConnect()
      if (!settled && !req.destroyed) responseTimer = setTimeout(() => expire('response'), responseTimeoutMs)
    }
    req.on('socket', socket => {
      if (socket.connecting) socket.once(socket.encrypted ? 'secureConnect' : 'connect', connected)
      else connected()
    })
    req.on('error', err => {
      clearConnect()
      clearTimeout(responseTimer)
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

async function openWriteStreamWithRetry(target, flags, signal, onWritten, retries = 3) {
  for (let attempt = 0; attempt <= retries; attempt++) {
    if (signal?.aborted) throw Error('paused')
    try {
      // Account only bytes acknowledged by the OS, including short writes.
      const stream = fs.createWriteStream(target, {flags, fs: {
        open: fs.open, close: fs.close,
        write(fd, buffer, offset, length, position, done) {
          fs.write(fd, buffer, offset, length, position, (err, count, data) => {
            if (!err && count) {
              try { onWritten(count) } catch (error) { return done(error) }
            }
            done(err, count, data)
          })
        }
      }})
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

// Empty resources are local work. Do not require a CDN or spend retry budget.
async function prepareLocalFiles(tasks, verify, signal) {
  for (let i = tasks.length - 1; i >= 0; i--) {
    const task = tasks[i]
    if (signal?.aborted) throw Error('paused')
    if (task.size !== 0) continue
    mkdir(path.dirname(task.target))
    if (!exists(task.target)) fs.writeFileSync(task.target, '', {flag: 'wx'})
    if (!(await verify(task))) throw Error('checksum')
    tasks.splice(i, 1)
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

  if (signal?.aborted) throw Error('paused')
  const prefix = start
  const res = await requestFn(url, options.fullOnly ? 0 : start, signal)
  if (signal?.aborted) {
    res.destroy()
    throw Error('paused')
  }
  const status = res.statusCode

  if (status === 416) {
    const cr = String((res.headers && res.headers['content-range']) || '').trim()
    const totalMatch = /^bytes\s+\*\/(\d+)$/i.exec(cr)
    const serverTotal = totalMatch ? Number(totalMatch[1]) : null
    res.destroy()
    const currentSize = fs.statSync(target, {throwIfNoEntry: false})?.size || 0
    if (currentSize === size) {
      onProgress(size)
      return {transferredBytes: 0}
    }
    // Keep the prefix until a separately budgeted full request verifies.
    throw makeNetError('network', {httpStatus:416, nonNodeError:true,
      fullRetry:!options.fullOnly && start > 0, refreshRequired:serverTotal !== size})
  }

  if (status === 429 || status === 503) {
    const retryAfterMs = parseRetryAfterMs(res.headers && res.headers['retry-after']) || (status===429 ? 5000 : 0)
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
  const length = res.headers?.['content-length']
  if ((status === 200 || status === 206) &&
      ((options.fullOnly && status !== 200) ||
       (length != null && Number(length) !== (status === 200 ? size : size - start)))) {
    res.destroy()
    throw makeNetError('network', {badRange:true, nonNodeError:true})
  }

  if (status === 200) {
    if (start > 0) {
      // Write full restart into a separate temp file so an interrupted 200 does not destroy a valid prefix.
      if (typeof options.verifyFile !== 'function') {
        res.destroy()
        throw makeNetError('checksum', {nonNodeError: true})
      }
      if (fs.statfsSync) {
        let disk
        try {
          disk = fs.statfsSync(path.dirname(target))
        } catch (error) {
          res.destroy()
          error.fatalLocal = true
          throw error
        }
        if (disk.bavail * disk.bsize < size) {
          res.destroy()
          const err = Error('space')
          err.code = 'ENOSPC'
          throw err
        }
      }
      // The existing prefix stays on disk until the full replacement verifies.
      if (options.space) {
        try {
          const covered=options.restartCovered?.()
          if (!covered) await options.space.check(signal, prefix)
        }
        catch (error) { res.destroy(); throw error }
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
    ? tempPath(target)
    : target
  let writer
  try {
    let written = start
    writer = await openWriteStreamWithRetry(writeTarget, useTempFull ? 'wx' : start ? 'a' : 'w', signal, n => {
      written += n
      onProgress(written)
    })
  } catch (error) {
    res.destroy()
    if (useTempFull) onProgress(prefix)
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
        options.onNetwork?.(chunk.length)
        let offset = 0
        while (offset < chunk.length) {
          if (signal && signal.aborted) throw Error('paused')
          if (limiter && limiter.rate > 0) {
            const step = Math.max(256, Math.min(chunk.length - offset, Math.floor(limiter.rate / 4) || 256))
            let slice
            pausedForWait = true
            try {
              const wanted = Math.min(chunk.length - offset, step)
              const granted = await limiter.consume(wanted, signal, true)
              slice = chunk.subarray(offset, offset + (granted || wanted))
            } finally {
              pausedForWait = false
            }
            offset += slice.length
            received += slice.length
            transferredBytes += slice.length
            if (received > size) throw Error('size')
            yield slice
          } else {
            const slice = offset === 0 ? chunk : chunk.subarray(offset)
            offset = chunk.length
            received += slice.length
            transferredBytes += slice.length
            if (received > size) throw Error('size')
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
      onProgress(prefix)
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
      onProgress(prefix)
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
      onProgress(prefix)
      if (signal && signal.aborted) throw Error('paused')
      if (error && TRANSIENT_FS_CODES.has(error.code)) {
        error.fatalLocal = true
      }
      throw error
    }
  }
  return {transferredBytes}
}

// This private channel carries resource grants only. Progress and user commands
// remain independent of the scheduler and can still be read after process exit.
function connectCoordinator(job, controller) {
  if (job.protocol !== 1 || !/^[0-9a-f]{32}$/i.test(job.runId)) throw Error('provider')
  const socket = require('net').connect('\\\\.\\pipe\\YostarDownload-' + job.runId)
  const pending = new Map()
  let seq = 0, closed = false
  function close() {
    if (closed) return
    closed = true
    socket.destroy()
    for (const callback of [...pending.values()]) callback(null)
  }
  function lost() {
    if (closed) return
    close()
    controller.abort(makeNetError('provider', {fatalLocal:true}))
  }
  socket.on('error', lost).on('close', lost)
  require('readline').createInterface({input:socket}).on('error', lost).on('line', line => {
    try {
      const response = JSON.parse(line)
      pending.get(response.id)?.(response)
    } catch (_) { lost() }
  })
  const send = msg => socket.write(JSON.stringify(msg) + '\n')
  const release = (id, error) => {
    if (!closed) send({op:'release', id, retryAfterMs:Math.ceil(error?.retryAfterMs || 0), service:!!error?.isRateLimit})
  }
  function ask(message, signal) {
    if (signal.aborted || closed) throw Error('paused')
    return new Promise((resolve, reject) => {
      const id = ++seq
      const abort = () => {
        pending.delete(id)
        if (message.op === 'take') release(id)
        reject(Error('paused'))
      }
      pending.set(id, response => {
        pending.delete(id)
        signal.removeEventListener('abort', abort)
        if (!response) reject(makeNetError('provider', {fatalLocal:true}))
        else if (response.error) reject(makeNetError(response.error, {fatalLocal:true,shortfall:response.shortfall}))
        else resolve(response)
      })
      signal.addEventListener('abort', abort, {once:true})
      send({...message, id})
    })
  }
  return {ask, release, close, send}
}

// Coordinated installs keep room for metadata and allocation rounding.
function spaceMargin(count) {
  return 1024*1024 + count*4095
}

async function reserveSpace(session, root, bytes, signal) {
  const channel = session.channel
  const volume = String(fs.statSync(root, {bigint:true}).dev)
  let reserved = 0
  const space = {
    async check(sig, extra = 0) {
      const needed = bytes + extra
      if (channel) {
        // Publish the absolute outstanding amount. Concurrent candidates must
        // include one another even while the previous request is in flight.
        bytes = reserved = needed
        await channel.ask({op:'space', volume, bytes:needed}, sig)
      } else if (fs.statfsSync) {
        const disk = fs.statfsSync(root)
        if (disk.bavail * disk.bsize < needed) throw Error('space')
        bytes = needed
      }
    },
    written(delta) {
      bytes = Math.max(0, bytes - delta)
      if (channel && (bytes === 0 || reserved - bytes >= 1024 * 1024)) {
        reserved = bytes
        channel.send({op:'reduce', bytes})
      }
    },
    get needsCheck() { return !!channel && bytes > reserved }
  }
  await space.check(signal)
  session.space = space
  return space
}

function controlMessage(raw, job, op) {
  const msg = JSON.parse(raw)
  if (job.protocol !== 1 || msg?.protocol !== 1 || msg.runId !== job.runId || msg.op !== op ||
      !Number.isSafeInteger(msg.seq) || msg.seq < 1) return null
  return msg
}

function checkPause(file, job, controller) {
  if (!exists(file)) return false
  try {
    if (job.protocol != null) {
      const message = controlMessage(fs.readFileSync(file,'utf8'), job, 'pause')
      if (message?.seq !== 1) return false
      // Acknowledgement is independent of the terminal receipt after writers drain.
      controller.abort()
      if (!exists(file+'.ack')) writeCriticalJson(file+'.ack',
        {protocol:1,runId:job.runId,seq:1,state:'received'},0)
    } else controller.abort()
  } catch (_) { /* Retry on the next control tick. */ }
  return controller.signal.aborted
}

async function withManifestReplan(run, controller, job, file) {
  const session = {job, file, networkBytes:0}
  const signal = controller.signal
  try {
    if (job.protocol != null && (job.protocol !== 1 || !/^[0-9a-f]{32}$/i.test(job.runId))) throw Error('provider')
    if (job.protocol != null && job.mode !== 'plan') {
      const channel = session.channel = connectCoordinator(job, controller)
      const timeout = setTimeout(channel.close, 10000)
      try {
        await channel.ask({op:'hello',runId:job.runId,protocol:job.protocol}, signal)
      } finally { clearTimeout(timeout) }
    }
    let result
    try {
      result = await run(session)
    } catch (error) {
      if (!error.nextManifest || signal.aborted) throw error
      session.nextManifest = error.nextManifest
      result = await run(session)
    }
    if (session.recovery) {
      try { fs.unlinkSync(session.recovery.file) } catch (_) {}
    }
    return result
  } catch (error) {
    if (signal.reason?.message === 'provider' && (error.message === 'paused' || error.name === 'AbortError')) {
      throw signal.reason
    }
    throw error
  } finally {
    session.channel?.close()
  }
}

// Only the directory-lock owner writes this ledger. Paths and signed URLs never
// enter the log. The manifest and actual file lengths remain authoritative.
function openRecovery(file, job, manifestHash, maxAttempts, target=job) {
  const hash = value => crypto.createHash('sha256').update(value).digest('hex')
  const key = hash(JSON.stringify([job.id,fs.realpathSync(job.folder).toLowerCase(),
    job.mode || 'install',target.version,target.basis,manifestHash]))
  const ledger = path.join(path.dirname(file), 'recovery-' + key + '.jsonl')
  const attempts = new Map(), waits = new Map(), offsets = new Map(), verified = new Set()
  let state = {schema:1,key,manifestHash}
  if (fs.lstatSync(ledger,{throwIfNoEntry:false})) {
    if (!fs.lstatSync(ledger).isFile()) throw Error('path')
    const lines = fs.readFileSync(ledger,'utf8').split('\n')
    try {
      state = JSON.parse(lines.shift())
      if (state?.schema !== 1 || state.key !== key || state.manifestHash !== manifestHash) throw Error('files')
      for (const [k,until] of state.waits) {
        if (!Number.isSafeInteger(until)) throw Error('files')
        if (until>Date.now()) waits.set(k,until)
      }
      if (lines.length && lines.at(-1) && !lines.at(-1).endsWith(']')) lines.pop()
      for (const [k,n] of [...state.attempts,...lines.filter(Boolean).map(line=>JSON.parse(line))]) {
        if (!/^[a-f0-9]{64}$/.test(k) || !Number.isSafeInteger(n) || n<1) throw Error('files')
        attempts.set(k,Math.max(attempts.get(k)||0,n))
      }
      if (job.retryRun && state.runId===job.retryRun && state.status==='exhausted') {
        for (const [k,n] of attempts) if (n>=maxAttempts) attempts.delete(k)
      }
    } catch (err) {
      // Require an explicit retry of this ledger. Never silently reset on restart.
      if (state?.schema!=null && state.schema!==1) throw Error('files')
      const marker=ledger+'.repair'
      if (!job.retryRun || !exists(marker) || fs.readFileSync(marker,'utf8')!==JSON.stringify(job.retryRun)) {
        writeCriticalJson(marker,job.runId,5,true)
        throw Object.assign(Error('recovery'),{exhausted:true})
      }
      fs.renameSync(ledger,ledger+'.damaged-'+crypto.randomBytes(8).toString('hex'))
      fs.unlinkSync(marker)
    }
  }
  let lastSave = monotonicMs(), dirtyBytes = 0
  const id = task => hash(task.name.toLowerCase())
  function save(status) {
    writeCriticalJson(ledger,{schema:1,key,manifestHash,runId:job.runId,status,
      attempts:[...attempts], waits:[...waits], offsets:[...offsets], verified:[...verified],
      updated:Date.now()},5,true)
    lastSave = monotonicMs()
    dirtyBytes = 0
  }
  save('running')
  return {
    file:ledger, save,
    used:task=>attempts.get(id(task)) || 0,
    reserve(task) {
      const entry = [id(task),task.totalAttempts+1]
      // A crash between reservation and dispatch may cost one attempt but never refunds one.
      const fd = fs.openSync(ledger,'a')
      try {
        fs.writeFileSync(fd,'\n'+JSON.stringify(entry)+'\n')
        fs.fdatasyncSync(fd)
      } finally {fs.closeSync(fd)}
      attempts.set(...entry)
    },
    verified(task) {
      const k = id(task)
      verified.add(k)
      offsets.delete(k)
      attempts.delete(k)
    },
    progress(bytes, task, count) {
      if (task) offsets.set(task.recoveryId ||= id(task), count)
      dirtyBytes += Math.max(0,bytes)
      const elapsed = monotonicMs() - lastSave
      if (elapsed>=15000 || (elapsed>=5000 && dirtyBytes>=64*1024*1024)) {
        // The durable request log remains usable if this optional compaction fails.
        try { save('running') } catch (_) { lastSave = monotonicMs() }
      }
    },
    block(host,ms) {
      const k=host ? hash(new URL(host).origin) : '*'
      waits.set(k,Math.max(waits.get(k)||0,Date.now()+ms))
      save('running')
    },
    delay(host) {
      const k=host ? hash(new URL(host).origin) : '*'
      return Math.max(0,(waits.get(k)||0)-Date.now())
    }
  }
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
    catchUpAttemptsPerRound = 3,
    maxTotalAttempts = 10,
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
  const session = options.session || {}
  const channel = session.channel
  const hostRateLimits = session.hostRateLimits || new Map()
  let serviceRateLimitUntil = session.serviceRateLimitUntil || 0
  const recovery = session.recovery = session.file && options.manifestHash
    ? openRecovery(session.file, session.job, options.manifestHash, maxTotalAttempts, session) : null
  if (recovery) {
    const serviceDelay = recovery.delay()
    serviceRateLimitUntil = Math.max(serviceRateLimitUntil,monotonicMs()+serviceDelay)
    if (channel && serviceDelay) channel.send({op:'restore',origins:hosts.map(h=>new URL(h).origin),retryAfterMs:serviceDelay})
    for (const host of hosts) {
      const delay = recovery.delay(host)
      if (channel && delay) channel.send({op:'restore',host:new URL(host).origin,retryAfterMs:delay})
      if (delay) hostRateLimits.set(host,Math.max(hostRateLimits.get(host)||0,monotonicMs()+delay))
    }
  }
  let addressVersion = 0
  let offlineWaitUsedMs = session.offlineWaitUsedMs || 0
  const hostBlockedUntil = h => Math.max(h.cooldownUntil || 0, hostRateLimits.get(h.host) || 0, serviceRateLimitUntil)
  // Shared cooldown begins after a block's worth of consecutive failures on that node.
  const failureLimit = h => h.index === 0 ? firstPassAttempts : catchUpAttemptsPerRound

  let currentConcurrency = Math.min(maxConcurrency, tasks.length)
  let cleanCompletions = 0
  let lastDegradeAt = 0
  let consecutiveNetFailures = 0
  let offlineActive = false
  let offlinePromise = null
  let authRefreshAttempted = false
  let probeCursor = 0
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
        if (queueAbort.signal.aborted) throw Error('paused')
        if (res === false) return false
        if (res && typeof res === 'object' && Array.isArray(res.hosts) && res.hosts.length) {
          syncHosts(res.hosts)
        }
        addressVersion++
        return true
      } catch (err) {
        if (err && (err.fatalLocal || err.message === 'occupied' || err.message === 'manifest' || err.message === 'paused' || err.rateLimitExceeded)) throw err
        return false
      } finally {
        authRefreshPromise = null
      }
    })()
    return authRefreshPromise
  }

  async function acquire(entry, signal) {
    const grant = await channel.ask({op:'take', host:new URL(entry.host).origin,
      origins:hostState.map(h => new URL(h.host).origin)}, signal)
    if (grant.waitMs > 0) {
      recovery?.block(grant.service ? null : entry.host, grant.waitMs)
      const until = monotonicMs() + grant.waitMs
      if (grant.service) serviceRateLimitUntil = Math.max(serviceRateLimitUntil, until)
      else hostRateLimits.set(entry.host, Math.max(hostRateLimits.get(entry.host) || 0, until))
      return null
    }
    return grant
  }

  function pickHost(attemptsUsed) {
    // Per file: primary 1-4, backup 5-7, primary 8-10. Respect cooldowns and Retry-After.
    const preferredIndex = attemptsUsed >= firstPassAttempts &&
      attemptsUsed < firstPassAttempts + catchUpAttemptsPerRound ? 1 : 0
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
    if (!realNetworkSuccess) return
    recentOfflineHosts.clear()
    entry.failures = 0
    entry.cooldownUntil = 0
    // Never clear hostRateLimits or serviceRateLimitUntil; server Retry-After must run its course.
    consecutiveNetFailures = 0
    offlineWaitUsedMs = 0
    cleanCompletions++
    if (currentConcurrency < maxConcurrency && monotonicMs() - lastDegradeAt >= 60000 && cleanCompletions >= 4) {
      currentConcurrency = Math.min(maxConcurrency, currentConcurrency * 2)
      cleanCompletions = 0
    }
  }

  function recordHostFailure(entry, error) {
    if (isHttpStatusHostHealthy(error) || !isConnectivityError(error)) return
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
      const healthyOthers = hostState.some(h => h !== entry && hostBlockedUntil(h) <= now && h.failures < failureLimit(h))
      if (entry.failures >= failureLimit(entry) && healthyOthers) {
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
    const allHostsHit = hostState.every(h => recentOfflineHosts.has(h.host))
    if (allHostsHit && consecutiveNetFailures >= Math.max(2, hostState.length)) {
      return true
    }
    return false
  }

  async function waitForNetworkRecovery(probeUrlBuilder) {
    if (offlinePromise) return offlinePromise
    offlineActive = true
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
          const remainingDelay = Math.min(delay, offlineBudgetMs - totalElapsed)
          onStateChange('waiting', Date.now() + Math.ceil(remainingDelay))
          await sleep(remainingDelay, queueAbort.signal)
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
    const deadline = monotonicMs() + remainingBudgetMs
    for (const entry of hostState) {
      const now = monotonicMs()
      const probeTimeoutMs = Math.min(5000, Math.floor(deadline - now))
      if (probeTimeoutMs <= 0) return false
      if (queueAbort.signal.aborted) throw Error('paused')
      // Respect active server Retry-After limits even during probes.
      const rlUntil = Math.max(hostRateLimits.get(entry.host) || 0, serviceRateLimitUntil)
      if (rlUntil > now) continue
      const probeController = new AbortController()
      const stop = () => probeController.abort()
      const timeout = setTimeout(stop, probeTimeoutMs)
      queueAbort.signal.addEventListener('abort', stop, {once:true})
      let grant, limited
      try {
        if (channel) {
          grant = await acquire(entry, probeController.signal)
          if (!grant) continue
        }
        if (probeController.signal.aborted) continue
        if (probeHost) {
          const stopped = new Promise(resolve => probeController.signal.addEventListener('abort', () => resolve(false), {once:true}))
          const ok = await Promise.race([probeHost(entry.host, probeController.signal, probeTimeoutMs), stopped])
          if (ok && !probeController.signal.aborted) return true
        } else if (probeUrlBuilder) {
          const url = probeUrlBuilder(entry.host, probeCursor++)
          const res = await defaultRequest(url, 0, probeController.signal, 0, {
            connectTimeoutMs: probeTimeoutMs,
            responseTimeoutMs: probeTimeoutMs,
            allowInsecure: options.allowInsecure === true
          })
          if (res.statusCode === 429 || res.statusCode === 503) {
            res.destroy()
            const ra = parseRetryAfterMs(res.headers && res.headers['retry-after']) || (res.statusCode===429 ? 5000 : 0)
            if (ra > 0) {
              limited = {retryAfterMs:ra, isRateLimit:res.statusCode === 429}
              try { recovery?.block(limited.isRateLimit ? null : entry.host, ra) }
              catch (error) { error.fatalLocal=true; throw error }
              const until = monotonicMs() + ra
              hostRateLimits.set(entry.host, Math.max(hostRateLimits.get(entry.host) || 0, until))
              if (res.statusCode === 429) {
                serviceRateLimitUntil = Math.max(serviceRateLimitUntil, until)
              }
            }
            continue
          }
          res.destroy()
          if (res.statusCode >= 200 && res.statusCode < 400) {
            return true
          }
        }
      } catch (error) {
        if (queueAbort.signal.aborted) throw Error('paused')
        if (error.fatalLocal) throw error
      } finally {
        if (grant) channel.release(grant.id, limited)
        clearTimeout(timeout)
        queueAbort.signal.removeEventListener('abort', stop)
      }
    }
    return false
  }

  function isFatalError(error) {
    if (!error) return false
    if (signal && signal.aborted) return true
    if (error.message === 'paused' || error.message === 'path' || error.message === 'occupied' || error.message === 'manifest') return true
    if (error.code === 'ENOSPC' || error.message === 'space') return true
    if (error.fatalLocal || TRANSIENT_FS_CODES.has(error.code) ||
        ['EIO','EROFS','ENOENT','ENOTDIR','EISDIR','EEXIST','EMFILE','ENFILE','EDQUOT'].includes(error.code)) return true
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
        queueAbort.signal.removeEventListener('abort', onQueueAbort)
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
            onStateChange('downloading')
            schedule()
          }, Math.max(20, waitRemaining))
          onStateChange('waiting', Date.now() + Math.ceil(waitRemaining))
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
          if ((item.task.totalAttempts || 0) >= maxTotalAttempts) {
            item.task.lastError ||= makeNetError('network', {exhausted:true})
            failed.push(item.task)
            continue
          }
          const hostEntry = pickHost(item.task.totalAttempts)
          const reqAddressVersion = addressVersion
          item.task.lastHost = hostEntry.host
          item.task.lastHostIndex = hostEntry.index
          // Production tasks can finish locally. Count only calls to the resource transport.
          const beforeAttempts=item.task.totalAttempts
          const countRequest = () => {
            try { recovery?.reserve(item.task) } catch (error) {error.fatalLocal=true;throw error}
            item.roundAttempts++
            item.task.totalAttempts++
          }
          const request = (...args) => {
            countRequest()
            return options.requestFn(...args)
          }
          active++

          ;(async () => {
            try {
              const grant = channel && await acquire(hostEntry, queueAbort.signal)
              let dlResult, failure
              try {
                if (queueAbort.signal.aborted) throw Error('paused')
                if (channel && (!grant || offlineActive || reqAddressVersion !== addressVersion ||
                    hostBlockedUntil(hostEntry) > monotonicMs())) {
                  ready.unshift(item)
                  return
                }
                if (!options.requestFn) countRequest()
                if (session.space?.needsCheck) await session.space.check(queueAbort.signal)
                dlResult = await downloadTask(item.task, hostEntry.host, queueAbort.signal, request)
              } catch (error) {
                if (error.httpStatus===429 && !error.retryAfterMs) {
                  error.retryAfterMs=5000
                  error.isRateLimit=true
                }
                failure = error
                if (error.retryAfterMs > 0) recovery?.block(error.isRateLimit ? null : hostEntry.host, error.retryAfterMs)
                throw error
              } finally {
                if (grant) channel.release(grant.id, failure)
              }
              if (queueAbort.signal.aborted) throw Error('paused')
              let ok
              try { ok = await verifyTask(item.task) }
              catch (error) { error.fatalLocal=true; throw error }
              if (queueAbort.signal.aborted) throw Error('paused')
              if (!ok) {
                if (exists(item.task.target)) fs.unlinkSync(item.task.target)
                onTaskReset(item.task)
                throw makeNetError('checksum', {nonNodeError: true})
              }
              const realNetworkSuccess = !dlResult || typeof dlResult !== 'object'
                ? true
                : dlResult.transferredBytes > 0
              if (realNetworkSuccess && reqAddressVersion === addressVersion) authRefreshAttempted = false
              recovery?.verified(item.task)
              recordHostSuccess(hostEntry, realNetworkSuccess)
            } catch (error) {
              if (fatalError) {
                return
              }
              // A local failure before transport cannot consume the CDN retry budget.
              if (item.task.totalAttempts===beforeAttempts && error.message!=='checksum') error.fatalLocal=true
              if (isFatalError(error)) {
                if (!fatalError) {
                  fatalError = (signal && signal.aborted) ? Error('paused') : error
                  queueAbort.abort()
                }
                return
              }
              if (item.task.fullOnly) {
                if (error.httpStatus === 416) error.message = 'manifest'
                error.failFast = true
                item.task.lastError = error
                failed.push(item.task)
                return
              }
              if (error.httpStatus === 416) {
                if (!error.fullRetry) {
                  item.task.lastError = makeNetError('manifest', {httpStatus:416, failFast:true})
                  failed.push(item.task)
                  return
                }
                item.task.fullOnly = true
              }
              recordHostFailure(hostEntry, error)

              const canRetry = item.roundAttempts < maxAttemptsInRound && item.task.totalAttempts < maxTotalAttempts
              const hasTotalBudget = item.task.totalAttempts < maxTotalAttempts

              if (error.refreshRequired || [401,403,404,410].includes(error.httpStatus)) {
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

              if (!hasTotalBudget && (error.isRateLimit || error.retryAfterMs > 0)) error.rateLimitExceeded = true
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
                const retryIdx = Math.max(0, Math.min(item.roundAttempts - 1, retryBackoffMs.length - 1))
                const baseDelay = retryBackoffMs[retryIdx]
                const extra = Math.floor(Math.random() * 250)
                // Per-host deadlines are already enforced when choosing a node.
                const retryDelay = baseDelay + extra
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
    for (const task of remaining) {
      // Rebuild offsets from the caller's fresh disk/manifest checks, never from a stale snapshot.
      if (recovery) recovery.progress(0,task,task.received || 0)
      task.totalAttempts = Math.max(session.attempts?.get(task.name.toLowerCase()) || 0, task.totalAttempts || 0, recovery?.used(task) || 0)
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
      if (firstErr && remaining.some(t => t.totalAttempts >= maxTotalAttempts)) firstErr.exhausted = true
      if (firstErr) throw firstErr
      throw Error('network')
    }
  } catch (error) {
    if (recovery) {
      try { recovery.save(error.exhausted ? 'exhausted' : signal?.aborted ? 'paused' : 'stopped') } catch (_) {}
    }
    if (error.nextManifest) {
      session.attempts = new Map(tasks.map(t => [t.name.toLowerCase(), t.totalAttempts]))
      Object.assign(session, {hostRateLimits, serviceRateLimitUntil, offlineWaitUsedMs})
    }
    throw error
  } finally {
    if (signal) signal.removeEventListener('abort', onParentAbort)
  }
}

module.exports = {
  fileToken, installGuard,
  TRANSIENT_FS_CODES,
  monotonicMs,
  sleep,
  computeManifestHash,
  withManifestReplan,
  controlMessage,
  checkPause,
  connectCoordinator,
  reserveSpace, spaceMargin,
  openRecovery,
  tempPath,
  prepareLocalFiles,
  writeCriticalJson,
  writeFinalResult,
  createProgressReporter,
  secureUrl,
  retryMetadata,
  parseRetryAfterMs,
  isConnectivityError,
  failureDetails,
  defaultRequest,
  parseContentRange,
  downloadFileResilient,
  runDownloadQueue
}
