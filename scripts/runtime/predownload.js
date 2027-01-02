const crypto = require('crypto')
const fs = require('fs')
const path = require('path')
const core = require('./download-core')

const PREDOWNLOAD_DIRECTORY = '.predownload'
const STAGE_DIRECTORY = '.yostar-install'
const CONFIG_NAME = 'game-launcher-config.json'
const MANIFEST_NAME = 'manifest.json'

const exists = file => fs.existsSync(file)
const mkdir = dir => fs.mkdirSync(dir, {recursive: true})
const readJson = file => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, ''))

function writeJson(file, data) {
  core.writeCriticalJson(file, data)
}

function validVersion(v) {
  return typeof v === 'string' && /^[0-9]+(?:\.[0-9]+){1,3}$/.test(v) &&
    v.split('.').every(n => Number(n) <= 2147483647)
}
function validFormal(game) {
  const min = game?.game_lowest_version
  return validVersion(game?.game_latest_version) &&
    (min == null || min === '' || validVersion(min) && versionCompare(min, game.game_latest_version) <= 0)
}

function versionCompare(v1 = '', v2 = '') {
  const a = String(v1 || '').split('.')
  const b = String(v2 || '').split('.')
  const len = Math.max(a.length, b.length)
  for (let i = 0; i < len; i++) {
    const n1 = parseInt(a[i] || '0', 10) || 0
    const n2 = parseInt(b[i] || '0', 10) || 0
    if (n1 > n2) return 1
    if (n1 < n2) return -1
  }
  return 0
}

function parseCapacity(value) {
  if (typeof value === 'number') {
    return Number.isSafeInteger(value) && value >= 0 ? value : null
  }
  if (typeof value !== 'string') return null
  const match = /^\s*(\d+(?:\.\d+)?)\s*(B|KB|MB|GB|TB)?\s*$/i.exec(value)
  if (!match) return null
  const power = ['B', 'KB', 'MB', 'GB', 'TB'].indexOf((match[2] || 'B').toUpperCase())
  const bytes = Math.ceil(Number(match[1]) * Math.pow(1024, power))
  return Number.isSafeInteger(bytes) && bytes >= 0 ? bytes : null
}

function parsePredownloadTarget(value, formalVersion, descriptionUrl = '') {
  if (value === null || value === undefined) return null
  if (typeof value !== 'object') throw Error('PREDOWNLOAD_CONFIG_INVALID')
  if (value.version_type !== undefined && value.version_type !== 1) return null
  for (const flag of [value.is_online, value.is_effective, value.is_preload]) {
    if (flag !== undefined && flag !== true && flag !== 1) return null
  }
  const version = typeof value.game_latest_version === 'string' ? value.game_latest_version.trim() : ''
  const basis = typeof value.game_latest_file_path === 'string' ? value.game_latest_file_path.trim() : ''
  if (!validVersion(version) || !basis) return null
  if (formalVersion && versionCompare(version, formalVersion) <= 0) return null
  const decompressionSize = value.decompression_size == null ? null : parseCapacity(value.decompression_size)
  const size = parseCapacity(value.size == null ? 0 : value.size)
  if ((value.decompression_size != null && decompressionSize === null) || size === null) {
    throw Error('PREDOWNLOAD_CONFIG_INVALID')
  }
  let safeUrl = ''
  if (typeof descriptionUrl === 'string' && descriptionUrl.trim()) {
    try {
      const parsed = new URL(descriptionUrl.trim())
      if (parsed.protocol === 'https:' || parsed.protocol === 'http:') {
        safeUrl = parsed.href
      }
    } catch (_) {}
  }
  return {
    version,
    basis,
    size,
    decompression_size: decompressionSize,
    description_url: safeUrl
  }
}

function getCacheDirectory(gamePath, target) {
  const version = encodeURIComponent(String(target.version)).slice(0, 60)
  const hash = crypto
    .createHash('sha256')
    .update(`${target.version}\0${target.basis}`)
    .digest('hex')
    .slice(0, 16)
  return path.join(path.resolve(gamePath), PREDOWNLOAD_DIRECTORY, `v-${version}-${hash}`, 'data')
}

