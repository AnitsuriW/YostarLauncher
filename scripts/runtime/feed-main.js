;(() => {
  const fs = require('fs')
  const app = require('electron').app
  const out = process.env.YOSTAR_PUBLIC_RESULT
  if (!out) { app.exit(2); return }
  if (process.env.YOSTAR_INSTALL) {
    if (!app.requestSingleInstanceLock()) { app.exit(3); return }
    require('./install')(process.env.YOSTAR_INSTALL,out,{
      ...metadataWriter,
      game:async()=>{
        const reply=await Axios.get('/api/launcher/game/config',{timeout:20000})
        if (reply?.code!==200 || !reply.data) throw Error('network')
        return reply.data
      },
      manifestUrl:requestManifestUrl,manifest:requestManifest,domains:requestDomain,hash:getFileCrc64
    }).then(()=>app.exit(0))
    return
  }
  const result = {status:{}}
  const routes = {
    base: '/api/launcher/base/config',
    news: '/api/launcher/operations/resource',
    social: '/api/launcher/social/media/resource',
    game: '/api/launcher/game/config'
  }
  function project(name, data) {
    if (name === 'base') return {launcher_background_img:data.launcher_background_img || ''}
    if (name === 'game') return {
      game_latest_version:data.game_latest_version || '',
      game_lowest_version:data.game_lowest_version || '',
      decompression_size:data.decompression_size || ''
    }
    if (name === 'social') return {
      social_media_resource_open:data.social_media_resource_open,
      social_media_resource_list:(data.social_media_resource_list||[]).map(
        ({social_media_channel,jump_url})=>({social_media_channel,jump_url}))
    }
    return {
      operations_resource_open:data.operations_resource_open,
      banner_loop:data.banner_loop,time_interval:data.time_interval,
      operations_banner_list:(data.operations_banner_list||[]).map(({banner_img,jump_url})=>({banner_img,jump_url})),
      news_list:{code:data.news_list?.code,data:{news:(data.news_list?.data?.news||[]).map(t=>({
        typeLabel:t.typeLabel,rows:(t.rows||[]).map(({title,link,publishTime,thumbnail})=>({
          title,link,publishTime,thumbnail:[].concat(thumbnail||[]).find(v=>typeof v==='string' && v.trim())||null
        }))
      }))}},
      notice_list:(data.notice_list||[]).map(t=>({notice_type:t.notice_type,
        notice_detail_list:(t.notice_detail_list||[]).map(({notice_time,jump_url,notice_title})=>
          ({notice_time,jump_url,notice_title}))}))
    }
  }
  const finish = () => {
    fs.writeFileSync(out+'.tmp',JSON.stringify(result))
    fs.renameSync(out+'.tmp',out)
    app.exit(0)
  }
  setTimeout(finish,18000)
  const selected=process.env.YOSTAR_VERSION_ONLY ? {game:routes.game} : routes
  Promise.all(Object.entries(selected).map(async ([name,route])=>{
    try {
      const reply=await Axios.get(route,{timeout:14000,maxRedirects:0,maxContentLength:3000000})
      if (reply?.code!==200 || !reply.data) {
        result.status[name]='service'
        return
      }
      result[name]=project(name,reply.data)
      result.status[name]='ok'
    } catch(error) {
      const code=String(error.code||'')
      result.status[name]=/^[A-Z_]{2,30}$/.test(code)?code:'unavailable'
    }
  })).then(finish)
})()
