"""Collect transparent title artwork. Optional inspection also observes the rendered site."""
import concurrent.futures as futures
import base64, hashlib, html, json, os, re, sys, time, shutil, struct, subprocess
from pathlib import Path
from urllib.parse import urljoin, urlsplit
from urllib.request import Request, build_opener, HTTPRedirectHandler
os.environ.setdefault('OPENCV_IO_MAX_IMAGE_PIXELS','32000000')
from logo_match import cv, np, read, references, evidence

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT/'data'/'logos'
LINK = re.compile(r"""(?:https://|//|/|\.\.?/)?[\w./@%+~-]+\.(?:css|m?js|png|webp|avif|svg)(?:\?[^"'()\s<>]*)?""",re.I)
TITLE = re.compile(r'logo|title|brand|slogan|loading-center|logotype|kv[-_.]|wordmark',re.I)

def asset_urls(base, site, link):
    # Never prepend a directory to an absolute or protocol-relative URL.
    parsed=urlsplit(link)
    target=urljoin(base,link)
    urls={target}
    if not (parsed.scheme or parsed.netloc or link.startswith('/')):
        urls.update((urljoin(site,link),urljoin(base,'../'+link)))
    return {u for u in urls if not re.search(r'/https?:/',urlsplit(u).path,re.I)}

def candidate(raw, ref):
    image = cv.imdecode(np.frombuffer(raw,np.uint8),cv.IMREAD_UNCHANGED)
    if image is None or image.ndim!=3 or image.shape[2]!=4 or image.dtype!=np.uint8:
        return
    x,y,w,h = cv.boundingRect(image[:,:,3])
    if min(w,h)<50 or not .68 < (w/h)/(ref.shape[1]/ref.shape[0]) < 1.45:
        return
    image = image[y:y+h,x:x+w]
    alpha = image[:,:,3]
    if not .06 < np.mean(alpha>32) < .87 or np.mean(alpha<10)<.1:
        return
    small = cv.resize(image,(ref.shape[1],ref.shape[0]),interpolation=cv.INTER_AREA)
    score = max(evidence(a,b) for a in references(ref) for b in references(small))
    if score>=9:
        return image

def save(path, data):
    temp=path.with_suffix('.'+str(os.getpid())+'.tmp')
    temp.write_bytes(data)
    os.replace(temp,path)

def launcher_background(game, info):
    """Read the original Electron artwork without starting or unpacking the app."""
    archive=ROOT.parent/(game['id']+'_Gamelauncher')/'resources/app.asar'
    if archive.exists():
        with archive.open('rb') as stream:
            _,size,_,length=struct.unpack('<4I',stream.read(16))
            if not 0<length<=size<=32_000_000:
                raise ValueError('Invalid ASAR header')
            entry=json.loads(stream.read(length))
            for part in info['entry'].split('/'):
                entry=entry.get('files',{}).get(part,{})
            if 'offset' in entry:
                stream.seek(8+size+int(entry['offset']))
                raw=stream.read(entry['size'])
                if hashlib.sha256(raw).hexdigest()==info['background_sha256']:
                    return raw
    # A launcher update may replace its default art. Keep the verified source
    # for this extraction recipe instead of applying the mask to unrelated art.
    raw=(ROOT/'assets'/game['id']/'default.png').read_bytes()
    if hashlib.sha256(raw).hexdigest()!=info['background_sha256']:
        raise ValueError('Original launcher artwork unavailable')
    return raw

def extract_azupro(raw):
    # This crop is only used to prepare the bundled transparent reference.
    # Wallpaper recognition never depends on a campaign filename or this crop.
    image=cv.imdecode(np.frombuffer(raw,np.uint8),cv.IMREAD_COLOR)[15:131,37:389].copy()
    blue,green,red=cv.split(image.astype(np.int16))
    ink=(blue>red+20)&(blue>green+9)
    ink[:,:10]=False
    ink[36:67,:25]=False
    mask=ink|(image.min(axis=2)>248)
    count,labels,stats,_=cv.connectedComponentsWithStats(mask.astype(np.uint8))
    keep=[i for i in range(1,count) if stats[i,4]>13 and ink[labels==i].any()]
    alpha=np.isin(labels,keep).astype(np.float64)
    alpha=cv.morphologyEx(alpha,cv.MORPH_CLOSE,np.ones((4,4),np.uint8),anchor=(1,1))
    alpha=cv.GaussianBlur(np.roll(alpha,(1,1),axis=(0,1)),(3,3),.55)
    # Keep the white outline clean where its antialiasing met the pink scenery.
    image[(alpha<.99)&~ink]=255
    result=np.dstack((image,(alpha*255).astype(np.uint8)))
    result[result[:,:,3]==0]=0
    x,y,w,h=cv.boundingRect(result[:,:,3])
    return result[y:y+h,x:x+w]

