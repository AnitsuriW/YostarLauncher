"""Prepare windowless public-content copies locally, leaving all publisher installs intact."""
from pathlib import Path
import json
import os
import re
import shutil
import sys
_script_dir = str(Path(__file__).resolve().parent)
if _script_dir not in sys.path:
    sys.path.insert(0, _script_dir)
from seed import Package, ROOT, retired_games

def link(source, target):
    if target.exists() and os.path.samefile(source,target):
        return
    temp = target.with_suffix(target.suffix+'.new')
    if temp.exists(): temp.unlink()
    try: os.link(source,temp)
    except OSError: shutil.copyfile(source,temp)
    temp.replace(target)

def metadata_writer(pkg, code):
    if 'function insertManifestFile(' in code:
        return 'const metadataWriter={writeManifest:(file,v,b,id,files)=>insertManifestFile(file,v,b,files),writeConfig:insertGameConfigFile};'
    for name in pkg.files['out']['files']['main']['files']:
        if not name.startswith('index-'):
            continue
        worker = pkg.read('out/main/'+name).decode()
        writers = re.findall(r'^function insert(?:Manifest|GameConfig)File\([^\n]+\n.*?^}',worker,re.M|re.S)
        if len(writers)==2:
            return ('const metadataWriter=(()=>{const utils=require("@launcher/utils");\n'
                    +'\n'.join(writers)+'\nreturn {writeManifest:insertManifestFile,writeConfig:insertGameConfigFile};})();')
    raise RuntimeError('Unsupported game metadata format')

def build(tag):
    original = ROOT.parent/(tag+'_Gamelauncher')/'resources/app.asar'
    pkg = Package(original)
    version = json.loads(pkg.read('package.json'))['version']
    runtime = ROOT/'runtime'
    dest = ROOT/'providers'/tag
    app = dest/'resources/app'
    main = app/'out/main'
    main.mkdir(parents=True,exist_ok=True)
    (dest/'locales').mkdir(exist_ok=True)
    for f in runtime.iterdir():
        if f.is_file():
            link(f,dest/('Content.exe' if f.name=='Desktop.exe' else f.name))
    for f in (runtime/'locales').glob('*.pak'):
        link(f,dest/'locales'/f.name)
    code = pkg.read('out/main/index.js').decode()
    boundary = code.rfind('\nsystem();')
    if boundary < 0 or 'const Axios = axios.create(' not in code:
        raise RuntimeError('Unsupported launcher version: '+tag)
    # Exclude the entire startup sequence (tray, telemetry, updates and game window).
    code = code[:boundary]+'\n'
    code,n = re.subn(r'const workerLogger = CreateLogger\(\{[^;]*?\}\);',
                     'const workerLogger = {postMessage() {}, on() {}};',code)
    if n != 1: raise RuntimeError('Unrecognized logger: '+tag)
    code = code.replace('const workerDownloader = CreateDownloader({});',
                        'const workerDownloader = {on() {}, postMessage() {}};')
    # The display copy ships without the publisher's workers. Disable every
    # corresponding factory as well, including the old Mahjong Soul variant.
    code = re.sub(r'new (?:node_)?worker_threads\.Worker\(require\.resolve\("[^"]+"\), options\)',
                  'null',code)
    code = code.replace('new worker_threads.Worker(workerInfo.worker.constructor.name)','null')
    if 'new node_worker_threads.Worker(' in code or 'new worker_threads.Worker(' in code:
        raise RuntimeError('Unexpected background worker: '+tag)
    code = re.sub(r'^(?:async )?function (?:createWorkerLogReporter|startThreads|reportDeviceInfo|CreateLogReporter)\([^\n]*\n.*?^}\r?\n',
                  '',code,flags=re.M|re.S)
    code = re.sub(r'^const requestLogger(?:Config)? = async \(\) => \{\r?\n.*?^};\r?\n',
                  '',code,flags=re.M|re.S)
    forbidden = ('log.aliyuncs.com','/api/open/api/config','/api/launcher/advanced/config',
                 'reportDeviceInfo','startThreads()', 'putLogs(', 'createWorkerLogReporter')
    if any(item in code for item in forbidden):
        raise RuntimeError('Unexpected telemetry code in display module: '+tag)
    for name in pkg.files['out']['files']['main']['files']:
        if re.fullmatch(r'(types|constant|config)-[\w-]+\.js',name):
            (main/name).write_bytes(pkg.read('out/main/'+name))
    dependency = 'module.paths.unshift('+json.dumps(str(original/'node_modules'))+');\n'
    tail = (ROOT/'scripts/runtime/feed-main.js').read_text('utf8')
    writer = metadata_writer(pkg,code)
    shutil.copyfile(ROOT/'scripts/runtime/install.js',main/'install.js')
    (main/'display.js').write_text(dependency+code+'\n'+writer+'\n'+tail,'utf8')
    (main/'index.js').write_text("""const {app,dialog}=require('electron')
const fs=require('fs')
const out=process.env.YOSTAR_PUBLIC_RESULT
function stop(e) {
  if(out) fs.writeFileSync(out,JSON.stringify({status:{startup:e.code||e.name||'error'}}))
  app.exit(1)
}
process.on('uncaughtException',stop)
process.on('unhandledRejection',stop)
app.whenReady().then(()=>require('./display.js')).catch(stop)
""",'utf8')
    (app/'package.json').write_text(json.dumps({'name':'yostar-content-'+tag.lower().replace('_','-'),
                                              'version':version,'main':'out/main/index.js'}),'utf8')
    print(tag,version)

if __name__=='__main__':
    retired = retired_games()
    requested = set(sys.argv[1:])
    known = {game['id'] for game in json.loads((ROOT/'config/games.json').read_text('utf8'))}
    targets = [tag for tag in sys.argv[1:] if tag in known] if requested else [
        game['id'] for game in json.loads((ROOT/'config/games.json').read_text('utf8'))
    ]
    built = 0
    for tag in targets:
        if tag in retired:
            print('Skipping retired game:', tag)
            continue
        if not (ROOT.parent/(tag+'_Gamelauncher')/'resources/app.asar').is_file():
            print('Skipping uninstalled launcher:', tag)
            continue
        build(tag)
        built += 1
    if requested:
        for tag in sys.argv[1:]:
            if tag not in known:
                print('Skipping unknown game:', tag)
    elif built == 0:
        raise RuntimeError('No installed *_JP_Gamelauncher found next to YostarLauncher')

