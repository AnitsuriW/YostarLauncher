"""Prepare windowless public-content copies locally, leaving all publisher installs intact."""
from pathlib import Path
import hashlib
import json
import os
import posixpath
import re
import shutil
import sys
import time
_script_dir = str(Path(__file__).resolve().parent)
if _script_dir not in sys.path:
    sys.path.insert(0, _script_dir)
from seed import Package, ROOT, retired_games

PROVIDER_SCHEMA = 4
FORBIDDEN = ('log.aliyuncs.com','/api/open/api/config','/api/launcher/advanced/config',
             'reportDeviceInfo','startThreads()', 'putLogs(', 'createWorkerLogReporter')
SCRIPT_FILES = ('scripts/runtime/prepare.py', 'scripts/runtime/feed-main.js', 'scripts/runtime/download-core.js', 'scripts/runtime/install.js', 'scripts/runtime/predownload.js')

def script_fingerprint(root=None):
    base = Path(root) if root is not None else ROOT
    h = hashlib.sha256()
    for rel in SCRIPT_FILES:
        h.update(rel.encode('utf-8'))
        h.update(b'\x00')
        h.update((base / rel).read_bytes())
        h.update(b'\x00')
    return h.hexdigest()

def pkg_has_file(pkg, rel_path):
    node = {'files': pkg.files}
    for piece in rel_path.split('/'):
        files = node.get('files') if isinstance(node, dict) else None
        if not isinstance(files, dict) or piece not in files:
            return False
        node = files[piece]
    return isinstance(node, dict) and 'offset' in node

def collect_local_chunks(pkg, entry_code, tag):
    pattern = re.compile(r"""(?<!\.)\brequire\(\s*['"](\.[^'"]+)['"]\s*\)""")
    queue = [('', entry_code)]
    chunks = {}
    while queue:
        base_dir, src = queue.pop(0)
        for match in pattern.finditer(src):
            spec = match.group(1)
            rel = posixpath.normpath(posixpath.join(base_dir, spec))
            if rel.startswith('..') or rel.startswith('/') or rel in ('.', ''):
                raise RuntimeError(f'Unsafe relative require {spec} in {tag}')
            candidates = [rel] if rel.endswith('.js') else [rel + '.js', rel]
            cand = next((c for c in candidates if pkg_has_file(pkg, 'out/main/' + c)), None)
            if cand is None:
                raise RuntimeError(f'Missing local chunk {spec} in {tag}')
            if cand in chunks:
                continue
            raw = pkg.read('out/main/' + cand)
            text = raw.decode('utf-8')
            if 'new node_worker_threads.Worker(' in text or 'new worker_threads.Worker(' in text:
                raise RuntimeError(f'Unexpected background worker in chunk {cand}: {tag}')
            if any(item in text for item in FORBIDDEN):
                raise RuntimeError(f'Unexpected telemetry code in chunk {cand}: {tag}')
            chunks[cand] = raw
            queue.append((posixpath.dirname(cand), text))
    return chunks

def replace_provider(source, target):
    # Short-lived Windows scanner handles can block both activation and rollback.
    for attempt in range(4):
        try:
            return source.replace(target)
        except OSError as error:
            if attempt == 3 or getattr(error, 'winerror', None) not in (5, 32, 33):
                raise
            time.sleep(0.05 * (2 ** attempt))

def link(source, target):
    if target.exists() and os.path.samefile(source,target):
        return
    temp = target.with_suffix(target.suffix+'.new')
    if temp.exists(): temp.unlink()
    try: os.link(source,temp)
    except OSError: shutil.copyfile(source,temp)
    replace_provider(temp, target)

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
    # Both setup.ps1 and the desktop can prepare the same provider.
    dest = ROOT/'providers'/tag
    dest.mkdir(parents=True, exist_ok=True)
    with (dest/'.prepare.lock').open('a+b') as lock:
        if os.name == 'nt':
            import msvcrt
            lock.seek(0)
            msvcrt.locking(lock.fileno(), msvcrt.LK_LOCK, 1)
        else:
            import fcntl
            fcntl.flock(lock, fcntl.LOCK_EX)
        _build(tag, dest)

