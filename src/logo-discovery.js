// Optional discovery for sites whose image paths are assembled by JavaScript.
const {app, BrowserWindow, session} = require('electron')
const fs=require('fs'),path=require('path')
const dir=process.env.YOSTAR_LOGO_DIR
const site=new URL(process.env.YOSTAR_LOGO_SITE)
const urls=new Set()
function allowed(raw){
  try{
    const u=new URL(raw)
    return u.protocol==='https:' && [site.hostname,'yo-star.com','yostar.co.jp','yostar.net','yostar.com'].some(h=>u.hostname===h||u.hostname.endsWith('.'+h))
  }catch{return false}
}
app.enableSandbox()
app.disableHardwareAcceleration()
app.on('window-all-closed',()=>{})
app.whenReady().then(async()=>{
  const ses=session.fromPartition('logo-discovery')
  ses.setPermissionRequestHandler((w,p,cb)=>cb(false))
  ses.setPermissionCheckHandler(()=>false)
  ses.on('will-download',e=>e.preventDefault())
  ses.webRequest.onBeforeRequest((d,cb)=>{
    if(/^(data|blob):/.test(d.url))return cb({})
    if(!allowed(d.url)||['media','subFrame','ping'].includes(d.resourceType))return cb({cancel:true})
    if(['image','script','stylesheet'].includes(d.resourceType)){
      urls.add(d.url.split('?')[0])
      fs.writeFileSync(path.join(dir,'resources.json'),JSON.stringify([...urls],null,2))
    }
    cb({})
  })
  const win=new BrowserWindow({show:false,width:1600,height:900,webPreferences:{session:ses,sandbox:true,contextIsolation:true,nodeIntegration:false,backgroundThrottling:false}})
  win.webContents.setWindowOpenHandler(()=>({action:'deny'}))
  win.webContents.on('will-navigate',e=>e.preventDefault())
  await Promise.race([win.loadURL(site.href),new Promise(r=>setTimeout(r,18000))])
  await new Promise(r=>setTimeout(r,9000))
  win.destroy()
  app.exit(0)
}).catch(()=>app.exit(1))
setTimeout(()=>app.exit(1),35000)
