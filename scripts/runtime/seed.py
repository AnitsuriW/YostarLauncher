"""Import public launcher artwork, links and news from the installed official launchers."""
import base64
from datetime import datetime, timezone
import io
import json
import os
from pathlib import Path
import re
import struct

ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT / 'assets'
ASSETS.mkdir(exist_ok=True)

class Package:
    def __init__(self, path):
        self.stream = path.open('rb')
        _, size, _, length = struct.unpack('<IIII', self.stream.read(16))
        self.base = 8 + size
        self.files = json.loads(self.stream.read(length))['files']

    def read(self, name):
        node = {'files': self.files}
        for piece in name.split('/'):
            node = node['files'][piece]
        self.stream.seek(self.base + int(node['offset']))
        return self.stream.read(node['size'])

def public_responses(folder):
    found = {}
    for path in folder.iterdir():
        if not path.is_file() or not path.name.startswith(('data_', 'f_')):
            continue
        raw = path.read_bytes()
        for match in re.finditer(rb'\{\s*"(?:code|data|msg|message)"\s*:', raw):
            try:
                obj, _ = json.JSONDecoder().raw_decode(
                    raw[match.start():match.start()+250000].decode('utf8', 'replace'))
            except ValueError:
                continue
            data = obj.get('data')
            if not isinstance(data, dict):
                continue
            for name, field in [('base','launcher_background_img'), ('news','operations_banner_list'),
                                ('social','social_media_resource_list'), ('game','game_latest_version')]:
                if field in data:
                    found[name] = data
    return found

def export_banner(folder, url, target):
    from PIL import Image
    index = (folder/'data_1').read_bytes()
    pos = index.find(url.encode())
    if pos < 0:
        return False
    # Chromium blockfile cache: stream 1 points to the external image file.
    address, = struct.unpack_from('<I', index, pos - pos % 256 + 60)
    if address >> 28 != 8:
        return False
    path = folder / ('f_%06x' % (address & 0x0fffffff))
    if not path.is_file():
        return False
    with Image.open(path) as im:
        im.verify()
    target.write_bytes(path.read_bytes())
    return True

def export_buttons(package, dest):
    assets = package.files['out']['files']['renderer']['files']['assets']['files']
    for name in assets:
        match = re.fullmatch(r'btn_start(_h)?-[\da-f]+\.png', name)
        if match:
            target = 'start-hover.png' if match[1] else 'start.png'
            (dest/target).write_bytes(package.read('out/renderer/assets/'+name))
    if not (dest/'start.png').is_file():
        raise FileNotFoundError('Missing original start button for '+dest.name)