def _build(tag, dest):
    original = ROOT.parent/(tag+'_Gamelauncher')/'resources/app.asar'
    pkg = Package(original)
    try:
        version = json.loads(pkg.read('package.json'))['version']
        runtime = ROOT/'runtime'
        app = dest/'resources/app'
        main = app/'out/main'
        main_old = main.parent / 'main.old'
        package = app/'package.json'
        pkg_tmp = app/'package.json.new'
        backup_dir = main.parent / 'main.rollback'
        # The pending package stays present until both halves of the swap are ready.
        if backup_dir.exists():
            if pkg_tmp.exists() or not main.exists():
                if main.exists():
                    shutil.rmtree(main)
                replace_provider(backup_dir, main)
            else:
                shutil.rmtree(backup_dir)
        pkg_tmp.unlink(missing_ok=True)
        # Recover an interrupted previous swap BEFORE creating an empty main directory.
        if main_old.exists() and not main.exists():
            replace_provider(main_old, main)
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
        if any(item in code for item in FORBIDDEN):
            raise RuntimeError('Unexpected telemetry code in display module: '+tag)
        dependency = 'module.paths.unshift('+json.dumps(str(original/'node_modules'))+');\n'
        chunks = collect_local_chunks(pkg, code, tag)
        main_new = main.parent / 'main.new'
        if main_new.exists(): shutil.rmtree(main_new)
        main_new.mkdir(parents=True, exist_ok=True)
        for rel, raw in chunks.items():
            target = main_new / rel
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_text(dependency + raw.decode('utf-8'), 'utf8')
        tail = (ROOT/'scripts/runtime/feed-main.js').read_text('utf8')
        writer = metadata_writer(pkg,code)
        shutil.copyfile(ROOT/'scripts/runtime/download-core.js',main_new/'download-core.js')
        shutil.copyfile(ROOT/'scripts/runtime/install.js',main_new/'install.js')
        shutil.copyfile(ROOT/'scripts/runtime/predownload.js',main_new/'predownload.js')
        (main_new/'display.js').write_text(dependency+code+'\n'+writer+'\n'+tail,'utf8')
        (main_new/'index.js').write_text("""const {app,dialog}=require('electron')
const fs=require('fs')
const out=process.env.YOSTAR_PUBLIC_RESULT
function stop(e) {
  try { if(out) fs.writeFileSync(out,JSON.stringify({status:{startup:e.code||e.name||'error'}})) } catch (_) {}
  app.exit(1)
}
process.on('uncaughtException',stop)
process.on('unhandledRejection',stop)
app.whenReady().then(()=>require('./display.js')).catch(stop)
""",'utf8')
        for req in ('download-core.js', 'install.js', 'predownload.js', 'display.js', 'index.js'):
            if not (main_new / req).is_file():
                raise RuntimeError('Prepared provider missing required file: ' + req)
        stat = original.stat()
        pkg_payload = json.dumps({
            'name': 'yostar-content-' + tag.lower().replace('_', '-'),
            'version': version,
            'main': 'out/main/index.js',
            'yostarProvider': {
                'schema': PROVIDER_SCHEMA,
                'sourceSize': stat.st_size,
                'sourceMtime': int(stat.st_mtime),
                'scriptHash': script_fingerprint(ROOT),
                'chunks': sorted(chunks),
            },
        })
        pkg_tmp.write_text(pkg_payload, 'utf8')
        replace_provider(main, backup_dir)
        try:
            replace_provider(main_new, main)
            replace_provider(pkg_tmp, package)
        except Exception:
            if main.exists():
                replace_provider(main, main_new)
            replace_provider(backup_dir, main)
            pkg_tmp.unlink(missing_ok=True)
            raise
        shutil.rmtree(backup_dir, ignore_errors=True)
        if main_old.exists():
            shutil.rmtree(main_old, ignore_errors=True)
        print(tag,version)
    finally:
        pkg.stream.close()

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