def rendered(game):
    folder=ROOT/'work'/'logo-discovery'/game['id']
    engine=folder/'engine'
    app=engine/'resources'/'app'
    app.mkdir(parents=True,exist_ok=True)
    for f in (ROOT/'runtime').iterdir():
        if f.is_file() and not (engine/f.name).exists():
            shutil.copy2(f,engine/f.name)
    if not (engine/'locales').exists():
        shutil.copytree(ROOT/'runtime/locales',engine/'locales')
    shutil.copy2(ROOT/'scripts/logos/logo-discovery.js',app/'main.js')
    (app/'package.json').write_text(json.dumps(dict(name='logo-discovery',main='main.js',version='1.0.0')))
    env=dict(os.environ,YOSTAR_LOGO_DIR=str(folder),YOSTAR_LOGO_SITE=game['site'])
    env.pop('ELECTRON_RUN_AS_NODE',None)
    env.pop('NODE_OPTIONS',None)
    subprocess.run([str(engine/'Desktop.exe'),'--in-process-gpu','--user-data-dir='+str(folder/'profile')],env=env,timeout=45)
    path=folder/'resources.json'
    return json.loads(path.read_text()) if path.exists() else []

def collect(game,inspect=False):
    name,site=game['id'],game['site']
    if name=='AZUPRO_JP':
        folder=ROOT/'assets'/name
        metadata=folder/'logo-source.json'
        info=json.loads(metadata.read_text(encoding='utf-8'))
        logo=extract_azupro(launcher_background(game,info))
        png=cv.imencode('.png',logo)[1].tobytes()
        info.update(width=logo.shape[1],height=logo.shape[0],sha256=hashlib.sha256(png).hexdigest())
        save(folder/'logo.png',png)
        save(metadata,(json.dumps(info,indent=2)+'\n').encode())
        print(name,'original launcher',info['entry'],info['width'],'x',info['height'])
        return True
    domains=[urlsplit(site).hostname,'yo-star.com','yostar.co.jp','yostar.net','yostar.com']
    def allowed(url):
        u=urlsplit(url)
        if re.search(r'/https?:/',u.path,re.I):return False
        return u.scheme=='https' and u.port in (443,None) and any(u.hostname==d or (u.hostname or '').endswith('.'+d) for d in domains)
    class Redirect(HTTPRedirectHandler):
        def redirect_request(self,req,fp,code,msg,headers,newurl):
            if allowed(newurl):
                return super().redirect_request(req,fp,code,msg,headers,newurl)
    opener=build_opener(Redirect())
    def get(url):
        if not allowed(url):
            raise ValueError('outside official site')
        with opener.open(Request(url,headers={'User-Agent':'Mozilla/5.0','Referer':site}),timeout=8) as res:
            data=res.read(16000001)
            if len(data)>16000000:
                raise ValueError('too large')
            return res.url,data
    ref=read(ROOT/'assets'/name/'logo.png')
    dest=OUT/(name+'.png')
    best=read(dest) if dest.exists() else ref
    if best is None:best=ref
    if not inspect and dest.exists() and dest.with_suffix('.json').exists() and time.time()-dest.stat().st_mtime < 90*86400:
        return True
    queue=[site,game['news']]
    seen=set()
    # Optional official CDN mirrors supplement discovery. They never determine
    # whether a wallpaper already has a title.
    metadata=ROOT/'assets'/name/'logo-source.json'
    mirrors=[json.loads(metadata.read_text())['url']] if metadata.exists() else []
    images=set(mirrors)
    errors=[]
    trace=[]
    folder=ROOT/'work'/'logo-discovery'/name
    observed=set()
    def keep(source,raw):
        key=hashlib.sha256(raw).hexdigest()[:12]
        save(folder/(key+'.img'),raw)
        save(folder/(key+'.url'),source.encode())
    if inspect:
        folder.mkdir(parents=True,exist_ok=True)
        print('Logo scan v3 |',name,'|',time.strftime('%Y-%m-%d %H:%M:%S'),flush=True)
        try:
            previous=folder/'resources.json'
            urls=json.loads(previous.read_text()) if previous.exists() else rendered(game)
            for url in urls:
                if not allowed(url):continue
                if url.endswith(('.js','.css')):queue.insert(0,url)
                elif url.lower().endswith(('.png','.webp')) and not re.search(r'avatar-|icon\d|roles_sprite|news-bg',url):
                    observed.add(url)
                    images.add(url)
        except Exception as exc:errors.append('render '+str(exc))
    if inspect:
        print('Observed image candidates:',len(observed),flush=True)
        queue.sort(key=lambda u:(u!=site and not u.endswith('/PCdownload'),not re.search(r'/(Home|Index|main|Nav|Footer)[-./]',u),u))
    until=time.monotonic()+(110 if inspect else 70)
    while queue and len(seen)<(55 if inspect else 22) and time.monotonic()<until:
        url=queue.pop(0)
        if url in seen:continue
        seen.add(url)
        try:
            base,raw=get(url)
            trace.append(base)
            body=html.unescape(raw.decode('utf-8','replace')).replace('\\/','/').replace('\\u002F','/')
            if inspect:
                for data in re.findall(r'data:image/(?:png|webp);base64,([a-zA-Z0-9+/=]{4000,})',body):
                    keep(base,base64.b64decode(data))
            for link in LINK.findall(body):
                target=urljoin(base,link)
                if not allowed(target):continue
                if urlsplit(target).path.lower().endswith(('.js','.mjs','.css')):
                    if target not in seen and target not in queue:queue.append(target)
                elif TITLE.search(link):
                    images.update(asset_urls(base,site,link))
        except Exception as exc:errors.append(url+' '+str(exc))
    for url in sorted(images,key=lambda u:(u not in observed,u not in mirrors,not TITLE.search(u),len(u)))[:45]:
        if time.monotonic()>until+(120 if inspect else 45):break
        try:
            source,raw=get(url)
            trace.append(source)
            if inspect and raw.startswith((b'\x89PNG',b'RIFF',b'\xff\xd8')):
                keep(source,raw)
            image=candidate(raw,ref)
            if image is None or image.shape[0]*image.shape[1]<=best.shape[0]*best.shape[1]:continue
            png=cv.imencode('.png',image)[1].tobytes()
            save(dest,png)
            save(dest.with_suffix('.json'),json.dumps(dict(url=source,width=image.shape[1],height=image.shape[0],sha256=hashlib.sha256(png).hexdigest()),indent=2).encode())
            best=image
        except Exception as exc:errors.append(url+' '+str(exc))
    if inspect:
        (folder/'requests.txt').write_text('\n'.join(['Logo scan v3',time.strftime('%Y-%m-%d %H:%M:%S')]+trace+errors),encoding='utf-8')
        print('Report:',folder/'requests.txt')
        for item in trace:
            if TITLE.search(item):print(item)
    print(name,len(images),'candidates',best.shape[:2], 'cached' if dest.exists() else 'bundled',errors[:1],flush=True)
    return dest.exists() or metadata.exists()

if __name__=='__main__':
    OUT.mkdir(parents=True,exist_ok=True)
    games=json.loads((ROOT/'config/games.json').read_text(encoding='utf-8-sig'))
    if len(sys.argv)==3 and sys.argv[1]=='--inspect':
        game=next(g for g in games if g['id']==sys.argv[2])
        sys.exit(0 if collect(game,True) else 1)
    if '--missing' in sys.argv:
        games=[g for g in games if not (ROOT/'assets'/g['id']/'logo-source.json').exists()]
    with futures.ThreadPoolExecutor(max_workers=3) as pool:
        ok=list(pool.map(collect,games))
    sys.exit(0 if all(ok) else 1)