def export_game(tag):
    from PIL import Image
    package = Package(ROOT.parent/(tag+'_Gamelauncher')/'resources/app.asar')
    profile = Path(os.environ['APPDATA'])/(tag+'_Gamelauncher')
    cache = profile/'Cache/Cache_Data'
    data = public_responses(cache)
    dest = ASSETS/tag
    dest.mkdir(exist_ok=True)
    export_buttons(package, dest)
    Image.open(io.BytesIO(package.read('resources/build.ico'))).save(dest/'icon.png')
    assets = package.files['out']['files']['renderer']['files']['assets']['files']
    for name in assets:
        if name.startswith('bg-') and name.endswith('.png'):
            raw = package.read('out/renderer/assets/'+name)
            if Image.open(io.BytesIO(raw)).size == (1280,734):
                (dest/'default.png').write_bytes(raw)
    base = data.get('base', {})
    seed = {'base':{'launcher_background_img':base.get('launcher_background_img','')},
            'game':{'game_latest_version':data.get('game',{}).get('game_latest_version','')}}
    crc = str(base.get('launcher_background_img_crc64',''))
    for blob in (profile/'IndexedDB/file__0.indexeddb.blob').rglob('*'):
        if not blob.is_file() or blob.stat().st_size > 25000000:
            continue
        raw = blob.read_bytes()
        if not crc or crc.encode() not in raw[:90]:
            continue
        match = re.search(rb'data:image/(png|jpeg);base64,([A-Za-z0-9+/=]+)',raw)
        if match:
            image = base64.b64decode(match[2])
            Image.open(io.BytesIO(image)).verify()
            name = 'cover.'+match[1].decode()
            (dest/name).write_bytes(image)
            seed['cover'] = name
            break
    news = data.get('news',{})
    seed['news'] = {key:news[key] for key in ('operations_resource_open','banner_loop','time_interval') if key in news}
    banners = []
    for i, item in enumerate(news.get('operations_banner_list',[])):
        banner = {k:item.get(k,'') for k in ('banner_img','jump_url')}
        name = 'banner-%d.png' % i
        if export_banner(cache,banner['banner_img'],dest/name):
            banner['local'] = name
        banners.append(banner)
    seed['news']['operations_banner_list'] = banners
    tabs = []
    for tab in (news.get('news_list') or {}).get('data',{}).get('news',[]):
        rows = [{k:r.get(k,'') for k in ('title','publishTime','link')} for r in tab['rows']]
        if tag == 'AZUPRO_JP':
            for row, article in zip(rows, tab['rows']):
                images = article.get('thumbnail') or []
                row['thumbnail'] = next((v for v in (images if isinstance(images,list) else [images])
                                         if isinstance(v,str) and v.strip()), None)
        tabs.append({'typeLabel':tab['typeLabel'],'rows':rows})
    seed['news']['news_list'] = {'code':0,'data':{'news':tabs}}
    social = data.get('social',{})
    seed['social'] = {'social_media_resource_open':social.get('social_media_resource_open',True),
                      'social_media_resource_list':[{k:r.get(k,'') for k in ('social_media_channel','jump_url')}
                                                    for r in social.get('social_media_resource_list',[])]}
    (dest/'seed.json').write_text(json.dumps(seed,ensure_ascii=False,indent=2),encoding='utf8')
    print(tag,seed.get('cover','default'),len(tabs),'tabs',len(banners),'banners')

def retired_games(root=ROOT, now=None):
    retired = set()
    now_utc = now or datetime.now(timezone.utc)
    settings_file = root / 'data' / 'settings.json'
    if settings_file.is_file():
        try:
            settings = json.loads(settings_file.read_text(encoding='utf8'))
            for gid in (settings.get('retiredGames') or []):
                if isinstance(gid, str) and gid.strip():
                    retired.add(gid.strip())
        except Exception:
            pass
    rules = {}
    for cfg in (root / 'config' / 'sunset.json', root / 'data' / 'sunset.json'):
        if not cfg.is_file():
            continue
        try:
            data = json.loads(cfg.read_text(encoding='utf8'))
            if isinstance(data, dict):
                for gid, rule in data.items():
                    if isinstance(gid, str) and isinstance(rule, dict):
                        val = rule.get('retireAt')
                        if val or gid not in rules:
                            rules[gid] = val
        except Exception:
            pass
    for gid, val in rules.items():
        if not isinstance(val, str) or not val.strip():
            continue
        try:
            dt = datetime.fromisoformat(val.strip().replace('Z', '+00:00'))
            if dt.tzinfo is None:
                dt = dt.replace(tzinfo=timezone.utc)
            if dt.astimezone(timezone.utc) <= now_utc:
                retired.add(gid)
        except ValueError:
            pass
    return retired

if __name__ == '__main__':
    retired = retired_games()
    for game in json.loads((ROOT/'config/games.json').read_text(encoding='utf8')):
        tag = game['id']
        if tag in retired:
            print('Skipping retired game:', tag)
            continue
        if not (ROOT.parent/(tag+'_Gamelauncher')/'resources/app.asar').is_file():
            print('Skipping uninstalled launcher:', tag)
            continue
        export_game(tag)

