const fs = require('fs')
const path = require('path')
const https = require('https')
const {pipeline} = require('stream/promises')

const manifestName = 'manifest.json'
const configName = 'game-launcher-config.json'
const stageName = '.yostar-install'
const predownload = require('./predownload')
const read = file => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, ''))
const exists = file => fs.existsSync(file)
const mkdir = dir => fs.mkdirSync(dir, {recursive:true})

function write(file, data) {
  if (exists(file+'.new')) fs.unlinkSync(file+'.new')
  fs.writeFileSync(file+'.new', JSON.stringify(data), {flag:'wx'})
  fs.renameSync(file+'.new', file)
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
  const url = new URL(value)
  if (url.protocol !== 'https:' || url.username || url.password) throw Error('network')
  return url
}

function response(url, start, signal, redirects=0) {
  return new Promise((resolve,reject)=>{
    const request = https.get(secure(url), {
      headers:start ? {Range:'bytes='+start+'-'} : {}, signal
    }, res=>{
      if (res.statusCode>=300 && res.statusCode<400 && res.headers.location && redirects<4) {
        res.resume()
        resolve(response(new URL(res.headers.location,url),start,signal,redirects+1))
      } else resolve(res)
    })
    request.setTimeout(30000,()=>request.destroy(Error('network')))
    request.on('error',reject)
  })
}

async function download(url, target, size, signal, progress) {
  let start = fs.statSync(target,{throwIfNoEntry:false})?.size || 0
  if (start>size) {fs.unlinkSync(target); start=0}
  if (start===size && exists(target)) return
  if (!size) {fs.writeFileSync(target,''); return}
  const res = await response(url,start,signal)
  if (res.statusCode===200) start=0
  else if (res.statusCode!==206 || !(res.headers['content-range']||'').startsWith('bytes '+start+'-')) {
    res.destroy()
    throw Error('network')
  }
  let received=start
  res.on('data',chunk=>{
    received+=chunk.length
    if (received>size) res.destroy(Error('size'))
    progress(received)
  })
  await pipeline(res,fs.createWriteStream(target,{flags:start?'a':'w'}),{signal})
  if (received!==size) throw Error('network')
}

function rollback(root, stage) {
  const journal=safe(stage,'journal.json')
  if (!exists(journal)) return
  for (const change of read(journal).reverse()) {
    const file=safe(root,change.name)
    const backup=safe(stage,'old/'+change.name)
    const pending=safe(stage,'new/'+change.name)
    if (!change.remove && !exists(pending) && exists(file)) move(file,pending)
    if (exists(backup)) move(backup,file)
  }
  fs.unlinkSync(journal)
}