function normalizeManifestPath(value) {
  if (typeof value !== 'string' || value.startsWith('\\')) throw Error('path')
  const original = value.replace(/\\/g, '/')
  if (original.startsWith('//')) throw Error('path')
  const name = original.replace(/^\//, '')
  const parts = name.split('/')
  if (
    parts.some(
      part =>
        !part ||
        part === '.' ||
        part === '..' ||
        /[\\:*?"<>|\x00-\x1f]|[. ]$/.test(part) ||
        /^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)/i.test(part)
    ) ||
    parts[0].toLowerCase() === PREDOWNLOAD_DIRECTORY ||
    parts[0].toLowerCase() === STAGE_DIRECTORY
  ) {
    throw Error('path')
  }
  return name
}

function validateManifest(manifest) {
  if (!manifest || typeof manifest.source !== 'string' || !manifest.source || !Array.isArray(manifest.file) || !manifest.file.length) {
    throw Error('manifest')
  }
  const seen = new Set([CONFIG_NAME, MANIFEST_NAME])
  const parents = new Set()
  let total = 0
  const files = manifest.file.map(item => {
    if (!item || typeof item.path !== 'string') throw Error('manifest')
    const name = normalizeManifestPath(item.path)
    const key = name.toLowerCase()
    const size = Number(item.size)
    if (parents.has(key) || [item.size,item.hash].some(v => typeof v === 'number' && !Number.isSafeInteger(v))) throw Error('manifest')
    for (let i = key.indexOf('/'); i !== -1; i = key.indexOf('/', i + 1)) {
      const parent = key.slice(0, i)
      if (seen.has(parent)) throw Error('manifest')
      parents.add(parent)
    }
    if (seen.has(key) || !/^\d+$/.test(String(item.size)) || !Number.isSafeInteger(size) || size < 0 || !/^\d+$/.test(String(item.hash))) {
      throw Error('manifest')
    }
    seen.add(key)
    total += size
    if (!Number.isSafeInteger(total)) throw Error('manifest')
    return {path: name, size: String(size), hash: String(item.hash)}
  })
  return {source: manifest.source, file: files}
}

function ensureSafePath(root, destination) {
  const resolvedRoot = path.resolve(root)
  const resolvedDest = path.resolve(destination)
  const rel = path.relative(resolvedRoot, resolvedDest)
  if (rel.startsWith('..') || path.isAbsolute(rel)) throw Error('path')
  let cur = resolvedRoot
  const parts = rel ? rel.split(path.sep) : []
  for (const part of ['', ...parts]) {
    if (part) cur = path.join(cur, part)
    const stat = fs.lstatSync(cur, {throwIfNoEntry: false})
    if (stat && stat.isSymbolicLink()) throw Error('path')
  }
  return resolvedDest
}

function secure(value) {
  return core.secureUrl(value)
}

function defaultRequest(url, start, signal, redirects = 0) {
  return core.defaultRequest(url, start, signal, redirects)
}

function monotonicMs() {
  return Number(process.hrtime.bigint()) / 1e6
}

class TokenBucketLimiter {
  constructor(limitKb = 0) {
    this.rate = this.tokens = 0
    this.lastRefill = monotonicMs()
    this.waiters = []
    this.timer = null
    this.setLimitKb(limitKb)
  }

  setLimitKb(limitKb) {
    const n = Number(limitKb)
    const next = Number.isFinite(n) && n > 0 ? Math.max(1, Math.min(99999, Math.floor(n))) * 1024 : 0
    if (next === this.rate) return
    this.rate = next
    this.tokens = Math.min(this.tokens, next)
    this.lastRefill = monotonicMs()
    this._pump()
  }

  // One timer and a FIFO shared by all streams. A stream rejoins at the tail after each slice.
  _pump() {
    clearTimeout(this.timer)
    this.timer = null
    const now = monotonicMs()
    this.tokens = Math.min(this.rate, this.tokens + Math.max(0, now - this.lastRefill) * this.rate / 1000)
    this.lastRefill = now
    while (this.waiters.length) {
      const next = this.waiters[0]
      const grant = this.rate ? Math.min(next.bytes, Math.floor(this.rate / 4)) : next.bytes
      if (this.rate && this.tokens < grant) {
        this.timer = setTimeout(() => this._pump(), Math.ceil((grant - this.tokens) * 1000 / this.rate))
        return
      }
      if (this.rate) this.tokens -= grant
      this.waiters.shift()
      next.signal?.removeEventListener('abort', next.abort)
      next.resolve(grant)
    }
  }

  async consume(bytes, signal, allowSlice = false) {
    let remaining = bytes
    while (remaining > 0) {
      if (signal?.aborted) throw Error('paused')
      if (!this.rate) return bytes
      const granted = await new Promise((resolve, reject) => {
        const waiter = {bytes: remaining, signal, resolve}
        waiter.abort = () => {
          this.waiters.splice(this.waiters.indexOf(waiter), 1)
          reject(Error('paused'))
          this._pump()
        }
        signal?.addEventListener('abort', waiter.abort, {once:true})
        this.waiters.push(waiter)
        this._pump()
      })
      if (allowSlice) return granted
      remaining -= granted
    }
    return bytes
  }
}

async function reuseCachedFiles(gamePath, target, files, validFn) {
  const cacheDir = getCacheDirectory(gamePath, target)
  const reused = []
  if (!exists(cacheDir)) return reused
  for (const item of files) {
    const name = normalizeManifestPath(item.path)
    const src = ensureSafePath(gamePath, path.join(cacheDir, `${name}.tmp`))
    const dst = ensureSafePath(gamePath, path.join(path.resolve(gamePath), name))
    if (await validFn(dst, item)) continue
    const stat = fs.lstatSync(src, {throwIfNoEntry: false})
    if (!stat || !stat.isFile() || stat.size !== Number(item.size)) continue
    if (!(await validFn(src, item))) continue
    const tmpTarget = ensureSafePath(gamePath, path.join(path.resolve(gamePath), STAGE_DIRECTORY, 'new', name))
    mkdir(path.dirname(tmpTarget))
    const copyTmp = core.tempPath(tmpTarget)
    fs.copyFileSync(src, copyTmp, fs.constants.COPYFILE_EXCL)
    try {
      if (!(await validFn(copyTmp, item))) throw Error('checksum')
      fs.renameSync(copyTmp, tmpTarget)
    } catch (err) {
      try { fs.unlinkSync(copyTmp) } catch (_) {}
      throw err
    }
    reused.push(name)
  }
  return reused
}

function hasSymlinkDeep(dir) {
  const stack = [dir]
  while (stack.length > 0) {
    const cur = stack.pop()
    const stat = fs.lstatSync(cur, {throwIfNoEntry: false})
    if (!stat) continue
    if (stat.isSymbolicLink()) return true
    if (stat.isDirectory()) {
      for (const entry of fs.readdirSync(cur, {withFileTypes: true})) {
        if (entry.isSymbolicLink()) return true
        if (entry.isDirectory()) stack.push(path.join(cur, entry.name))
      }
    }
  }
  return false
}

// Index directories once. Extra caches are read-only sources, never resumable prefixes.
function releaseCaches(root, id, version, exact) {
  const base = ensureSafePath(root, path.join(root, PREDOWNLOAD_DIRECTORY))
  if (!exists(base)) return []
  const result = []
  for (const entry of fs.readdirSync(base, {withFileTypes:true})) {
    if (!entry.isDirectory() || !/^v-[0-9.]+-[a-f0-9]{16}$/.test(entry.name)) continue
    try {
      const dir = path.join(base, entry.name)
      const data = ensureSafePath(root, path.join(dir, 'data'))
      if (data.toLowerCase() === exact.toLowerCase()) continue
      const meta = readJson(ensureSafePath(root, path.join(dir, 'meta.json')))
      if (meta?.id !== id || !validVersion(meta.version) || versionCompare(meta.version,version)>0 ||
          typeof meta.basis !== 'string' || !meta.basis || getCacheDirectory(root,meta) !== data) continue
      result.push({data, version:meta.version})
    } catch (_) { /* Unrelated or unreadable directory. */ }
  }
  return result.sort((a,b)=>versionCompare(b.version,a.version) || a.data.localeCompare(b.data)).map(x=>x.data)
}

function clearObsoletePredownloadCaches(gamePath, installedVersion, expectedGameId = null, stats = {bytes:0, deferred:0}) {
  if (!expectedGameId) return 0
  if (!/^\d+(?:\.\d+)*$/.test(String(installedVersion || ''))) return 0
  const resolvedRoot = path.resolve(gamePath)
  const preRoot = path.join(resolvedRoot, PREDOWNLOAD_DIRECTORY)
  if (!exists(preRoot)) return 0
  ensureSafePath(resolvedRoot, preRoot)
  let removed = 0
  for (const entry of fs.readdirSync(preRoot, {withFileTypes: true})) {
    if (!entry.isDirectory()) continue
    const match = /^v-(\d+(?:\.\d+)*)-[a-f0-9]{16}$/.exec(entry.name)
    if (!match || versionCompare(match[1], installedVersion) > 0) continue
    const dir = ensureSafePath(resolvedRoot, path.join(preRoot, entry.name))
    if (hasSymlinkDeep(dir)) continue
    // Require valid meta.json ownership proof before deleting any cache directory.
    const metaFile = path.join(dir, 'meta.json')
    if (!exists(metaFile)) continue
    try {
      const meta = readJson(metaFile)
      if (!meta || !validVersion(meta.version) || !meta.basis || meta.version !== match[1]) continue
      if (expectedGameId && meta.id !== expectedGameId) continue
      const expectedDir = path.dirname(getCacheDirectory(resolvedRoot, {version: meta.version, basis: meta.basis || ''}))
      if (path.resolve(expectedDir).toLowerCase() !== path.resolve(dir).toLowerCase()) continue
      const trusted = {...meta.cleanupOnly, ...meta.trustedPartials}
      const data = path.join(dir,'data')
      for (const [key, hash] of Object.entries(trusted)) {
        if (!meta.manifestHash || hash !== meta.manifestHash) continue
        const file = ensureSafePath(dir, path.join(data, normalizeManifestPath(key) + '.tmp'))
        const stat = fs.lstatSync(file, {throwIfNoEntry:false})
        if (stat?.isFile()) {
          fs.unlinkSync(file)
          stats.bytes += stat.size
        }
        for (let p=path.dirname(file); p!==data && exists(p) && !fs.readdirSync(p).length; p=path.dirname(p)) fs.rmdirSync(p)
      }
      if (exists(data) && !fs.readdirSync(data).length) fs.rmdirSync(data)
      // A matching directory marker alone does not authorize deleting mixed contents.
      if (fs.readdirSync(dir).some(name => name !== 'meta.json')) continue
      fs.unlinkSync(metaFile)
      fs.rmdirSync(dir)
    } catch (_) {
      stats.deferred++
      continue
    }
    removed++
  }
  try {
    if (exists(preRoot) && fs.readdirSync(preRoot).length === 0) fs.rmdirSync(preRoot)
  } catch (_) {}
  return removed
}

async function computePlan(root, target, manifest, validFn, trustPartials = false, isPartialTrustedFn = null) {
  const cacheDir = getCacheDirectory(root, target)
  const needDownload = []
  let downloadSize = 0
  let requiredSpace = 0
  let cachedBytes = 0
  let complete = true

  for (const item of manifest.file) {
    const name = normalizeManifestPath(item.path)
    const local = ensureSafePath(root, path.join(root, name))
    if (await validFn(local, item)) continue
    const size = Number(item.size)
    downloadSize += size
    const cached = ensureSafePath(root, path.join(cacheDir, `${name}.tmp`))
    const stat = fs.lstatSync(cached, {throwIfNoEntry: false})
    if (stat && stat.isFile() && stat.size === size && (await validFn(cached, item))) {
      cachedBytes += size
      needDownload.push({name, item, size, cached: size, complete: true})
      continue
    }
    complete = false
    const allowedPartial = trustPartials && (!isPartialTrustedFn || isPartialTrustedFn(name))
    const partial = allowedPartial && stat && stat.isFile() && stat.size > 0 && stat.size < size ? stat.size : 0
    cachedBytes += partial
    requiredSpace += size - partial
    needDownload.push({name, item, size, cached: partial, complete: false})
  }

  return {
    cacheDir,
    needDownload,
    downloadSize,
    requiredSpace,
    cachedBytes,
    noDownloadRequired: needDownload.length === 0,
    complete: needDownload.length > 0 && complete
  }
}

async function downloadFile(url, target, size, signal, limiter, requestFn, onProgress, onReset, verifyFile, fullOnly, space, onNetwork, restartCovered) {
  return await core.downloadFileResilient({
    url,
    target,
    size,
    signal,
    limiter,
    requestFn,
    fullOnly,
    space,
    verifyFile,
    onNetwork, restartCovered,
    onProgress,
    onReset
  })
}

async function execute(job, api, report, signal, limiter, session) {
  const root = path.resolve(job.folder)
  if (!exists(root) || fs.lstatSync(root).isSymbolicLink()) throw Error('path')
  const configFile = ensureSafePath(root, path.join(root, CONFIG_NAME))
  if (!exists(configFile)) throw Error('path')
  const unchanged = core.installGuard(root)
  const localConfig = readJson(configFile)
  if (!job.id || localConfig?.tag !== job.id) throw Error('path')
  const localVersion = String(localConfig?.version || '').trim()
  if (!validVersion(localVersion)) throw Error('version')
  const stage=ensureSafePath(root,path.join(root,STAGE_DIRECTORY))
  if (['journal','owner','imports','committed'].some(name=>exists(path.join(stage,name+'.json'))))
    throw Error('cache_conflict')

  report('checking', 0)
  const readTarget = async signal => {
    const formal = await core.retryMetadata(sig => api.game(sig), signal)
    if (!validFormal(formal)) throw Error('network')
    if (formal.game_lowest_version && versionCompare(localVersion, formal.game_lowest_version) < 0) {
      throw Error('unavailable')
    }
    const preloadRaw = await core.retryMetadata(sig => api.preload(sig), signal)
    const target = parsePredownloadTarget(preloadRaw, formal.game_latest_version, job.descriptionUrl || '')
    if (!target || versionCompare(target.version, localVersion) <= 0) {
      throw Error('unavailable')
    }
    if (job.version && target.version !== job.version) throw Error('unavailable')
    if (job.basis && target.basis !== job.basis) throw Error('unavailable')
    return target
  }
  const target = await readTarget(signal)

  if (session.nextManifest && (session.version !== target.version || session.basis !== target.basis)) throw Error('unavailable')
  Object.assign(session, {version:target.version, basis:target.basis})
  const fetchManifest = async sig => {
    const url = await core.retryMetadata(() => api.manifestUrl({version: target.version, path: target.basis}), sig)
    if (!url) throw Error('manifest')
    return core.retryMetadata(() => api.manifest(typeof api.requestFn === 'function' ? url : secure(url).href), sig)
  }
  const rawManifest = session.nextManifest || await fetchManifest(signal)
  const manifest = validateManifest(rawManifest)
  const manifestHash = core.computeManifestHash(manifest.file)

  const cacheDirCheck = getCacheDirectory(root, target)
  const cacheVersionDir = path.dirname(cacheDirCheck)
  const metaFile = ensureSafePath(root, path.join(cacheVersionDir, 'meta.json'))
  let existingMeta = null
  if (exists(metaFile)) {
    try { existingMeta = readJson(metaFile) } catch (_) { throw Error('path') }
    if (!existingMeta ||
        (job.id && existingMeta.id !== job.id) ||
        existingMeta.version !== target.version ||
        existingMeta.basis !== target.basis) {
      throw Error('path')
    }
  } else if (exists(cacheVersionDir)) {
    // Refuse to take over or overwrite an unowned existing cache directory.
    throw Error('cache_conflict')
  }
  const trustPartials = !!(existingMeta && existingMeta.manifestHash === manifestHash)
  const hasPerFileTrustMap = !!(trustPartials && existingMeta.trustedPartials && typeof existingMeta.trustedPartials === 'object')
  const isPartialTrusted = name => {
    if (!trustPartials) return false
    if (hasPerFileTrustMap) {
      return existingMeta.trustedPartials[name.toLowerCase()] === manifestHash
    }
    return false
  }

  const valid = async (file, item) => {
    if (signal.aborted) throw Error('paused')
    const info = fs.lstatSync(file, {throwIfNoEntry: false})
    if (!info || info.isSymbolicLink() || !info.isFile() || info.size !== Number(item.size)) return false
    return String(await api.hash(file)) === String(item.hash)
  }

  const restarts=Object.assign(Object.create(null),trustPartials ? existingMeta.restarts : null)
  const mustRestart=name=>restarts[name.toLowerCase()]===manifestHash
  const plan = await computePlan(root,target,manifest,valid,trustPartials,
    name=>isPartialTrusted(name) && !mustRestart(name))
  if (job.protocol===1 && !plan.noDownloadRequired && !plan.complete)
    plan.requiredSpace+=core.spaceMargin(plan.needDownload.filter(e=>!e.complete).length)
  if (signal.aborted) throw Error('paused')
  const verifyAll = async () => {
    for (const item of manifest.file) {
      const name = normalizeManifestPath(item.path)
      const local = ensureSafePath(root, path.join(root, name))
      if (await valid(local, item)) continue
      const cached = ensureSafePath(root, path.join(plan.cacheDir, `${name}.tmp`))
      if (await valid(cached, item)) continue
      throw Error('checksum')
    }

    if (signal.aborted) throw Error('paused')
  }
  unchanged()
  const remainingDownloadSize = plan.downloadSize - plan.cachedBytes
  if (job.mode === 'plan') {
    return {
      manifestHash, cachedBytes:plan.cachedBytes, remainingDownloadSize,
      volume:String(fs.statSync(root,{bigint:true}).dev),
      state: 'plan',
      version: target.version,
      basis: target.basis,
      downloadSize: plan.downloadSize,
      requiredSpace: plan.requiredSpace,
      fileCount: plan.needDownload.length,
      noDownloadRequired: plan.noDownloadRequired,
      complete: plan.complete
    }
  }

  // Recheck consent before reserving space, creating cache files or contacting a CDN.
  const approved = job.approved
  if ((approved || job.protocol != null) && (!approved || approved.manifestHash !== manifestHash ||
      !Number.isSafeInteger(approved.remainingDownloadSize) || remainingDownloadSize > approved.remainingDownloadSize ||
      !Number.isSafeInteger(approved.requiredSpace) || plan.requiredSpace > approved.requiredSpace)) {
    throw Error('plan_changed')
  }
  if (plan.noDownloadRequired || plan.complete) {
    await verifyAll()
    return {
      state: 'done',
      version: target.version,
      basis: target.basis,
      received: plan.downloadSize,
      total: plan.downloadSize
    }
  }

  ensureSafePath(root, plan.cacheDir)
  const space = await core.reserveSpace(session, root, plan.requiredSpace, signal)

  const needsNetwork = plan.needDownload.some(entry => !entry.complete && entry.size > 0)
  const domains = needsNetwork ? await core.retryMetadata(() => api.domains(), signal) : null
  let hosts = [...new Set([domains?.primary_cdn, domains?.back_up_cdn].filter(Boolean))]
  if (needsNetwork && !hosts.length) throw Error('manifest')

  unchanged()
  // A directory can appear or change ownership during hashing or network waits.
  ensureSafePath(root, metaFile)
  if (existingMeta ? !exists(metaFile) || JSON.stringify(readJson(metaFile)) !== JSON.stringify(existingMeta)
                   : exists(cacheVersionDir)) throw Error('cache_conflict')
  if (signal.aborted) throw Error('paused')
  for (const e of plan.needDownload) {
    if (!e.cached) continue
    const file=ensureSafePath(root,path.join(plan.cacheDir,e.name+'.tmp'))
    if (fs.lstatSync(file,{throwIfNoEntry:false})?.size!==e.cached) throw Error('plan_changed')
  }
  const nextTrustedPartials = Object.create(null)
  if (hasPerFileTrustMap) {
    for (const [k, v] of Object.entries(existingMeta.trustedPartials)) {
      if (v === manifestHash) nextTrustedPartials[k] = v
    }
  }
  for (const entry of plan.needDownload) {
    if (!entry.complete) {
      nextTrustedPartials[entry.name.toLowerCase()] = manifestHash
    }
  }

  if (!exists(cacheVersionDir)) {
    // Initialize a brand-new cache version directory atomically with meta.json so failures never leave an unowned dir.
    const preRoot = path.dirname(cacheVersionDir)
    ensureSafePath(root, preRoot)
    mkdir(preRoot)
    const initDir = fs.mkdtempSync(cacheVersionDir + '.init-')
    try {
      mkdir(path.join(initDir, 'data'))
      core.writeCriticalJson(path.join(initDir, 'meta.json'), {
        id: job.id || '',
        version: target.version,
        basis: target.basis,
        manifestHash,
        trustedPartials: nextTrustedPartials
      })
      if (exists(cacheVersionDir)) throw Error('cache_conflict')
      fs.renameSync(initDir, cacheVersionDir)
    } catch (err) {
      try { if (exists(initDir)) fs.rmSync(initDir, {recursive: true, force: true}) } catch (_) {}
      throw err
    }
  } else {
    mkdir(ensureSafePath(root,plan.cacheDir))
    // Keep unproven old bytes separate instead of relabelling or deleting them.
    for (const entry of plan.needDownload) {
      if (entry.complete) continue
      if (entry.size > 0 && isPartialTrusted(entry.name)) continue
      const stale = ensureSafePath(root, path.join(plan.cacheDir, `${entry.name}.tmp`))
      if (exists(stale)) {
        if (!fs.lstatSync(stale).isFile()) throw Error('cache_conflict')
        if (existingMeta.manifestHash && existingMeta.trustedPartials?.[entry.name.toLowerCase()] === existingMeta.manifestHash) {
          fs.unlinkSync(stale)
        } else {
          const old = fs.mkdtempSync(path.join(cacheVersionDir, 'preserved-'))
          fs.renameSync(stale, path.join(old, path.basename(stale)))
        }
      }
    }
    // A change of manifest must not turn a deletion receipt into a resumable prefix.
    const cleanupOnly = Object.create(null)
    for (const [key, hash] of Object.entries({...existingMeta.cleanupOnly, ...existingMeta.trustedPartials})) {
      if (hash && hash === existingMeta.manifestHash && !nextTrustedPartials[key]) cleanupOnly[key] = manifestHash
    }
    // Record per-file manifest ownership so skipped files' old .tmp partials can never inherit new manifestHash.
    core.writeCriticalJson(metaFile, {
      id: job.id || '',
      version: target.version,
      basis: target.basis,
      manifestHash,
      cleanupOnly, restarts, trustedPartials: nextTrustedPartials
    })
  }
  const requestFn = api.requestFn || defaultRequest

  const queue = plan.needDownload.filter(entry => !entry.complete).map(entry => ({
    ...entry,
    target: ensureSafePath(root, path.join(plan.cacheDir, `${entry.name}.tmp`)),
    fullOnly: mustRestart(entry.name), received: entry.cached
  }))

  await core.prepareLocalFiles(queue, task => valid(task.target, task.item), signal)
  let received = plan.cachedBytes
  const total = plan.downloadSize
  const buildUrl = (host, name) => {
    const base = typeof api.requestFn === 'function' ? new URL(host) : secure(host)
    base.pathname = (manifest.source + '/' + name).split('/').filter(Boolean).map(encodeURIComponent).join('/')
    return base.href
  }
  const emitProgress = (state = 'downloading', force = false, retryAt = 0) => {
    const pct = total > 0 ? Math.min(99, Math.floor((received * 100) / total)) : 99
    report(state, pct, Math.min(received, total), total, target.version, target.basis, force, session.networkBytes, retryAt)
  }
  const resetTask = task => {
    received = Math.max(0, received - task.received)
    task.received = 0
  }

  emitProgress('downloading', true)

  await core.runDownloadQueue({
    tasks: queue,
    manifestHash,
    session,
    requestFn,
    hosts,
    signal,
    allowInsecure: typeof api.requestFn === 'function',
    probeHost: api.probeHost || null,
    probeUrlBuilder: (host, i) => buildUrl(host, queue[i % queue.length].name),
    onAuthOrMissingRefresh: async (_err, refreshSignal) => {
      const sig = refreshSignal || signal
      let latest
      try { latest = await readTarget(sig) }
      catch (error) { error.fatalLocal = true; throw error }
      if (latest.version !== target.version || latest.basis !== target.basis)
        throw Object.assign(Error('unavailable'), {fatalLocal:true})
      unchanged()
      const refreshedDomains = await core.retryMetadata(() => api.domains(), sig)
      const refreshedHosts = [...new Set([refreshedDomains?.primary_cdn, refreshedDomains?.back_up_cdn].filter(Boolean))]
      const rawNext = await fetchManifest(sig)
      const nextManifest = validateManifest(rawNext)
      if (core.computeManifestHash(nextManifest.file) !== manifestHash) {
        throw Object.assign(Error('manifest'), {nextManifest:rawNext})
      }
      if (refreshedHosts.length) hosts = refreshedHosts
      manifest.source = nextManifest.source
      return {hosts}
    },
    onStateChange: (state, retryAt) => emitProgress(state, true, retryAt),
    onTaskReset: task => {
      space.written(-task.received)
      resetTask(task)
      if (approved && task.cached) throw Object.assign(Error('plan_changed'),{fatalLocal:true})
    },
    downloadTask: async (task, host, sig, request) => {
      if (approved && task.cached && (fs.statSync(task.target,{throwIfNoEntry:false})?.size||0)<task.cached)
        throw Object.assign(Error('plan_changed'),{fatalLocal:true})
      return await downloadFile(
        buildUrl(host, task.name),
        task.target,
        task.size,
        sig,
        limiter,
        request,
        count => {
          const delta = count - task.received
          space.written(delta)
          session.recovery?.progress(delta, task, count)
          received = Math.max(0, Math.min(total, received + delta))
          task.received = count
          emitProgress('downloading', false)
        },
        () => resetTask(task),
        file => valid(file, task.item),
        task.fullOnly,
        space,
        n => { session.networkBytes += n },
        () => {
          if (mustRestart(task.name)) return true
          if (!approved || !task.cached) return false
          // Remember only the restart requirement. Preserve the original prefix until verified.
          const meta=readJson(ensureSafePath(root,metaFile))
          if (meta.id!==job.id || meta.version!==target.version || meta.basis!==target.basis ||
              meta.manifestHash!==manifestHash) throw Object.assign(Error('cache_conflict'),{fatalLocal:true})
          restarts[task.name.toLowerCase()]=manifestHash
          core.writeCriticalJson(metaFile,{...meta,restarts})
          throw Object.assign(Error('plan_changed'),{fatalLocal:true})
        }
      )
    },
    verifyTask: task => valid(task.target, task.item),
    retryBackoffMs: api.retryBackoffMs,
    hostCooldownMs: api.hostCooldownMs,
    offlineProbeDelaysMs: api.offlineProbeDelaysMs,
    offlineBudgetMs: api.offlineBudgetMs
  })

  if (signal.aborted) throw Error('paused')

  emitProgress('checking', true)
  // Re-verify every file in the manifest before reporting completion.
  await verifyAll()
  unchanged()
  return {
    state: 'done',
    version: target.version,
    basis: target.basis,
    received: total,
    total
  }
}

async function run(file, output, api) {
  const job = readJson(file)
  const controller = new AbortController()
  const limiter = new TokenBucketLimiter(job.speedLimitKb || 0)
  const limitFile = file + '.limit'
  const limitAckFile = limitFile + '.ack'
  const pauseFile = file + '.pause'
  let appliedLimitSeq = 0
  let appliedLimitKb = limiter.rate > 0 ? Math.round(limiter.rate / 1024) : 0
  let acknowledgedSeq = -1
  let lastReportFn = null

  const applyLimitCommand = raw => {
    let seq, kb
    if (job.protocol != null) {
      const msg = core.controlMessage(raw, job, 'limit')
      if (!msg) return
      seq = msg.seq
      kb = msg.kb
    } else {
      const legacy = /^(?:(\d+):)?(\d+)$/.exec(raw.trim())
      if (!legacy) return
      seq = Number(legacy[1] || 0)
      kb = Number(legacy[2])
    }
    if (!Number.isSafeInteger(kb) || kb < 0 || !Number.isSafeInteger(seq) || seq < appliedLimitSeq) return
    if (seq === acknowledgedSeq && exists(limitAckFile)) return
    if (seq > appliedLimitSeq || (seq === 0 && acknowledgedSeq < 0)) {
      limiter.setLimitKb(kb)
      appliedLimitKb = limiter.rate > 0 ? Math.round(limiter.rate / 1024) : 0
      appliedLimitSeq = seq
      if (lastReportFn) lastReportFn()
    }
    const ack = {runId, appliedLimitSeq, appliedLimitKb}
    if (job.protocol != null) Object.assign(ack,{protocol:job.protocol,seq,state:'applied'})
    core.writeCriticalJson(limitAckFile, ack, 0)
    acknowledgedSeq = seq
  }

  const timer = setInterval(() => {
    if (core.checkPause(pauseFile, job, controller) || controller.signal.aborted) return
    if (exists(limitFile)) {
      try {
        applyLimitCommand(fs.readFileSync(limitFile, 'utf8'))
      } catch (_) {}
    }
    if (job.parent) {
      try {
        process.kill(job.parent, 0)
      } catch (e) {
        if (e.code === 'ESRCH') controller.abort()
      }
    }
  }, 250)

  const runId = job.runId || ''
  const reporter = core.createProgressReporter(output, 250, {runId,protocol:job.protocol})
  let lastState = {state: 'checking', percent: 0, received: 0, total: 0, version: job.version || '', basis: job.basis || ''}

  function report(state, percent, received, total, version, basis, force = false, networkBytes = lastState.networkBytes || 0, retryAt = lastState.retryAt || 0) {
    lastState = {
      networkBytes, retryAt,
      state: state || lastState.state,
      percent: percent != null ? percent : lastState.percent,
      received: received != null ? received : lastState.received,
      total: total != null ? total : lastState.total,
      version: version || lastState.version,
      basis: basis || lastState.basis
    }
    if (job.mode === 'plan') return
    reporter.report({
      networkBytes, retryAt,
      state: lastState.state,
      percent: lastState.percent,
      received: lastState.received,
      total: lastState.total,
      version: lastState.version,
      basis: lastState.basis,
      appliedLimitKb,
      appliedLimitSeq
    }, force)
  }
  lastReportFn = () => {
    if (job.mode === 'plan') return
    report(lastState.state, lastState.percent, lastState.received, lastState.total, lastState.version, lastState.basis, true)
  }

  let finalPayload = null, transfer
  try {
    const result = await core.withManifestReplan(session => {
      transfer=session
      return execute(job, api, report, controller.signal, limiter, session)
    }, controller, job, file)
    finalPayload = Object.assign({}, result, {runId, seq: reporter.getSeq() + 1})
  } catch (error) {
    if (error.name === 'AbortError' || error.message === 'paused') {
      finalPayload = {
        state: 'paused',
        percent: lastState.percent,
        received: lastState.received,
        total: lastState.total,
        version: lastState.version,
        basis: lastState.basis,
        runId,
        seq: reporter.getSeq() + 1
      }
    } else {
      finalPayload = {
        state: 'error',
        ...core.failureDetails(error, lastState.state),
        exhausted: !!error.exhausted,
        version: lastState.version,
        basis: lastState.basis,
        runId,
        seq: reporter.getSeq() + 1
      }
    }
  } finally {
    clearInterval(timer)
    reporter.stop()
  }
  finalPayload.networkBytes = transfer?.networkBytes || 0
  finalPayload.protocol = job.protocol
  finalPayload.progressWarning = reporter.diagnostics()
  try {
    return !!core.writeFinalResult(output, finalPayload)
  } catch (_) {
    return false
  }
}

module.exports = run
module.exports.PREDOWNLOAD_DIRECTORY = PREDOWNLOAD_DIRECTORY
module.exports.validVersion = validVersion
module.exports.validFormal = validFormal
module.exports.versionCompare = versionCompare
module.exports.parseCapacity = parseCapacity
module.exports.parsePredownloadTarget = parsePredownloadTarget
module.exports.getCacheDirectory = getCacheDirectory
module.exports.normalizeManifestPath = normalizeManifestPath
module.exports.validateManifest = validateManifest
module.exports.ensureSafePath = ensureSafePath
module.exports.reuseCachedFiles = reuseCachedFiles
module.exports.releaseCaches = releaseCaches
module.exports.clearObsoletePredownloadCaches = clearObsoletePredownloadCaches
module.exports.TokenBucketLimiter = TokenBucketLimiter
