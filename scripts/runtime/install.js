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
  core.writeCriticalJson(file, data)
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

function validate(files) {
  if (!Array.isArray(files) || !files.length) throw Error('manifest')
  const names = new Set([configName,manifestName])
  for (const file of files) {
    const key = relative(file.path).toLowerCase()
    if (names.has(key) || !/^\d+$/.test(file.hash) || !/^\d+$/.test(file.size) ||
        !Number.isSafeInteger(Number(file.size))) throw Error('manifest')
    names.add(key)
  }
  return names
}

function secure(value) {
  return core.secureUrl(value)
}

let copySeq = 0

function extractChanges(record, expectedId = null) {
  if (record && !Array.isArray(record) && typeof record === 'object' && expectedId &&
      record.id !== undefined && record.id !== expectedId) {
    return null
  }
  const list = Array.isArray(record)
    ? record
    : (record && typeof record === 'object' && Array.isArray(record.changes) ? record.changes : null)
  if (!list || !list.length) return null
  const seen = new Set()
  const dirs = new Set()
  const files = new Set()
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
      if (files.has(parent)) return null
      dirs.add(parent)
    }
    seen.add(key)
    files.add(key)
  }
  return list
}

function copyAtomic(from, to) {
  mkdir(path.dirname(to))
  const tmp = `${to}.yostar-${process.pid}-${++copySeq}.tmp`
  try {
    if (exists(tmp)) fs.unlinkSync(tmp)
    fs.copyFileSync(from, tmp)
    fs.renameSync(tmp, to)
  } catch (err) {
    try { if (exists(tmp)) fs.unlinkSync(tmp) } catch (_) {}
    throw err
  }
}

async function copyVerifiedCandidate(from, to, verifyFn) {
  mkdir(path.dirname(to))
  const tmp = `${to}.yostar-${process.pid}-${++copySeq}.tmp`
  try {
    if (exists(tmp)) fs.unlinkSync(tmp)
    fs.copyFileSync(from, tmp)
    if (verifyFn && !(await verifyFn(tmp))) {
      try { if (exists(tmp)) fs.unlinkSync(tmp) } catch (_) {}
      return false
    }
    fs.renameSync(tmp, to)
    return true
  } catch (err) {
    try { if (exists(tmp)) fs.unlinkSync(tmp) } catch (_) {}
    throw err
  }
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
      if (st && (st.isSymbolicLink() || !st.isFile())) throw Error('path')
    }
    if (change.hadOriginal === true && !exists(backup) && !exists(file)) throw Error('path')
    if (change.hadOriginal === true && !change.remove && !exists(backup) && exists(file)) {
      // Without a backup we cannot prove whether file is the original or the replacement; preserve现场.
      throw Error('path')
    }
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

function finishCommit(stage, expectedId = null) {
  const receipt=safe(stage,'committed.json')
  if (!exists(receipt)) return
  const changes=extractChanges(read(receipt), expectedId)
  if (!changes) throw Error('path')
  const dirs=new Set()
  for (const change of changes) {
    const backup=safe(stage,'old/'+change.name)
    if (exists(backup)) fs.unlinkSync(backup)
    for (const file of [backup,safe(stage,'new/'+change.name)]) {
      for (let dir=path.dirname(file);dir!==stage;dir=path.dirname(dir)) dirs.add(dir)
    }
  }
  for (const dir of [...dirs].sort((a,b)=>b.length-a.length)) {
    if (exists(dir) && !fs.readdirSync(dir).length) fs.rmdirSync(dir)
  }
  fs.unlinkSync(receipt)
}

