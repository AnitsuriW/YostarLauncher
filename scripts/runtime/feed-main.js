;(() => {
  const fs = require('fs')
  const app = require('electron').app
  const out = process.env.YOSTAR_PUBLIC_RESULT
  if (!out) { app.exit(2); return }
  if (process.env.YOSTAR_INSTALL) {
    if (!app.requestSingleInstanceLock()) { app.exit(3); return }
    require('./install')(process.env.YOSTAR_INSTALL,out,{
      ...metadataWriter,
      game:async signal=>{
        const reply=await Axios.get('/api/launcher/game/config',{signal,timeout:20000})
        if (reply?.code!==200 || !reply.data) throw Error('network')
        return reply.data
      },
      manifestUrl:requestManifestUrl,manifest:requestManifest,domains:requestDomain,hash:getFileCrc64
    }).then(delivered=>app.exit(delivered===false?4:0))
    return
  }
  if (process.env.YOSTAR_PREDOWNLOAD) {
    if (!app.requestSingleInstanceLock()) { app.exit(3); return }
    require('./predownload')(process.env.YOSTAR_PREDOWNLOAD,out,{
      game:async signal=>{
        const reply=await Axios.get('/api/launcher/game/config',{signal,timeout:20000})
        if (reply?.code!==200 || !reply.data) throw Error('network')
        return reply.data
      },
      preload:async signal=>{
        const reply=await Axios.get('/api/launcher/game/config',{signal,params:{version_type:1},timeout:20000})
        if (reply?.code!==200) throw Error('network')
        return reply.data ?? null
      },
      manifestUrl:requestManifestUrl,manifest:requestManifest,domains:requestDomain,hash:getFileCrc64
    }).then(delivered=>app.exit(delivered===false?4:0))
    return
  }
  const predownload = require('./predownload')
  const result = {status:{}}
  function observeLimit(reply) {
    const response=reply?.response || reply
    const retry=response?.headers?.['retry-after']
    if (!retry && response?.status!==429 && response?.code!==429) return
    const seconds=Number(retry) || Math.ceil((Date.parse(retry)-Date.now())/1000) || 60
    result.retryAfter=Math.max(result.retryAfter||0,Math.min(2147483647,Math.ceil(seconds)))
  }
  const routes = {
    base: '/api/launcher/base/config',
    news: '/api/launcher/operations/resource',
    social: '/api/launcher/social/media/resource',
    game: '/api/launcher/game/config'
  }
  function project(name, data) {
    if (name === 'base') return {launcher_background_img:data.launcher_background_img || '',preload_desc:data.preload_desc || ''}
    if (name === 'game') return {
      game_latest_file_path:data.game_latest_file_path || '',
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
  const contentOnly=!!process.env.YOSTAR_CONTENT_ONLY
  const selected=contentOnly ? {base:routes.base,news:routes.news,social:routes.social} :
    process.env.YOSTAR_VERSION_ONLY ? {game:routes.game} : routes
  let preloadRaw=null
  let preloadFetchStatus='unavailable'
  const preloadPromise=contentOnly ? null : Axios.get(routes.game,{params:{version_type:1},timeout:14000,maxRedirects:0,maxContentLength:3000000})
    .then(reply=>{
      observeLimit(reply)
      if (reply?.code===200) {
        if (reply.data) {
          preloadRaw=reply.data
          preloadFetchStatus='ok'
        } else if (reply.data === null) {
          preloadFetchStatus='none'
        }
      } else {
        preloadFetchStatus='unavailable'
      }
    })
    .catch(error=>{ observeLimit(error); preloadFetchStatus='unavailable' })
  Promise.all([
    ...Object.entries(selected).map(async ([name,route])=>{
      try {
        const reply=await Axios.get(route,{timeout:14000,maxRedirects:0,maxContentLength:3000000})
        observeLimit(reply)
        if (reply?.code!==200 || !reply.data) {
          result.status[name]='service'
          return
        }
        if (name==='game' && !predownload.validFormal(reply.data)) {
          result.status.game='invalid'
          return
        }
        result[name]=project(name,reply.data)
        result.status[name]='ok'
      } catch(error) {
        observeLimit(error)
        const code=String(error.code||'')
        result.status[name]=/^[A-Z_]{2,30}$/.test(code)?code:'unavailable'
      }
    }),
    preloadPromise
  ]).then(()=>{
    if (preloadFetchStatus==='ok' && preloadRaw && result.game?.game_latest_version) {
      try {
        const parsed=predownload.parsePredownloadTarget(
          preloadRaw,
          result.game.game_latest_version,
          result.base?.preload_desc || ''
        )
        if (parsed) {
          result.preload=parsed
          result.status.preload='ok'
        } else {
          const disabled=[preloadRaw.is_online,preloadRaw.is_effective,preloadRaw.is_preload].some(v=>v===0 || v===false)
          const version=preloadRaw.game_latest_version
          const released=predownload.validVersion(version) &&
            predownload.versionCompare(version,result.game.game_latest_version)<=0
          result.status.preload=disabled || released ? 'none' : 'invalid'
        }
      } catch (_) {
        result.status.preload='invalid'
      }
    } else if (preloadFetchStatus==='ok' && !result.game?.game_latest_version) {
      result.status.preload='unavailable'
    } else {
      result.status.preload=preloadFetchStatus
    }
    finish()
  })
})()
