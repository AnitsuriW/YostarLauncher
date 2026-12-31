from pathlib import Path
import json,hashlib,subprocess,types,os
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont
import fontTools.ttLib.woff2 as w
if not w.haveBrotli:
 def inflate(data):
  return subprocess.run(['node','-e',"process.stdout.write(require('zlib').brotliDecompressSync(require('fs').readFileSync(0),{maxOutputLength:128*1024*1024}))"],input=data,stdout=subprocess.PIPE,check=True).stdout
 w.haveBrotli=True
 w.brotli=types.SimpleNamespace(decompress=inflate)
root=Path.cwd()
base=root/'work/font-trial'
src=base/'site-fonts'
dest=base/'native'
assets=dest/'embedded'
assets.mkdir(exist_ok=True)
fonts={}
def inspect(path):
 f=TTFont(path,lazy=True,fontNumber=0)
 n=f['name']
 names=list(dict.fromkeys(n.getDebugName(i) for i in (16,1,4,6) if n.getDebugName(i)))
 info=dict(names=names,weight=f['OS/2'].usWeightClass,rights=f['OS/2'].fsType,license=(n.getDebugName(13) or '')[:250],count=len(f.getBestCmap() or {}))
 f.close()
 return info
def embed(path,weight):
 info=inspect(path)
 if info['rights'] & 0x202:raise ValueError('Restricted embedding')
 key=hashlib.sha256(path.read_bytes()+str(weight).encode()).hexdigest()
 for ext in ['.ttf','.otf']:
  file=assets/(key+ext)
  if file.exists():break
 else:
  f=TTFont(path,fontNumber=0)
  if 'fvar' in f:
   axes={a.axisTag:max(a.minValue,min(a.maxValue,weight if a.axisTag=='wght' else a.defaultValue)) for a in f['fvar'].axes}
   f=instantiateVariableFont(f,axes,inplace=True,updateFontNames=False)
   f['OS/2'].usWeightClass=weight
  f.flavor=None
  file=assets/(key+('.otf' if f.sfntVersion=='OTTO' else '.ttf'))
  f.save(file)
  f.close()
 fonts[file.name]=file
 return dict(file=file.name,name=info['names'][0])

def local(game,alias,weight=400):
 data=json.loads((src/(game+'_JP.json')).read_text('utf8'))
 entry=next((x for x in data['files'] if any(a.get('family')==alias for a in x['aliases'])),None)
 if not entry:raise RuntimeError('Missing website font: '+alias)
 path=src/entry['name']
 if hashlib.sha256(path.read_bytes()).hexdigest()!=path.stem:raise ValueError('Font checksum mismatch')
 return face(weight,embed(path,weight))
def face(weight,asset=None,system=None):
 return dict(weight=weight,sources=[asset] if asset else [],system=system,matched=True)
def roles(tab,title,date,**extra):
 items=[('tab',tab),('title',title),('date',date)]+list(extra.items())
 return {k:v for k,v in items if v is not None}
noto=face(400,embed(Path(os.environ['WINDIR'])/'Fonts/NotoSansJP-VF.ttf',400))
greco=local('MajSoul','GrecoStd-B')
yu=face(700,system='Yu Gothic')
report={
 'Arknights_JP':roles(local('Arknights','SourceHanSansJP-Bold'),local('Arknights','SourceHanSansJP-Medium'),local('Arknights','Bender')),
 'BlueArchive_JP':roles(None,noto,noto),
 'StellaSora_JP':roles(None,None,local('StellaSora','Outfit-Medium',500),action_en=local('StellaSora','gilE',800)),
 'MajSoul_JP':roles(greco,greco,local('MajSoul','Kswkaisho')),
 'AZUPRO_JP':roles(yu,yu,face(400,system='Yu Gothic'))
}
(dest/'map.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),'utf8')
(dest/'resources.txt').write_text(chr(10).join(fonts),'utf8')