function commit(root,stage,changes,meta) {
  const journal=safe(stage,'journal.json')
  const trackedChanges=changes.map(change=>{
    const file=safe(root,change.name)
    return Object.assign({},change,{hadOriginal:exists(file)})
  })
  const record=meta?Object.assign({},meta,{changes:trackedChanges}):trackedChanges
  write(journal,record)
  try {
    for (const change of trackedChanges) {
      const file=safe(root,change.name)
      if (exists(file)) {
        if (!fs.statSync(file).isFile()) throw Error('path')
        move(file,safe(stage,'old/'+change.name))
      }
      if (!change.remove) move(safe(stage,'new/'+change.name),file)
    }
    fs.renameSync(journal,safe(stage,'committed.json'))
  } catch (error) {
    rollback(root,stage,meta && meta.id ? meta.id : null)
    throw error
  }
  // Persist a durable post-commit receipt so lost IPC results can always be verified even after committed.json is cleaned.
  try {
    write(safe(stage,'last-receipt.json'),{
      id:meta && meta.id ? meta.id : '',
      version:meta && meta.version ? meta.version : '',
      basis:meta && meta.basis ? meta.basis : '',
      manifestHash:meta && meta.manifestHash ? meta.manifestHash : '',
      runId:meta && meta.runId ? meta.runId : '',
      state:'done'
    })
  } catch (_) {}
  // Once committed.json is in place, post-commit cleanup must never roll back or fail the install.
  try {
    finishCommit(stage, meta && meta.id ? meta.id : null)
  } catch (_) {}
}

function older(version, installed) {
  const a=version.split('.').map(Number), b=String(installed).split('.').map(Number)
  for (let i=0;i<4;i++) {
    const diff=(a[i]||0)-(b[i]||0)
    if (diff) return diff<0
  }
  return false
}

