const fs = require('fs')
const path = require('path')

const manifestName = 'manifest.json'
const configName = 'game-launcher-config.json'
const stageName = '.yostar-install'
const predownload = require('./predownload')
const core = require('./download-core')
const read = file => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, ''))
const exists = file => fs.existsSync(file)
const mkdir = dir => fs.mkdirSync(dir, {recursive:true})

function write(file, data) {
  core.writeCriticalJson(file, data, 5, true)
}

function relative(name) {
  const parts = name.replace(/^\//, '').split('/')
  if (parts.some(s => !s || /[\\:*?"<>|\x00-\x1f]|[. ]$/.test(s) ||
      /^(con|prn|aux|nul|com\d|lpt\d)(\.|$)/i.test(s)) ||
      parts[0].toLowerCase() === stageName ||
      parts[0].toLowerCase() === predownload.PREDOWNLOAD_DIRECTORY) throw Error('path')
  return parts.join('/')
}

function safe(root, name) {
  let file = root
  for (const part of relative(name).split('/')) {
    file = path.join(file,part)
    if (fs.lstatSync(file,{throwIfNoEntry:false})?.isSymbolicLink()) throw Error('path')
  }
  return file
}

function move(from, to) {
  mkdir(path.dirname(to))
  fs.renameSync(from,to)
}

function secure(value) {
  return core.secureUrl(value)
}

function extractChanges(record, expectedId = null) {
  if (!Array.isArray(record) && (!record || record.id !== expectedId ||
      record.schema !== undefined && record.schema !== 1 ||
      !record.version || !record.basis || !/^[a-f\d]{64}$/i.test(record.manifestHash) ||
      record.runId !== undefined && typeof record.runId !== 'string')) return null
  const list = Array.isArray(record)
    ? record
    : (record && typeof record === 'object' && Array.isArray(record.changes) ? record.changes : null)
  if (!list || !list.length) return null
  const seen = new Set()
  const dirs = new Set()
  for (const change of list) {
    if (!change || typeof change !== 'object' || typeof change.name !== 'string') return null
    if (change.remove !== undefined && typeof change.remove !== 'boolean') return null
    if (change.hadOriginal !== undefined && typeof change.hadOriginal !== 'boolean') return null
    let key
    try {
      key = relative(change.name).toLowerCase()
    } catch (_) {
      return null
    }
    if (seen.has(key) || dirs.has(key)) return null
    const parts = key.split('/')
    for (let i = 1; i < parts.length; i++) {
      const parent = parts.slice(0, i).join('/')
      if (seen.has(parent)) return null
      dirs.add(parent)
    }
    seen.add(key)
  }
  return list
}

async function copyVerifiedCandidate(from, to, verifyFn, signal) {
  mkdir(path.dirname(to))
  const tmp = core.tempPath(to)
  let copied = false
  try {
    fs.copyFileSync(from, tmp, fs.constants.COPYFILE_EXCL)
    copied = true
    if (!(await verifyFn(tmp))) return false
    if (signal.aborted) throw Error('paused')
    fs.renameSync(tmp, to)
    copied = false
    return true
  } finally {
    if (copied) try { fs.unlinkSync(tmp) } catch (_) {}
  }
}

// A file-to-directory transition is one journal entry. All descendants
// must be accounted for by the verified old (or new) manifest.
function checkTree(dir,entries,clean=false) {
  if (!Array.isArray(entries) || !entries.length || !fs.lstatSync(dir).isDirectory()) throw Error('path')
  const files=new Map(), dirs=new Set([dir])
  for (const {name,token} of entries) {
    const file=safe(dir,name)
    files.set(file.toLowerCase(),token)
    for (let p=path.dirname(file);p!==dir;p=path.dirname(p)) dirs.add(p)
    if ((!clean || exists(file)) && core.fileToken(file,true)!==token) throw Error('occupied')
  }
  const allowed=new Set([...dirs].map(p=>p.toLowerCase()))
  for (const p of dirs) {
    if (clean && !exists(p)) continue
    for (const item of fs.readdirSync(p,{withFileTypes:true})) {
      const key=path.join(p,item.name).toLowerCase()
      if (item.isDirectory()? !allowed.has(key) : !item.isFile() || !files.has(key)) throw Error('occupied')
    }
  }
  if (!clean) return
  for (const {name,token} of entries) {
    const file=safe(dir,name)
    if (exists(file) && core.fileToken(file,true)===token) fs.unlinkSync(file)
  }
  for (const p of [...dirs].sort((a,b)=>b.length-a.length)) if (exists(p)) fs.rmdirSync(p)
}

function groupTransitions(root,stage,changes) {
  const index=new Map(changes.map(c=>[c.name.toLowerCase(),c]))
  const children=new Set()
  for (const c of changes) {
    for (let i=c.name.indexOf('/');i>0;i=c.name.indexOf('/',i+1)) {
      const parent=index.get(c.name.slice(0,i).toLowerCase())
      if (!parent) continue
      if (!!parent.remove===!!c.remove || children.has(parent)) throw Error('path')
      const key=c.remove?'oldTree':'newTree'
      const file=c.remove?safe(root,c.name):safe(stage,'new/'+c.name)
      ;(parent[key] ||= []).push({name:c.name.slice(i+1),token:core.fileToken(file,true)})
      children.add(c)
      break
    }
  }
  for (const c of changes) {
    if (c.oldTree) checkTree(safe(root,c.name),c.oldTree)
    if (c.newTree) {
      checkTree(safe(stage,'new/'+c.name),c.newTree)
      delete c.remove
    }
  }
  return changes.filter(c=>!children.has(c))
}

function rollback(root, stage, expectedId = null) {
  const journal=safe(stage,'journal.json')
  if (!exists(journal)) return
  const changes=extractChanges(read(journal), expectedId)
  if (!changes) throw Error('path')
  // Pre-check every entry before moving any file so rollback never strands or loses an original file.
  for (const change of changes) {
    const file=safe(root,change.name)
    const backup=safe(stage,'old/'+change.name)
    const pending=safe(stage,'new/'+change.name)
    for (const p of [file, backup, pending]) {
      const st=fs.lstatSync(p,{throwIfNoEntry:false})
      if (st?.isDirectory()) {
        const old=p===backup || (p===file && !exists(backup))
        checkTree(p,old?change.oldTree:change.newTree)
      } else if (st && !st.isFile()) throw Error('path')
    }
    // An untouched (or already restored) replacement still has its pending file.
    const saved=exists(backup), current=exists(file), staged=exists(pending)
    if (saved && (change.hadOriginal===false || current && (change.remove || staged))) throw Error('path')
    if (!saved && change.hadOriginal!==false && (!current || (!change.remove && !staged))) throw Error('path')
    if (change.hadOriginal===false && (change.remove || current===staged)) throw Error('path')
  }
  for (const change of changes.slice().reverse()) {
    const file=safe(root,change.name)
    const backup=safe(stage,'old/'+change.name)
    const pending=safe(stage,'new/'+change.name)
    if (!change.remove && !exists(pending) && exists(file)) move(file,pending)
    if (exists(backup)) move(backup,file)
  }
  fs.unlinkSync(journal)
}

function validatePublished(dir,meta) {
  const local=read(safe(dir,configName))
  const file=safe(dir,manifestName)
  const raw=read(file)
  if (local.tag!==meta.id || local.version!==meta.version ||
      (meta.exe && (String(local.name).replace(/\.exe$/i,'')+'.exe').toLowerCase()!==meta.exe.toLowerCase()) ||
      (meta.args && JSON.stringify(local.params||[])!==JSON.stringify(meta.args)) ||
      raw.name!==meta.id || raw.version!==meta.version || raw.basis!==meta.basis ||
      core.computeManifestHash(predownload.validateManifest({source:'/',file:raw.files}).file)!==meta.manifestHash)
    throw Error('manifest')
  const digest=require('crypto').createHash('sha256').update(fs.readFileSync(file)).digest('hex')
  if (meta.manifestDigest && meta.manifestDigest!==digest) throw Error('manifest')
  return digest
}

function finishCommit(stage, expectedId = null) {
  const receipt=safe(stage,'committed.json')
  if (!exists(receipt)) return
  const record=read(receipt)
  const changes=extractChanges(record, expectedId)
  if (record.manifestDigest) validatePublished(path.dirname(stage),record)
  if (!changes) throw Error('path')
  // Validate the entire receipt and every path before deleting the first backup.
  for (const change of changes) {
    const file=safe(path.dirname(stage),change.name)
    const backup=safe(stage,'old/'+change.name)
    if (exists(safe(stage,'new/'+change.name)) && !change.remove) throw Error('path')
    if (change.newTree) checkTree(file,change.newTree)
    else if (change.remove ? exists(file) : !fs.statSync(file,{throwIfNoEntry:false})?.isFile()) throw Error('path')
    if (exists(backup)) {
      if (change.hadOriginal===false) throw Error('path')
      if (!change.oldTree && (!fs.statSync(backup).isFile() ||
          change.backupToken && core.fileToken(backup,true)!==change.backupToken)) throw Error('occupied')
    }
  }
  const dirs=new Set()
  for (const change of changes) {
    const backup=safe(stage,'old/'+change.name)
    if (exists(backup)) {
      if (change.oldTree) checkTree(backup,change.oldTree,true)
      else {
        if (change.backupToken && core.fileToken(backup,true)!==change.backupToken) throw Error('occupied')
        fs.unlinkSync(backup)
      }
    }
    for (const file of [backup,safe(stage,'new/'+change.name)]) {
      for (let dir=path.dirname(file);dir!==stage;dir=path.dirname(dir)) dirs.add(dir)
    }
  }
  for (const dir of [...dirs].sort((a,b)=>b.length-a.length)) {
    if (exists(dir) && !fs.readdirSync(dir).length) fs.rmdirSync(dir)
  }
  fs.unlinkSync(receipt)
}

function commit(root,stage,changes,meta,expected,unchanged) {
  const check=file=>{
    if (expected.has(file) && core.fileToken(file)!==expected.get(file)) throw Error('occupied')
  }
  const checkAll=()=>{ for (const file of expected.keys()) check(file) }
  unchanged()
  checkAll()
  const journal=safe(stage,'journal.json')
  const trackedChanges=groupTransitions(root,stage,changes).map(change=>{
    const file=safe(root,change.name)
    if (exists(safe(stage,'old/'+change.name)) || (exists(file) && !change.oldTree && !fs.statSync(file).isFile())) throw Error('path')
    if (change.remove && !exists(file)) throw Error('path')
    if (!change.remove && !change.newTree && !fs.statSync(safe(stage,'new/'+change.name),{throwIfNoEntry:false})?.isFile()) throw Error('path')
    return Object.assign({},change,{hadOriginal:exists(file),backupToken:core.fileToken(file,true)})
  })
  const record={schema:1,...meta,changes:trackedChanges}
  if (!extractChanges(record,meta.id)) throw Error('path')
  write(journal,record)
  try {
    unchanged()
    checkAll()
    for (const change of trackedChanges) {
      const file=safe(root,change.name)
      check(file)
      if (exists(file)) {
        if (change.oldTree) checkTree(file,change.oldTree)
        else if (!fs.statSync(file).isFile()) throw Error('path')
        const backup=safe(stage,'old/'+change.name)
        move(file,backup)
        if (core.fileToken(backup,true)!==change.backupToken) throw Error('occupied')
      }
      if (!change.remove) {
        const incoming=safe(stage,'new/'+change.name)
        check(incoming)
        if (exists(file)) throw Error('occupied')
        if (change.newTree) checkTree(incoming,change.newTree)
        move(incoming,file)
        if (change.newTree) checkTree(file,change.newTree)
        expected.delete(incoming)
      }
      for (const child of change.newTree || change.oldTree || []) {
        const name=change.name+'/'+child.name
        expected.delete(safe(stage,'new/'+name))
        expected.delete(safe(root,name))
      }
      expected.set(file,core.fileToken(file))
    }
    checkAll()
    for (const c of trackedChanges) if (c.newTree) checkTree(safe(root,c.name),c.newTree)
    validatePublished(root,meta)
    fs.renameSync(journal,safe(stage,'committed.json'))
  } catch (error) {
    rollback(root,stage,meta && meta.id ? meta.id : null)
    throw error
  }
  // Keep committed.json as the fallback if the durable receipt cannot be published.
  try {
    write(safe(stage,'last-receipt.json'),{...meta,state:'done'})
    finishCommit(stage,meta.id)
  } catch (_) {}
}

function validateRelease(game,job,local) {
  const exe=String(game.game_start_exe_name).replace(/\.exe$/i,'')+'.exe'
  if (!predownload.validFormal(game) || typeof game.game_latest_file_path!=='string' || !game.game_latest_file_path.trim() ||
      (local && (!predownload.validVersion(local.version) || predownload.versionCompare(game.game_latest_version,local.version)<0)) ||
      exe.toLowerCase()!==job.exe.toLowerCase() || JSON.stringify(game.game_start_params||[])!==JSON.stringify(job.args))
    throw Object.assign(Error('version'),{fatalLocal:true})
  return exe
}

// Only individually owned, complete files may leave the cache. The source is
// always derived from metadata, never from an absolute path supplied by a log.
function ownedSource(root,id,dir,name,owners) {
  const metaFile=predownload.ensureSafePath(root,path.join(path.dirname(dir),'meta.json'))
  const stat=fs.statSync(metaFile,{throwIfNoEntry:false})
  if (!stat?.isFile()) return null
  const stamp=[stat.ino,stat.ctimeMs,stat.size].join(':')
  const cached=owners.get(dir)
  const meta=cached?.stamp===stamp ? cached.meta : read(metaFile), key=name.toLowerCase()
  owners.set(dir,{stamp,meta})
  if (meta.id!==id || !meta.manifestHash || !predownload.validVersion(meta.version) ||
      !meta.basis || predownload.getCacheDirectory(root,meta)!==dir ||
      (meta.trustedPartials?.[key]!==meta.manifestHash && meta.cleanupOnly?.[key]!==meta.manifestHash)) return null
  return meta
}

// Disarm the old path before either cleanup implementation can see a
// replacement file. Group writes by cache, including interrupted moves.
function retireMovedPaths(root,id,files) {
  const groups=new Map()
  for (const f of files) {
    const dir=predownload.getCacheDirectory(root,f)
    if (!groups.has(dir)) groups.set(dir,[])
    groups.get(dir).push(f)
  }
  for (const [dir,items] of groups) {
    const metaFile=predownload.ensureSafePath(root,path.join(dir,'..','meta.json'))
    if (!exists(metaFile)) continue
    const meta=read(metaFile)
    if (meta.id!==id || meta.version!==items[0].version || meta.basis!==items[0].basis) continue
    for (const f of items) {
      for (const map of [meta.trustedPartials,meta.cleanupOnly])
        if (map) for (const key of [f.name,f.name.toLowerCase()]) delete map[key]
    }
    write(metaFile,meta)
  }
}

function quarantineImport(stage,file,intent) {
  const stat=fs.lstatSync(file,{bigint:true})
  if (!stat.isFile() || stat.nlink!==1n || String(stat.ino)!==intent.ino ||
      String(stat.dev)!==intent.dev) throw Error('cache_conflict')
  const dir=fs.mkdtempSync(path.join(stage,'preserved-'))
  move(file,path.join(dir,relative(intent.name)))
}

function sameRoot(root,recorded) {
  if (typeof recorded!=='string' || !path.isAbsolute(recorded) || path.relative(root,recorded)!=='') return false
  if (root===recorded) return true
  const a=fs.lstatSync(root,{bigint:true}), b=fs.lstatSync(recorded,{bigint:true,throwIfNoEntry:false})
  return a.isDirectory() && b?.isDirectory() && a.ino!==0n && a.dev===b.dev && a.ino===b.ino
}

// Reuse verification only inside this attempt. The final manifest pass always reads the bytes.
function stamp(stat) {
  return [stat.dev,stat.ino,stat.size,stat.mtimeNs,stat.ctimeNs].join(':')
}

async function restoreImports(root,stage,job,api,committed,restored) {
  const log=safe(stage,'imports.json')
  if (!exists(log)) return
  const data=read(log)
  if (data.schema!==1 || data.id!==job.id || !sameRoot(root,data.root) || !data.runId ||
      !Array.isArray(data.files) || !data.version || !data.basis || !data.manifestHash) throw Error('path')
  if (committed && committed.id===data.id && committed.runId===data.runId &&
      committed.version===data.version && committed.manifestHash===data.manifestHash) {
    fs.unlinkSync(log)
    return
  }
  const owners=new Map(), displaced=[]
  for (const file of data.files) {
    const name=relative(file.name)
    const dest=safe(stage,'new/'+name)
    const stat=fs.lstatSync(dest,{bigint:true,throwIfNoEntry:false})
    // An unexecuted intent or a copy fallback must not relocate an unrelated file.
    if (!stat || String(stat.ino)!==file.ino || String(stat.dev)!==file.dev) continue
    const dir=predownload.getCacheDirectory(root,file)
    const src=predownload.ensureSafePath(root,path.join(dir,name+'.tmp'))
    if (!stat.isFile() || stat.nlink!==1n) throw Error('cache_conflict')
    const owned=ownedSource(root,job.id,dir,name,owners)
    if (owned && exists(src)) displaced.push(file)
    if (Number(stat.size)!==file.size || String(await api.hash(dest))!==file.hash) {
      quarantineImport(stage,dest,file)
      continue
    }
    predownload.ensureSafePath(root,src)
    // If the source marker disappeared, keep the verified staged copy.
    // Only a fresh formal manifest may authorize installing it.
    if (!owned) continue
    if (exists(src)) {
      // Another updater may have restored a cache. Leave both copies untouched.
      if (!fs.lstatSync(src).isFile()) throw Error('cache_conflict')
      continue
    }
    move(dest,src)
    const after=fs.lstatSync(src,{bigint:true})
    if (after.dev===stat.dev && after.ino===stat.ino && after.size===stat.size && after.mtimeNs===stat.mtimeNs)
      restored.set(src,{stamp:stamp(after),hash:file.hash})
  }
  retireMovedPaths(root,job.id,displaced)
  fs.unlinkSync(log)
}

// Offline, idempotent post-commit maintenance. The desktop holds the directory
// lease and verifies the installed configuration and manifest before invoking it.
function finishInstalled(job) {
  const root=path.resolve(job.folder), stage=path.join(root,stageName)
  predownload.ensureSafePath(root,stage)
  const marker=name=>safe(stage,name+'.json')
  const local=read(safe(root,configName))
  if (!job.commitRun || !job.id || local.tag!==job.id || local.version!==job.version ||
      exists(marker('journal')) || !exists(safe(root,manifestName))) throw Error('path')
  const committed=exists(marker('committed'))
  const rec=read(marker(committed?'committed':'last-receipt'))
  if (rec.id!==job.id || rec.runId!==job.commitRun || rec.version!==job.version ||
      !rec.basis || !rec.manifestHash || (!committed && rec.state!=='done')) throw Error('path')
  validatePublished(root,rec)
  for (const kind of ['owner','idle']) {
    if (exists(marker(kind)) && read(marker(kind))!==job.id) throw Error('path')
  }
  for (const kind of ['imports','pending-cleanup']) {
    if (!exists(marker(kind))) continue
    const m=read(marker(kind))
    if (m.id!==job.id || m.version!==job.version || m.runId!==rec.runId ||
        (kind==='imports' && (m.basis!==rec.basis || m.manifestHash!==rec.manifestHash ||
          !sameRoot(root,m.root)))) throw Error('path')
  }
  if (committed) {
    if (!extractChanges(rec,job.id)) throw Error('path')
    // Publish a fallback before finishCommit can remove the commit record.
    const {changes,...proof}=rec
    write(marker('last-receipt'),{...proof,state:'done'})
    finishCommit(stage,job.id)
  }
  if (exists(marker('owner'))) {
    if (exists(marker('idle'))) throw Error('path')
    move(marker('owner'),marker('idle'))
  }
  for (const kind of ['imports','pending-cleanup','last-receipt'])
    if (exists(marker(kind))) fs.unlinkSync(marker(kind))
  return local.version
}

async function install(job,api,report,signal,session) {
  const root=path.resolve(job.folder)
  const stage=path.join(root,stageName)
  mkdir(root)
  if (fs.lstatSync(root).isSymbolicLink()) throw Error('path')
  const config=safe(root,configName)
  if (!job.id || (exists(config) && read(config)?.tag!==job.id)) throw Error('path')
  const existing=exists(stage), restored=new Map()
  const owner=safe(stage,'owner.json'), idle=safe(stage,'idle.json'), pendingCleanup=safe(stage,'pending-cleanup.json'), lastReceipt=safe(stage,'last-receipt.json')
  const imports=safe(stage,'imports.json'),receipt=safe(stage,'committed.json')
  if (existing) {
    if (fs.lstatSync(stage).isSymbolicLink() || !sameRoot(fs.realpathSync(root),path.dirname(fs.realpathSync(stage)))) throw Error('path')
    // Read-only corruption check: never mutate backups or state if committed.json and journal.json coexist.
    if (exists(safe(stage,'committed.json')) && exists(safe(stage,'journal.json'))) throw Error('path')
    // Validate ownership before restoring markers or touching any previous transaction.
    if ((exists(owner) && read(owner)!==job.id) || (exists(idle) && read(idle)!==job.id)) throw Error('path')
    for (const file of [pendingCleanup,lastReceipt]) {
      if (exists(file) && read(file)?.id!==job.id) throw Error('path')
    }
    if (!exists(owner) && !exists(idle) && !exists(pendingCleanup) && !exists(lastReceipt)) throw Error('path')
    const committed=exists(receipt)?read(receipt):exists(lastReceipt)?read(lastReceipt):null
    finishCommit(stage,job.id)
    rollback(root,stage,job.id)
    await restoreImports(root,stage,job,api,committed,restored)
    if (exists(pendingCleanup)) {
      if (!exists(owner) && !exists(idle)) write(idle,job.id)
      fs.unlinkSync(pendingCleanup)
    }
  }
  const unchanged=core.installGuard(root), expected=new Map()
  const remember=file=>expected.set(file,core.fileToken(file))
  remember(config)
  remember(safe(root,manifestName))
  const oldConfig=exists(safe(root,configName)) ? read(safe(root,configName)) : null
  if (oldConfig && oldConfig.tag!==job.id) throw Error('path')
  report('checking',0)
  const game=await core.retryMetadata(sig=>api.game(sig),signal)
  const version=game.game_latest_version
  const basis=game.game_latest_file_path
  if ((job.expectedVersion && job.expectedVersion!==version) ||
      (job.expectedBasis && job.expectedBasis!==basis)) throw Error('version')
  const exe=validateRelease(game,job,oldConfig)
  // A retry may resolve to a different release. Never reuse the previous manifest in that case.
  if (session.version!==version || session.basis!==basis) session.nextManifest=null
  Object.assign(session,{version,basis})
  const fetchManifest=async sig=>{
    const url=await core.retryMetadata(()=>api.manifestUrl({version,path:basis}),sig)
    const manifestUrl=typeof api.requestFn==='function' ? url : secure(url).href
    return core.retryMetadata(()=>api.manifest(manifestUrl),sig)
  }
  const rawManifest=(session.nextManifest!==true && session.nextManifest) || await fetchManifest(signal)
  const manifest=predownload.validateManifest(rawManifest)
  const names=new Set([configName,manifestName,...manifest.file.map(item=>item.path.toLowerCase())])
  if (!names.has(exe.toLowerCase()) || (job.process && !names.has(job.process.toLowerCase()))) throw Error('manifest')
  const manifestHash=core.computeManifestHash(manifest.file)
  // Recover existing work first, but do not mark an idle game pending on a failed preflight.
  if (signal.aborted) throw Error('paused')
  unchanged()
  const targetFile=safe(stage,'target.json')
  const savedTarget=exists(targetFile) ? read(targetFile) : null
  if (savedTarget && savedTarget.id!==job.id) throw Error('path')
  const targetMatches=!!(savedTarget &&
    savedTarget.id===job.id &&
    savedTarget.version===version &&
    savedTarget.basis===basis &&
    savedTarget.manifestHash===manifestHash)
  // A previous identity cannot authorize a prefix after an interrupted replan.
  if (!targetMatches && exists(targetFile)) fs.unlinkSync(targetFile)
  const inventory=safe(stage,'staged.json')
  const tracked=exists(inventory)?read(inventory):null
  if (tracked && tracked.id!==job.id) throw Error('path')
  const prior=new Map((tracked?.owned||[]).map(e=>[relative(e.name).toLowerCase(),e]))
  const surplus=new Map(prior)
  let preserved
  const preserveStale=file=>{
    if (!fs.lstatSync(file).isFile()) throw Error('path')
    if (!preserved) preserved=fs.mkdtempSync(path.join(stage,'preserved-'))
    move(file,path.join(preserved,path.relative(path.join(stage,'new'),file)))
  }
  const valid=async (file,item)=>{
    const info=fs.statSync(file,{throwIfNoEntry:false})
    if (!info?.isFile() || info.size!==Number(item.size)) return false
    const hash=await api.hash(file)
    if (signal.aborted) throw Error('paused')
    return String(hash)===String(item.hash)
  }
  const changes=[]
  const queue=[]
  const pendingCopies=[]
  const pendingCompleteCopies=[]
  let total=0, verifiedBytes=0, partialBytes=0, checked=0, required=0
  const cacheDir=predownload.getCacheDirectory(root,{version,basis})
  const hasCacheDir=exists(predownload.ensureSafePath(root,cacheDir))
  let cacheMeta=null
  let cacheMetaMatches=false
  if (hasCacheDir) {
    const cacheMetaFile=predownload.ensureSafePath(root,path.join(path.dirname(cacheDir),'meta.json'))
    if (exists(cacheMetaFile)) {
      const cm=read(cacheMetaFile)
      if (!cm || cm.id!==job.id || cm.version!==version || cm.basis!==basis) throw Error('cache_conflict')
      cacheMeta=cm
      cacheMetaMatches=cm.manifestHash===manifestHash
    }
  }
  const intents=[],owners=new Map()
  // Keep the copy path available on filesystems without stable file identifiers.
  const stageDevice=fs.statSync(existing?stage:root,{bigint:true}).dev
  const sources=predownload.releaseCaches(root,job.id,version,cacheDir)
  if (hasCacheDir) sources.unshift(cacheDir)
  const isCachePartialTrusted=relName=>{
    if (!cacheMetaMatches || !cacheMeta) return false
    if (cacheMeta.trustedPartials && typeof cacheMeta.trustedPartials==='object') {
      return cacheMeta.trustedPartials[relName.toLowerCase()]===manifestHash
    }
    return false
  }
  for (const item of manifest.file) {
    if (signal.aborted) throw Error('paused')
    const name=relative(item.path)
    const local=safe(root,name)
    remember(local)
    const target=safe(stage,'new/'+name)
    report('checking',Math.floor(100*checked++/manifest.file.length))
    if (await valid(local,item)) {
      if (!targetMatches && exists(target) && !prior.has(name.toLowerCase())) preserveStale(target)
      continue
    }
    if (!oldConfig && exists(local)) throw Error('occupied')
    const size=Number(item.size)
    surplus.delete(name.toLowerCase())
    changes.push({name})
    total+=size
    if (await valid(target,item)) {
      verifiedBytes+=size
      continue
    }
    let curSavedRaw=fs.statSync(target,{throwIfNoEntry:false})?.size||0
    if (!targetMatches && curSavedRaw>0 && exists(target)) {
      // Never trust partial prefixes from an unknown/mismatched target identity.
      preserveStale(target)
      curSavedRaw=0
    }
    const curSaved=curSavedRaw<size?curSavedRaw:0
    let sourceIndex=0, verifiedStat
    let copyPartialFrom=null
    let copyPartialSize=0, partialStat
    for (;sourceIndex<sources.length;sourceIndex++) {
      if (signal.aborted) throw Error('paused')
      const cached=path.join(sources[sourceIndex],name+'.tmp')
      try {
        predownload.ensureSafePath(root,cached)
        const cstat=fs.lstatSync(cached,{throwIfNoEntry:false})
        if (!cstat?.isFile()) continue
        if (cstat.size===size) {
          const stat=fs.lstatSync(cached,{bigint:true})
          const prior=restored.get(cached)
          if ((prior?.hash===item.hash && prior.stamp===stamp(stat)) || await valid(cached,item)) {
            verifiedStat=stat
            break
          }
        }
        if (sources[sourceIndex]===cacheDir && isCachePartialTrusted(name) &&
            cstat.size>curSaved && cstat.size<size) {
          copyPartialFrom=cached
          copyPartialSize=cstat.size
          partialStat=cstat
        }
      } catch (error) {
        if (signal.aborted || (error.message==='path' && sources[sourceIndex]===cacheDir)) throw error
      }
    }
    if (sourceIndex<sources.length) {
      const copy={name,item,sourceIndex,to:target,size}
      if (job.moveCache && job.runId && !exists(target)) {
        try {
          const dir=sources[sourceIndex]
          const source=predownload.ensureSafePath(root,path.join(dir,name+'.tmp'))
          const stat=fs.lstatSync(source,{bigint:true})
          const meta=ownedSource(root,job.id,dir,name,owners)
          if (meta && stat.isFile() && stat.nlink===1n && stat.dev===stageDevice && stat.ino!==0n &&
              stamp(stat)===stamp(verifiedStat)) {
            copy.verifiedStat=verifiedStat
            copy.intent={name,size,hash:String(item.hash),version:meta.version,basis:meta.basis,
              dev:String(stat.dev),ino:String(stat.ino)}
            intents.push(copy.intent)
          }
        } catch (_) { /* A read-only copy needs no deletion authority. */ }
      }
      if (!copy.intent) required+=size
      pendingCompleteCopies.push(copy)
      verifiedBytes+=size
      continue
    }
    if (copyPartialFrom) {
      // Account for the full copy delta BEFORE copying so disk check stays accurate.
      required+=copyPartialSize+(size-copyPartialSize)
      const task={name,item,target,size,received:curSaved}
      pendingCopies.push({from:copyPartialFrom,task,partialStat})
      partialBytes+=curSaved
      queue.push(task)
    } else {
      if (exists(target) && curSavedRaw>=size) fs.unlinkSync(target)
      required+=size-curSaved
      partialBytes+=curSaved
      queue.push({name,item,target,size,received:curSaved})
    }
  }
  if (job.protocol===1) required+=core.spaceMargin(changes.length)
  const budget=session.budget={requiredSpace:required,reuseBytes:verifiedBytes+partialBytes+
    pendingCopies.reduce((n,c)=>n+c.partialStat.size-c.task.received,0),movedBytes:0}
  budget.downloadSize=total-budget.reuseBytes
  unchanged()
  const space=await core.reserveSpace(session,root,required,signal)
  if (signal.aborted) throw Error('paused')
  unchanged()
  if (!existing) {
    const init=fs.mkdtempSync(stage+'.init-')
    const marker=path.join(init,'owner.json')
    try {
      write(marker,job.id)
      if (exists(stage)) throw Error('path')
      fs.renameSync(init,stage)
    } catch (error) {
      try { fs.unlinkSync(marker) } catch (_) {}
      try { fs.rmdirSync(init) } catch (_) {}
      throw error
    }
  } else {
    predownload.ensureSafePath(root,stage)
    if (!exists(owner) && !exists(idle) && !exists(lastReceipt)) throw Error('path')
    for (const f of [owner,idle]) if (exists(f) && read(f)!==job.id) throw Error('path')
  }
  // A previous successful receipt must never authorize a new pending run.
  if (exists(lastReceipt)) fs.unlinkSync(lastReceipt)
  if (!exists(owner)) {
    if (exists(idle)) fs.renameSync(idle,owner)
    else write(owner,job.id)
  }
  mkdir(safe(stage,'new'))
  const record={schema:1,id:job.id,root,runId:job.runId,version,basis,manifestHash,files:intents}
  if (intents.length) core.writeCriticalJson(imports,record,5,true)
  if (pendingCompleteCopies.length || pendingCopies.length) report('importing',0,0,total,true,session.networkBytes,0,budget)
  for (const copy of pendingCompleteCopies) {
    if (signal.aborted) throw Error('paused')
    if (copy.intent) {
      const dir=sources[copy.sourceIndex]
      const from=predownload.ensureSafePath(root,path.join(dir,copy.name+'.tmp'))
      let moved=false
      try {
        const stat=fs.lstatSync(from,{bigint:true})
        if (stat.isFile() && stat.nlink===1n && String(stat.ino)===copy.intent.ino &&
            String(stat.dev)===copy.intent.dev && !exists(copy.to) && ownedSource(root,job.id,dir,copy.name,owners)) {
          move(from,copy.to)
          moved=true
        }
      } catch (error) {
        if (['EINVAL','ENOSYS','EOPNOTSUPP'].includes(error.code)) {
          const current=fs.lstatSync(predownload.ensureSafePath(root,from),{bigint:true})
          if (exists(safe(stage,'new/'+copy.name)) || !current.isFile() ||
              stamp(current)!==stamp(copy.verifiedStat)) throw Error('cache_conflict')
        } else if (!['ENOENT','EBUSY','EPERM','EACCES','EXDEV','ENOTSUP'].includes(error.code)) throw error
      }
      if (moved) {
        const after=fs.lstatSync(copy.to,{bigint:true})
        const before=copy.verifiedStat
        if (after.isFile() && after.dev===before.dev && after.ino===before.ino &&
            after.size===before.size && after.mtimeNs===before.mtimeNs) {
          copy.intent.imported=true
          budget.movedBytes+=copy.size
          continue
        }
        quarantineImport(stage,copy.to,copy.intent)
        copy.sourceIndex++
      }
      // A failed rename cannot consume space that another game reserved.
      budget.requiredSpace+=copy.size
      await space.check(signal,copy.size)
    }
    let ok=false
    for (const dir of sources.slice(copy.sourceIndex)) {
      if (signal.aborted) throw Error('paused')
      try {
        const from=predownload.ensureSafePath(root,path.join(dir,copy.name+'.tmp'))
        if (!fs.lstatSync(from,{throwIfNoEntry:false})?.isFile()) continue
        if (dir!==sources[copy.sourceIndex] && !await valid(from,copy.item)) continue
        ok=await copyVerifiedCandidate(from,copy.to,file=>valid(file,copy.item),signal)
        if (ok) break
      } catch (error) {
        if (signal.aborted || !['ENOENT','EBUSY','EPERM','EACCES'].includes(error.code)) throw error
      }
    }
    if (ok) { space.written(copy.size); copy.writtenToken=core.fileToken(copy.to) }
    if (!ok) {
      // Source changed mid-copy: candidate temp was discarded without overwriting any valid partial prefix.
      verifiedBytes=Math.max(0,verifiedBytes-copy.size)
      const keepCur=fs.statSync(copy.to,{throwIfNoEntry:false})?.size||0
      const safeCur=keepCur>0 && keepCur<copy.size?keepCur:0
      space.written(safeCur)
      partialBytes+=safeCur
      queue.push({name:copy.name,item:copy.item,target:copy.to,size:copy.size,received:safeCur})
    }
  }
  for (const copy of pendingCopies) {
    if (signal.aborted) throw Error('paused')
    const {from,task,partialStat}=copy
    let ok=false
    try {
      predownload.ensureSafePath(root,from)
      ok=await copyVerifiedCandidate(from,task.target,tmp=>{
        const now=fs.lstatSync(from,{throwIfNoEntry:false})
        return now?.isFile() && now.ino===partialStat.ino && now.ctimeMs===partialStat.ctimeMs &&
          now.size===partialStat.size && fs.statSync(tmp).size===now.size
      },signal)
    } catch (error) {
      if (signal.aborted || !['ENOENT','EBUSY','EPERM','EACCES'].includes(error.code)) throw error
    }
    if (ok) {
      partialBytes+=partialStat.size-task.received
      task.received=partialStat.size
    }
    space.written(task.received)
  }
  if (intents.length) core.writeCriticalJson(imports,record,5,true)
  budget.reuseBytes=verifiedBytes+partialBytes
  budget.downloadSize=total-budget.reuseBytes
  // Write target identity only after stale partials are removed, disk check passed, and cache imports finished.
  write(targetFile,{id:job.id,version,basis,manifestHash,runId:job.runId||''})
  // Keep deletion evidence independent of resumable download identity.
  session.saveStaged=()=>{
    for (const task of [...queue,...pendingCompleteCopies]) {
      if (task.writtenToken && task.writtenToken===core.fileToken(task.target||task.to))
        prior.set(task.name.toLowerCase(),{name:task.name,token:task.writtenToken})
    }
    if (prior.size) write(inventory,{id:job.id,owned:[...prior.values()]})
  }
  let received=verifiedBytes+partialBytes
  const buildUrl=(host,name)=>{
    const base=typeof api.requestFn==='function' ? new URL(host) : secure(host)
    base.pathname=(manifest.source+'/'+name).split('/').filter(Boolean).map(encodeURIComponent).join('/')
    return base.href
  }
  const emitProgress=(state='downloading',force=false,retryAt=0)=>{
    const pct=total>0?Math.min(queue.length?99:100,Math.floor(received*100/total)):100
    report(state,pct,Math.min(received,total),total,force,session.networkBytes,retryAt,budget)
  }
  const resetTask=task=>{
    received=Math.max(0,received-task.received)
    task.received=0
  }
  await core.prepareLocalFiles(queue,task=>valid(task.target,task.item),signal)
  if (queue.length>0) {
    const domains=await core.retryMetadata(()=>api.domains(),signal)
    let hosts=[...new Set([domains?.primary_cdn,domains?.back_up_cdn].filter(Boolean))]
    if (!hosts.length) throw Error('manifest')
    emitProgress('downloading',true)
    const requestFn=api.requestFn || core.defaultRequest
    const allowInsecure=typeof api.requestFn==='function'
    await core.runDownloadQueue({
      tasks:queue,
      manifestHash,
      session,
      requestFn,
      hosts,
      signal,
      allowInsecure,
      probeHost:api.probeHost || null,
      probeUrlBuilder:(host,i)=>buildUrl(host,queue[i%queue.length].name),
      onAuthOrMissingRefresh:async (_err, refreshSignal)=>{
        const sig=refreshSignal || signal
        const latest=await core.retryMetadata(()=>api.game(sig),sig)
        validateRelease(latest,job,oldConfig)
        unchanged()
        if (latest.game_latest_version!==version || latest.game_latest_file_path!==basis)
          throw Object.assign(Error('manifest'),{nextManifest:true})
        const refreshedDomains=await core.retryMetadata(()=>api.domains(),sig)
        const refreshedHosts=[...new Set([refreshedDomains?.primary_cdn,refreshedDomains?.back_up_cdn].filter(Boolean))]
        const nextManifest=await fetchManifest(sig)
        const refreshedManifest=predownload.validateManifest(nextManifest)
        if (core.computeManifestHash(refreshedManifest.file)!==manifestHash)
          throw Object.assign(Error('manifest'),{nextManifest})
        if (refreshedHosts.length) hosts=refreshedHosts
        manifest.source=refreshedManifest.source
        return {hosts}
      },
      onStateChange:(state,retryAt)=>emitProgress(state,true,retryAt),
      onTaskReset:task=>{space.written(-task.received);resetTask(task)},
      downloadTask:async (task,host,sig,request)=>{
        return await core.downloadFileResilient({
          url:buildUrl(host,task.name),
          target:task.target,
          size:task.size,
          fullOnly:task.fullOnly,
          space,
          signal:sig,
          requestFn:request,
          idleTimeoutMs:api.idleTimeoutMs || 30000,
          verifyFile:file=>valid(file,task.item),
          onReset:()=>resetTask(task),
          onNetwork:n=>{session.networkBytes+=n},
          onProgress:count=>{
            const delta=count-task.received
            if (delta>0) task.wrote=true
            space.written(delta)
            session.recovery?.progress(delta,task,count)
            received=Math.max(0,Math.min(total,received+delta))
            task.received=count
            emitProgress('downloading',false)
          }
        })
      },
      verifyTask:async task=>{
        const token=core.fileToken(task.target)
        const ok=await valid(task.target,task.item)
        if (ok && task.wrote) task.writtenToken=token
        return ok
      },
      retryBackoffMs:api.retryBackoffMs,
      hostCooldownMs:api.hostCooldownMs,
      offlineProbeDelaysMs:api.offlineProbeDelaysMs,
      offlineBudgetMs:api.offlineBudgetMs
    })
  }
  emitProgress('checking',true)
  const changesSet=new Set(changes.filter(c=>!c.remove).map(c=>c.name.toLowerCase()))
  for (const item of manifest.file) {
    if (signal.aborted) throw Error('paused')
    const name=relative(item.path)
    const targetToVerify=changesSet.has(name.toLowerCase())
      ? safe(stage,'new/'+name)
      : safe(root,name)
    if (!expected.has(targetToVerify)) remember(targetToVerify)
    if (!(await valid(targetToVerify,item))) {
      const moved=intents.find(file=>file.imported && file.name===name)
      if (!moved) throw Error('checksum')
      quarantineImport(stage,targetToVerify,moved)
      throw Object.assign(Error('checksum'),{nextManifest:rawManifest})
    }
  }
  const previous=safe(root,manifestName)
  if (oldConfig && exists(previous)) {
    const old=read(previous)
    if (old.name===job.id && predownload.validVersion(old.version) &&
        !predownload.versionCompare(old.version,oldConfig.version) && Array.isArray(old.files)) for (const item of old.files) {
      const name=predownload.normalizeManifestPath(item.path)
      if (names.has(name.toLowerCase())) continue
      const file=safe(root,name)
      remember(file)
      if (await valid(file,item)) changes.push({name,remove:true})
    }
  }
  if (signal.aborted) throw Error('paused')
  report('installing',0,total,total,true)
  api.writeManifest(safe(stage,'new/'+manifestName),version,basis,job.id,rawManifest.file)
  api.writeConfig(safe(stage,'new/'+configName),{
    tag:job.id,name:game.game_start_exe_name,params:game.game_start_params||[],version,
    gameUninstallScript:game.game_uninstall_script||''
  })
  changes.push({name:manifestName},{name:configName})
  const proof={id:job.id,version,basis,manifestHash,runId:job.runId||'',exe:job.exe,args:job.args}
  const incoming=safe(stage,'new')
  proof.manifestDigest=validatePublished(incoming,proof)
  remember(safe(incoming,configName))
  remember(safe(incoming,manifestName))
  unchanged()
  retireMovedPaths(root,job.id,intents.filter(f=>f.imported))
  commit(root,stage,changes,proof,expected,unchanged)
  session.saveStaged=null
  try {
    for (const entry of surplus.values()) {
      const file=safe(stage,'new/'+entry.name)
      if (entry.token && core.fileToken(file)===entry.token) fs.unlinkSync(file)
    }
    if (exists(inventory)) fs.unlinkSync(inventory)
  } catch (_) { /* Keep the inventory for another attempt. */ }
  if (intents.length) try { fs.unlinkSync(imports) } catch (_) {}
  // Post-commit cleanup is best-effort; never turn a committed install into a failure.
  try {
    if (exists(targetFile)) fs.unlinkSync(targetFile)
  } catch (_) {}
  try {
    if (fs.readdirSync(stage).length===1) {
      fs.unlinkSync(owner)
      fs.rmdirSync(stage)
    } else fs.renameSync(owner,idle)
  } catch (_) {
    try { write(pendingCleanup,{id:job.id,version,runId:job.runId||''}) } catch (_) {}
  }
  // If transaction recovery is still pending the desktop will revisit these caches later.
  const stats={bytes:0,deferred:0}
  try {
    if (!exists(imports) && !exists(safe(stage,'committed.json')) && !exists(pendingCleanup))
      predownload.clearObsoletePredownloadCaches(root,version,job.id,stats)
  } catch (_) { stats.deferred++ }
  budget.cleanedBytes=stats.bytes
  budget.cleanupDeferred=stats.deferred
  return version
}

module.exports = async function run(file,output,api) {
  const job=read(file)
  const runId=job.runId || ''
  const controller=new AbortController()
  const timer=setInterval(()=>{
    core.checkPause(file+'.pause',job,controller)
    try {process.kill(job.parent,0)} catch (e) {if(e.code==='ESRCH') controller.abort()}
  },250)
  const reporter=core.createProgressReporter(output,250,{runId,protocol:job.protocol})
  let lastSnapshot={state:'checking',percent:0,received:0,total:0}
  function report(state,percent,received,total,force=false,networkBytes=0,retryAt=0,budget=null) {
    lastSnapshot={
      ...budget,networkBytes,retryAt,
      state,
      percent:percent!=null?percent:lastSnapshot.percent,
      received:received!=null?received:lastSnapshot.received,
      total:total!=null?total:lastSnapshot.total
    }
    reporter.report(lastSnapshot,force)
  }
  let finalPayload=null
  try {
    const version=job.mode==='finish' ? finishInstalled(job) : await core.withManifestReplan(async session=>{
      try { return await install(job,api,report,controller.signal,session) }
      finally {
        try { session.saveStaged?.() } catch (_) {}
        session.saveStaged=null
        Object.assign(lastSnapshot,session.budget,{networkBytes:session.networkBytes})
      }
    },controller,job,file)
    finalPayload={state:'done',version,runId,seq:reporter.getSeq()+1}
  } catch (error) {
    const {reason,detail,shortfall}=core.failureDetails(error,lastSnapshot.state)
    finalPayload=reason==='paused' || error.name==='AbortError'
      ? {state:'paused',percent:lastSnapshot.percent,received:lastSnapshot.received,total:lastSnapshot.total,runId,seq:reporter.getSeq()+1}
      : {state:'error',reason,detail,shortfall,exhausted:!!error.exhausted,percent:lastSnapshot.percent,received:lastSnapshot.received,total:lastSnapshot.total,runId,seq:reporter.getSeq()+1}
  } finally {
    clearInterval(timer)
    reporter.stop()
  }
  for (const key of ['networkBytes','requiredSpace','movedBytes','reuseBytes','downloadSize','cleanedBytes','cleanupDeferred'])
    if (lastSnapshot[key]!=null) finalPayload[key]=lastSnapshot[key]
  finalPayload.protocol=job.protocol
  finalPayload.progressWarning=reporter.diagnostics()
  // Never rewrite a succeeded outcome into an error just because writing the receipt failed.
  try {
    return !!core.writeFinalResult(output,finalPayload)
  } catch (_) {
    return false
  }
}
