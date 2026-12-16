const {app,session,BrowserWindow,net}=require('electron')
const fs=require('fs'),path=require('path'),crypto=require('crypto'),read=require('./inspect')
const root=path.resolve(__dirname,'../../../../..')
const dir=path.join(root,'work/font-trial/site-fonts')
const log=s=>fs.appendFileSync(path.join(dir,'result.txt'),s+'\n')
const sleep=ms=>new Promise(r=>setTimeout(r,ms))
app.enableSandbox()
app.disableHardwareAcceleration()
function fetchBytes(url){
 return new Promise((resolve,reject)=>{
  const req=net.request({url,redirect:'error',session:session.fromPartition('font-build')})
  const timer=setTimeout(()=>{req.abort();reject(Error('timeout'))},14000)
  req.on('error',reject)
  req.on('response',res=>{
   const chunks=[];let size=0
   res.on('error',reject)
   res.on('data',b=>{size+=b.length;if(size>40000000){req.abort();reject(Error('size limit'))}else chunks.push(b)})
   res.on('end',()=>{clearTimeout(timer);if(res.statusCode===200)resolve(Buffer.concat(chunks));else reject(Error(String(res.statusCode)))})
  })
  req.end()
 })
}
async function collect(g){
 const ses=session.fromPartition('font-build')
 const origin=new URL(g.news).hostname
 const allowed=u=>u.protocol==='https:'&&[origin,'yo-star.com','yostar.co.jp','yostar.net','yostar.com','fonts.googleapis.com','fonts.gstatic.com','use.typekit.net','p.typekit.net'].some(h=>u.hostname===h||u.hostname.endsWith('.'+h))
 const loaded=new Set(),css=new Set()
 ses.setPermissionRequestHandler((w,p,cb)=>cb(false))
 ses.setPermissionCheckHandler(()=>false)
 ses.webRequest.onBeforeRequest((d,cb)=>{
   const u=new URL(d.url)
   if(['data:','blob:'].includes(u.protocol))return cb({cancel:false})
   const cancel=!allowed(u)||['media','subFrame','ping'].includes(d.resourceType)||/analytics|googletagmanager|doubleclick|\/collect[/?]/i.test(d.url)
   if(!cancel&&d.resourceType==='font')loaded.add(d.url)
   if(!cancel&&d.resourceType==='stylesheet')css.add(d.url)
   cb({cancel})
 })
 const win=new BrowserWindow({show:false,width:1440,height:960,webPreferences:{session:ses,sandbox:true,contextIsolation:true,nodeIntegration:false,backgroundThrottling:false}})
 const wc=win.webContents
 wc.setWindowOpenHandler(()=>({action:'deny'}))
 wc.on('will-navigate',e=>e.preventDefault())
 try{
  const file=path.join(root,'data',g.id+'.json')
  const groups=JSON.parse(fs.readFileSync(fs.existsSync(file)?file:path.join(root,'assets',g.id,'seed.json'),'utf8')).news.news_list.data.news
  const q={tabs:groups.map(x=>x.typeLabel),titles:groups.flatMap(x=>x.rows.map(a=>a.title))}
  await win.loadURL(g.news)
  let info
  for(let i=0;i<22;i++){
   await sleep(500)
   info=await wc.executeJavaScriptInIsolatedWorld(1001,[{code:'('+read.toString()+')('+JSON.stringify(q)+')'}])
   if(info&&i>=2)break
  }
  if(!info)throw Error('No matching news')
  const {styles,matched}=info
  const faces=[],files=[]
  function parse(text,base){
   for(const m of text.matchAll(/@font-face\s*\{([^}]+)\}/gi)){
    const family=m[1].match(/font-family\s*:\s*([^;]+)/i)?.[1].replace(/["']/g,'').trim()
    const weight=m[1].match(/font-weight\s*:\s*([^;]+)/i)?.[1].trim()||'400'
    for(const v of m[1].matchAll(/url\(\s*["']?([^"')]+)["']?\s*\)/gi)){
     try{const u=new URL(v[1],base);if(allowed(u))faces.push({family,weight,url:u.href})}catch{}
    }
   }
  }
  parse(info.inline,g.news)
  for(const url of new Set([...css,...info.sheets])){
   try{if(allowed(new URL(url)))parse((await fetchBytes(url)).toString(),url)}catch{}
  }
  const wanted=Object.values(styles).flatMap(s=>s.family.replace(/["']/g,'').split(',').map(x=>x.trim().toLowerCase()))
  if(g.id==='StellaSora_JP')wanted.push('outfit-medium')
  const relevant=faces.filter(x=>wanted.includes((x.family||'').toLowerCase()))
  const urls=new Set([...loaded,...relevant.filter(x=>relevant.filter(y=>y.family===x.family).length<10).map(x=>x.url)])
  const save=()=>fs.writeFileSync(path.join(dir,g.id+'.json'),JSON.stringify({styles,matched,files},null,2))
  save()
  const queue=[...urls].slice(0,160)
  await Promise.all(Array.from({length:4},async()=>{while(queue.length){
   const url=queue.shift()
   try{
    const b=await fetchBytes(url)
    if(!['00010000','4f54544f','774f4646','774f4632','74746366'].includes(b.subarray(0,4).toString('hex')))continue
    const name=crypto.createHash('sha256').update(b).digest('hex')+'.font'
    fs.writeFileSync(path.join(dir,name),b)
    const aliases=faces.filter(x=>x.url===url)
    files.push({name,aliases:aliases.map(({family,weight})=>({family,weight})),source:new URL(url).pathname.split('/').pop()})
    save()
   }catch{}
  }}))
  log(g.id+' OK '+files.length+' fonts '+JSON.stringify(styles))
 }finally{win.destroy()}
}
app.on('window-all-closed',()=>{})
app.whenReady().then(async()=>{
 fs.writeFileSync(path.join(dir,'result.txt'),'')
 for(const g of JSON.parse(fs.readFileSync(path.join(root,'config/games.json'),'utf8'))){
  if(!['Arknights_JP','MajSoul_JP','StellaSora_JP'].includes(g.id))continue
  log(g.id+' ...')
  try{await collect(g)}catch(e){log(g.id+' ERROR '+e.message.slice(0,160))}
 }
 log('DONE');app.exit(0)
}).catch(e=>{log(String(e));app.exit(1)})