async function install(job,api,report,signal) {
  const root=path.resolve(job.folder)
  const stage=path.join(root,stageName)
  mkdir(root)
  if (fs.lstatSync(root).isSymbolicLink()) throw Error('path')
  if (!exists(stage)) {
    fs.mkdirSync(stage)
    write(path.join(stage,'owner.json'),job.id)
  }
  if (fs.lstatSync(stage).isSymbolicLink() || path.dirname(fs.realpathSync(stage))!==fs.realpathSync(root)) throw Error('path')
  // Read-only corruption check: never mutate backups or state if committed.json and journal.json coexist.
  if (exists(safe(stage,'committed.json')) && exists(safe(stage,'journal.json'))) throw Error('path')
  const owner=safe(stage,'owner.json'), idle=safe(stage,'idle.json'), pendingCleanup=safe(stage,'pending-cleanup.json'), lastReceipt=safe(stage,'last-receipt.json')
  if (!exists(owner) && exists(idle) && read(idle)===job.id) fs.renameSync(idle,owner)
  if (!exists(owner) && exists(pendingCleanup)) {
    const pc=read(pendingCleanup)
    if (pc && pc.id===job.id) write(owner,job.id)
  }
  if (!exists(owner) && exists(lastReceipt)) {
    const lr=read(lastReceipt)
    if (lr && lr.id===job.id) write(owner,job.id)
  }
  if (!exists(owner) && !fs.readdirSync(stage).length) write(owner,job.id)
  if (!exists(owner) || read(owner)!==job.id) throw Error('path')
  // Never start a new install while a previous committed.json cannot be cleaned up safely.
  finishCommit(stage,job.id)
  try { if (exists(pendingCleanup)) fs.unlinkSync(pendingCleanup) } catch (_) {}
  rollback(root,stage,job.id)
  try {
    if (exists(lastReceipt)) {
      const lr=read(lastReceipt)
      if (lr && lr.runId && lr.runId!==job.runId) fs.unlinkSync(lastReceipt)
    }
  } catch (_) {}
  const oldConfig=exists(safe(root,configName)) ? read(safe(root,configName)) : null
  if (oldConfig && oldConfig.tag!==job.id) throw Error('path')
  report('checking',0)
  const game=await core.retryMetadata(()=>api.game(),signal)
  const version=game.game_latest_version
  const basis=game.game_latest_file_path
  const exe=String(game.game_start_exe_name).replace(/\.exe$/i,'')+'.exe'
  if (!/^\d+(\.\d+){1,3}$/.test(version) || !basis ||
      (oldConfig && older(version,oldConfig.version)) || exe.toLowerCase()!==job.exe.toLowerCase() ||
      JSON.stringify(game.game_start_params||[])!==JSON.stringify(job.args)) throw Error('version')
  const url=await core.retryMetadata(()=>api.manifestUrl({version,path:basis}),signal)
  const manifestUrl=typeof api.requestFn==='function' ? url : secure(url).href
  const manifest=await core.retryMetadata(()=>api.manifest(manifestUrl),signal)
  const names=validate(manifest.file)
  if (!names.has(exe.toLowerCase()) || (job.process && !names.has(job.process.toLowerCase()))) throw Error('manifest')
  if (typeof manifest.source!=='string') throw Error('manifest')
  const manifestHash=core.computeManifestHash(manifest.file)
  const targetFile=safe(stage,'target.json')
  let savedTarget=null
  try {
    if (exists(targetFile)) savedTarget=read(targetFile)
  } catch (_) {}
  const targetMatches=!!(savedTarget &&
    savedTarget.id===job.id &&
    savedTarget.version===version &&
    savedTarget.basis===basis &&
    savedTarget.manifestHash===manifestHash)
  if (!targetMatches && exists(targetFile)) {
    try { fs.unlinkSync(targetFile) } catch (_) {}
  }
  const valid=async (file,item)=>{
    const info=fs.statSync(file,{throwIfNoEntry:false})
    return info?.isFile() && info.size===Number(item.size) && String(await api.hash(file))===String(item.hash)
  }
  const changes=[]
  const queue=[]
  const pendingCopies=[]
  const pendingCompleteCopies=[]
  let total=0, verifiedBytes=0, partialBytes=0, checked=0, required=0
  mkdir(safe(stage,'new'))
  const cacheDir=predownload.getCacheDirectory(root,{version,basis})
  const hasCacheDir=exists(cacheDir)
  let cacheMeta=null
  let cacheMetaMatches=false
  if (hasCacheDir) {
    const cacheMetaFile=path.join(path.dirname(cacheDir),'meta.json')
    if (exists(cacheMetaFile)) {
      try {
        const cm=read(cacheMetaFile)
        if (cm && cm.id===job.id && cm.version===version &&
            cm.basis===basis && cm.manifestHash===manifestHash) {
          cacheMeta=cm
          cacheMetaMatches=true
        }
      } catch (_) {}
    }
  }
  const isCachePartialTrusted=relName=>{
    if (!cacheMetaMatches || !cacheMeta) return false
    if (cacheMeta.trustedPartials && typeof cacheMeta.trustedPartials==='object') {
      return cacheMeta.trustedPartials[relName.toLowerCase()]===manifestHash
    }
    return true
  }
  for (const item of manifest.file) {
    if (signal.aborted) throw Error('paused')
    const name=relative(item.path)
    const local=safe(root,name)
    const target=safe(stage,'new/'+name)
    report('checking',Math.floor(100*checked++/manifest.file.length))
    if (await valid(local,item)) {
      // If target identity changed, remove any stale staged file for this item too.
      if (!targetMatches && exists(target)) {
        try { fs.unlinkSync(target) } catch (err) {
          if (err && ['EACCES','EPERM','EBUSY'].includes(err.code)) throw err
        }
      }
      continue
    }
    if (!oldConfig && exists(local)) throw Error('occupied')
    const size=Number(item.size)
    changes.push({name})
    total+=size
    if (await valid(target,item)) {
      verifiedBytes+=size
      continue
    }
    let curSavedRaw=fs.statSync(target,{throwIfNoEntry:false})?.size||0
    if (!targetMatches && curSavedRaw>0 && exists(target)) {
      // Never trust partial prefixes from an unknown/mismatched target identity.
      fs.unlinkSync(target)
      curSavedRaw=0
    }
    const curSaved=curSavedRaw<size?curSavedRaw:0
    let reusedComplete=false
    let copyCompleteFrom=null
    let copyPartialFrom=null
    let copyPartialSize=0
    if (hasCacheDir) {
      const cached=path.join(cacheDir,name+'.tmp')
      if (exists(cached)) {
        try {
          predownload.ensureSafePath(root,cached)
          const cstat=fs.lstatSync(cached,{throwIfNoEntry:false})
          if (cstat && cstat.isFile()) {
            if (cstat.size===size && await valid(cached,item)) {
              // Defer complete cache copy until after disk space check (independent copy, no hard-link alias).
              copyCompleteFrom=cached
              reusedComplete=true
            } else if (isCachePartialTrusted(name) && cstat.size>0 && cstat.size<size && cstat.size>curSaved) {
              copyPartialFrom=cached
              copyPartialSize=cstat.size
            }
          }
        } catch (_) {}
      }
    }
    if (reusedComplete) {
      required+=size
      pendingCompleteCopies.push({name,item,from:copyCompleteFrom,to:target,size})
      verifiedBytes+=size
      continue
    }
    if (copyPartialFrom) {
      // Account for the full copy delta BEFORE copying so disk check stays accurate.
      required+=copyPartialSize+(size-copyPartialSize)
      pendingCopies.push({from:copyPartialFrom,to:target,size:copyPartialSize})
      partialBytes+=copyPartialSize
      queue.push({name,item,target,size,received:copyPartialSize})
    } else {
      if (exists(target) && curSavedRaw>=size) fs.unlinkSync(target)
      required+=size-curSaved
      partialBytes+=curSaved
      queue.push({name,item,target,size,received:curSaved})
    }
  }
  if (fs.statfsSync) {
    const disk=fs.statfsSync(root)
    if (disk.bavail*disk.bsize<required) throw Error('space')
  }
  for (const copy of pendingCompleteCopies) {
    if (signal.aborted) throw Error('paused')
    const ok=await copyVerifiedCandidate(copy.from,copy.to,file=>valid(file,copy.item))
    if (!ok) {
      // Source changed mid-copy: candidate temp was discarded without overwriting any valid partial prefix.
      verifiedBytes=Math.max(0,verifiedBytes-copy.size)
      const keepCur=fs.statSync(copy.to,{throwIfNoEntry:false})?.size||0
      const safeCur=keepCur>0 && keepCur<copy.size?keepCur:0
      partialBytes+=safeCur
      queue.push({name:copy.name,item:copy.item,target:copy.to,size:copy.size,received:safeCur})
    }
  }
  for (const copy of pendingCopies) {
    if (signal.aborted) throw Error('paused')
    copyAtomic(copy.from,copy.to)
  }
  // Write target identity only after stale partials are removed, disk check passed, and cache imports finished.
  write(targetFile,{id:job.id,version,basis,manifestHash})
  let received=verifiedBytes+partialBytes
  const buildUrl=(host,name)=>{
    const base=typeof api.requestFn==='function' ? new URL(host) : secure(host)
    base.pathname=(manifest.source+'/'+name).split('/').filter(Boolean).map(encodeURIComponent).join('/')
    return base.href
  }
  const emitProgress=(state='downloading',force=false)=>{
    const pct=total>0?Math.min(queue.length?99:100,Math.floor(received*100/total)):100
    report(state,pct,Math.min(received,total),total,force)
  }
  const resetTask=task=>{
    received=Math.max(0,received-task.received)
    task.received=0
  }
  if (queue.length>0) {
    const domains=await core.retryMetadata(()=>api.domains(),signal)
    let hosts=[...new Set([domains?.primary_cdn,domains?.back_up_cdn].filter(Boolean))]
    if (!hosts.length) throw Error('manifest')
    emitProgress('downloading',true)
    const requestFn=api.requestFn || core.defaultRequest
    const allowInsecure=typeof api.requestFn==='function'
    await core.runDownloadQueue({
      tasks:queue,
      hosts,
      signal,
      allowInsecure,
      probeHost:api.probeHost || null,
      probeUrlBuilder:host=>buildUrl(host,queue[0].name),
      onAuthOrMissingRefresh:async (_err, refreshSignal)=>{
        const sig=refreshSignal || signal
        const refreshedDomains=await core.retryMetadata(()=>api.domains(),sig)
        const refreshedHosts=[...new Set([refreshedDomains?.primary_cdn,refreshedDomains?.back_up_cdn].filter(Boolean))]
        const refreshedUrl=await core.retryMetadata(()=>api.manifestUrl({version,path:basis}),sig)
        const nextManifestUrl=typeof api.requestFn==='function' ? refreshedUrl : secure(refreshedUrl).href
        const refreshedManifest=await core.retryMetadata(()=>api.manifest(nextManifestUrl),sig)
        if (!refreshedManifest || typeof refreshedManifest.source!=='string' ||
            core.computeManifestHash(refreshedManifest.file)!==manifestHash) {
          // Manifest identity changed: abort the stale queue immediately so caller replans cleanly.
          throw Error('manifest')
        }
        if (refreshedHosts.length) hosts=refreshedHosts
        manifest.source=refreshedManifest.source
        return {hosts}
      },
      onStateChange:state=>emitProgress(state,true),
      onTaskReset:resetTask,
      downloadTask:async (task,host,sig)=>{
        return await core.downloadFileResilient({
          url:buildUrl(host,task.name),
          target:task.target,
          size:task.size,
          signal:sig,
          requestFn,
          idleTimeoutMs:api.idleTimeoutMs || 30000,
          verifyFile:file=>valid(file,task.item),
          onReset:()=>resetTask(task),
          onProgress:count=>{
            const delta=count-task.received
            received=Math.max(0,Math.min(total,received+delta))
            task.received=count
            emitProgress('downloading',false)
          }
        })
      },
      verifyTask:task=>valid(task.target,task.item),
      retryBackoffMs:api.retryBackoffMs,
      hostCooldownMs:api.hostCooldownMs,
      offlineProbeDelaysMs:api.offlineProbeDelaysMs,
      offlineBudgetMs:api.offlineBudgetMs
    })
  } else if (total>0) {
    emitProgress('downloading',true)
  }
  const changesSet=new Set(changes.filter(c=>!c.remove).map(c=>c.name.toLowerCase()))
  for (const item of manifest.file) {
    const name=relative(item.path)
    const targetToVerify=changesSet.has(name.toLowerCase())
      ? safe(stage,'new/'+name)
      : safe(root,name)
    if (!(await valid(targetToVerify,item))) throw Error('checksum')
  }
  const previous=safe(root,manifestName)
  if (oldConfig && exists(previous)) {
    const old=read(previous)
    if (old.name===job.id) for (const item of old.files||[]) {
      const name=relative(item.path)
      if (!names.has(name.toLowerCase()) && await valid(safe(root,name),item)) changes.push({name,remove:true})
    }
  }
  if (signal.aborted) throw Error('paused')
  report('installing',0,total,total,true)
  api.writeManifest(safe(stage,'new/'+manifestName),version,basis,job.id,manifest.file)
  api.writeConfig(safe(stage,'new/'+configName),{
    tag:job.id,name:game.game_start_exe_name,params:game.game_start_params||[],version,
    gameUninstallScript:game.game_uninstall_script||''
  })
  changes.push({name:manifestName},{name:configName})
  commit(root,stage,changes,{id:job.id,version,basis,manifestHash,runId:job.runId||''})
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
  try { predownload.clearObsoletePredownloadCaches(root,version,job.id) } catch (_) {}
  return version
}