function finishCommit(stage) {
  const receipt=safe(stage,'committed.json')
  if (!exists(receipt)) return
  const dirs=new Set()
  for (const change of read(receipt)) {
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

function commit(root,stage,changes) {
  const journal=safe(stage,'journal.json')
  write(journal,changes)
  try {
    for (const change of changes) {
      const file=safe(root,change.name)
      if (exists(file)) {
        if (!fs.statSync(file).isFile()) throw Error('path')
        move(file,safe(stage,'old/'+change.name))
      }
      if (!change.remove) move(safe(stage,'new/'+change.name),file)
    }
    fs.renameSync(journal,safe(stage,'committed.json'))
  } catch (error) {
    rollback(root,stage)
    throw error
  }
  finishCommit(stage)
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
  const owner=safe(stage,'owner.json'), idle=safe(stage,'idle.json')
  if (!exists(owner) && exists(idle) && read(idle)===job.id) fs.renameSync(idle,owner)
  if (!exists(owner) || read(owner)!==job.id) throw Error('path')
  finishCommit(stage)
  rollback(root,stage)
  const oldConfig=exists(safe(root,configName)) ? read(safe(root,configName)) : null
  if (oldConfig && oldConfig.tag!==job.id) throw Error('path')
  report('checking',0)
  const game=await api.game()
  const version=game.game_latest_version
  const basis=game.game_latest_file_path
  const exe=String(game.game_start_exe_name).replace(/\.exe$/i,'')+'.exe'
  if (!/^\d+(\.\d+){1,3}$/.test(version) || !basis ||
      (oldConfig && older(version,oldConfig.version)) || exe.toLowerCase()!==job.exe.toLowerCase() ||
      JSON.stringify(game.game_start_params||[])!==JSON.stringify(job.args)) throw Error('version')
  const url=await api.manifestUrl({version,path:basis})
  const manifest=await api.manifest(secure(url).href)
  const names=validate(manifest.file)
  if (!names.has(exe.toLowerCase()) || (job.process && !names.has(job.process.toLowerCase()))) throw Error('manifest')
  const domains=await api.domains()
  const hosts=[...new Set([domains.primary_cdn,domains.back_up_cdn].filter(Boolean))]
  if (!hosts.length || typeof manifest.source!=='string') throw Error('manifest')
  const valid=async (file,item)=>{
    const info=fs.statSync(file,{throwIfNoEntry:false})
    return info?.isFile() && info.size===Number(item.size) && String(await api.hash(file))===String(item.hash)
  }
  const changes=[]
  const queue=[]
  let total=0, checked=0, required=0
  mkdir(safe(stage,'new'))
  for (const item of manifest.file) {
    if (signal.aborted) throw Error('paused')
    const name=relative(item.path)
    const local=safe(root,name)
    report('checking',Math.floor(100*checked++/manifest.file.length))
    if (await valid(local,item)) continue
    if (!oldConfig && exists(local)) throw Error('occupied')
    const target=safe(stage,'new/'+name)
    changes.push({name})
    if (await valid(target,item)) continue
    const size=Number(item.size)
    // Reuse compatible official/launcher .predownload cache when available.
    const cacheDir=predownload.getCacheDirectory(root,{version,basis})
    const cached=exists(cacheDir)?path.join(cacheDir,name+'.tmp'):null
    if (cached && exists(cached)) {
      try {
        predownload.ensureSafePath(root,cached)
        const cstat=fs.lstatSync(cached,{throwIfNoEntry:false})
        if (cstat && cstat.isFile()) {
          if (cstat.size===size && await valid(cached,item)) {
            mkdir(path.dirname(target))
            try {
              if (exists(target)) fs.unlinkSync(target)
              fs.linkSync(cached,target)
            } catch (_) {
              fs.copyFileSync(cached,target)
            }
            continue
          } else if (cstat.size>0 && cstat.size<size) {
            const curSaved=fs.statSync(target,{throwIfNoEntry:false})?.size||0
            if (cstat.size>curSaved) {
              mkdir(path.dirname(target))
              fs.copyFileSync(cached,target)
            }
          }
        }
      } catch (_) {}
    }
    const saved=fs.statSync(target,{throwIfNoEntry:false})?.size||0
    if (exists(target) && saved>=size) fs.unlinkSync(target)
    required+=size-(saved<size?saved:0)
    queue.push({name,item,target,size,received:0})
    total+=size
  }
  if (fs.statfsSync) {
    const disk=fs.statfsSync(root)
    if (disk.bavail*disk.bsize<required) throw Error('space')
  }
  let next=0, received=0, failure
  async function worker() {
    while (!failure && next<queue.length) {
      const task=queue[next++]
      mkdir(path.dirname(task.target))
      for (let attempt=0;attempt<4;attempt++) {
        if (signal.aborted) throw Error('paused')
        const url=secure(hosts[attempt%hosts.length])
        url.pathname=(manifest.source+'/'+task.name).split('/').filter(Boolean).map(encodeURIComponent).join('/')
        try {
          await download(url,task.target,task.size,signal,count=>{
            received+=count-task.received
            task.received=count
            report('downloading',Math.min(100,Math.floor(received*100/(total||1))),received,total)
          })
          if (await valid(task.target,task.item)) break
          fs.unlinkSync(task.target)
          throw Error('checksum')
        } catch (error) {
          if (attempt===3 || error.code==='ENOSPC' || signal.aborted) throw error
        }
      }
    }
  }
  await Promise.all(Array.from({length:Math.min(4,queue.length)},()=>worker().catch(e=>{failure=e})))
  if (failure) throw failure
  const previous=safe(root,manifestName)
  if (oldConfig && exists(previous)) {
    const old=read(previous)
    if (old.name===job.id) for (const item of old.files||[]) {
      const name=relative(item.path)
      if (!names.has(name.toLowerCase()) && await valid(safe(root,name),item)) changes.push({name,remove:true})
    }
  }
  if (signal.aborted) throw Error('paused')
  report('installing',0)
  api.writeManifest(safe(stage,'new/'+manifestName),version,basis,job.id,manifest.file)
  api.writeConfig(safe(stage,'new/'+configName),{
    tag:job.id,name:game.game_start_exe_name,params:game.game_start_params||[],version,
    gameUninstallScript:game.game_uninstall_script||''
  })
  changes.push({name:manifestName},{name:configName})
  commit(root,stage,changes)
  if (fs.readdirSync(stage).length===1) {
    fs.unlinkSync(owner)
    fs.rmdirSync(stage)
  } else fs.renameSync(owner,idle)
  try { predownload.clearObsoletePredownloadCaches(root,version) } catch (_) {}
  return version
}

module.exports = async function run(file,output,api) {
  const job=read(file)
  const controller=new AbortController()
  const timer=setInterval(()=>{
    if (exists(file+'.pause')) controller.abort()
    try {process.kill(job.parent,0)} catch (e) {if(e.code==='ESRCH') controller.abort()}
  },250)
  let last=0,phase=''
  function report(state,percent,received,total) {
    if (phase===state && Date.now()-last<250) return
    phase=state
    last=Date.now()
    write(output,{state,percent,received,total})
  }
  try {
    const version=await install(job,api,report,controller.signal)
    write(output,{state:'done',version})
  } catch (error) {
    let reason=String(error.message||error.code||'network')
    if (error.code==='ENOSPC') reason='space'
    if (['EACCES','EPERM','EBUSY'].includes(error.code)) reason='access'
    write(output,{state:controller.signal.aborted?'paused':'error',reason})
  } finally {clearInterval(timer)}
}