module.exports = async function run(file,output,api) {
  const job=read(file)
  const runId=job.runId || ''
  const controller=new AbortController()
  const timer=setInterval(()=>{
    if (exists(file+'.pause')) controller.abort()
    try {process.kill(job.parent,0)} catch (e) {if(e.code==='ESRCH') controller.abort()}
  },250)
  const reporter=core.createProgressReporter(output,250,{runId})
  let lastSnapshot={state:'checking',percent:0,received:0,total:0}
  function report(state,percent,received,total,force=false) {
    lastSnapshot={
      state,
      percent:percent!=null?percent:lastSnapshot.percent,
      received:received!=null?received:lastSnapshot.received,
      total:total!=null?total:lastSnapshot.total
    }
    reporter.report(lastSnapshot,force)
  }
  let finalPayload=null
  try {
    const version=await install(job,api,report,controller.signal)
    finalPayload={state:'done',version,runId,seq:reporter.getSeq()+1}
  } catch (error) {
    let reason=String(error.message||error.code||'network')
    if (error.rateLimitExceeded) reason='rate_limit'
    else if (error.code==='ENOSPC') reason='space'
    else if (['EACCES','EPERM','EBUSY'].includes(error.code)) reason='access'
    else if (!['network','space','access','checksum','path','version','manifest','occupied','size','paused','unavailable','rate_limit'].includes(reason)) {
      reason='network'
    }
    finalPayload=controller.signal.aborted
      ? {state:'paused',percent:lastSnapshot.percent,received:lastSnapshot.received,total:lastSnapshot.total,runId,seq:reporter.getSeq()+1}
      : {state:'error',reason,percent:lastSnapshot.percent,received:lastSnapshot.received,total:lastSnapshot.total,runId,seq:reporter.getSeq()+1}
  } finally {
    clearInterval(timer)
    reporter.stop()
  }
  // Never rewrite a succeeded outcome into an error just because writing the receipt failed.
  try {
    return !!core.writeFinalResult(output,finalPayload)
  } catch (_) {
    return false
  }
}
