import hashlib
import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT/'assets'
sys.path.insert(0, str(ROOT/'scripts'/'logos'))
import logo_sources as sources
from logo_match import classify, cv, np, read

class Logos(unittest.TestCase):
    def test_azupro_uses_local_launcher_only(self):
        import shutil
        game=dict(id='AZUPRO_JP',site='https://azurpromilia.jp/')
        folder=ASSETS/game['id']
        with tempfile.TemporaryDirectory(dir=ROOT) as tmp,patch.object(sources,'ROOT',Path(tmp)),patch.object(sources,'build_opener') as network,patch.object(sources,'rendered') as browser:
            local=Path(tmp)/'assets'/game['id']
            local.mkdir(parents=True)
            for name in ('default.png','logo-source.json'):
                shutil.copy2(folder/name,local/name)
            self.assertTrue(sources.collect(game,inspect=True))
            network.assert_not_called()
            browser.assert_not_called()
            np.testing.assert_array_equal(read(local/'logo.png'),read(folder/'logo.png'))

    def test_absolute_cdn_address_is_never_prefixed(self):
        site='https://azurpromilia.jp/'
        base='https://webusstatic.yo-star.com/project/assets/main.js'
        image='https://webusstatic.yo-star.com/project/assets/LOGO-BqQN6RFS.png'
        for link in (image,image[6:],'/project/assets/LOGO-BqQN6RFS.png'):
            self.assertEqual(sources.asset_urls(base,site,link),{image})
        self.assertFalse(sources.asset_urls(base,site,base+'/https:/webusstatic.yo-star.com/logo.png'))
        self.assertIn(image,sources.asset_urls(base,site,'LOGO-BqQN6RFS.png'))

    def test_bundled_backgrounds(self):
        for folder in ASSETS.glob('*_JP'):
            ref = read(folder/'logo.png')
            self.assertEqual(ref.shape[2],4)
            self.assertEqual(ref[:,:,3].min(),0)
            for path in [folder/'default.png', *folder.glob('cover.*')]:
                with self.subTest(path=path):
                    right = (folder.name=='MajSoul_JP' and path.name=='default.png') or (
                        folder.name=='Arknights_JP' and path.name=='cover.png')
                    self.assertEqual(classify(ref,read(path)),'absent' if right else 'present')

    def test_position_and_scale(self):
        for folder in ASSETS.glob('*_JP'):
            ref=read(folder/'logo.png')
            for x in (22,820):
                bg=np.full((734,1280,3),96,np.uint8)
                scale=min(185/ref.shape[1],100/ref.shape[0])
                logo=cv.resize(ref,None,fx=scale,fy=scale,interpolation=cv.INTER_AREA)
                h,w=logo.shape[:2]
                alpha=logo[:,:,3:]/255
                bg[50:50+h,x:x+w]=logo[:,:,:3]*alpha+96*(1-alpha)
                with self.subTest(game=folder.name,x=x):
                    self.assertEqual(classify(ref,bg),'present' if x<400 else 'absent')
        self.assertEqual(classify(ref,None),'uncertain')

    def test_candidate_filter(self):
        for folder in ASSETS.glob('*_JP'):
            ref=read(folder/'logo.png')
            big=cv.resize(ref,None,fx=3,fy=3)
            self.assertIsNotNone(sources.candidate(cv.imencode('.png',big)[1].tobytes(),ref),folder.name)
            big[:,:,3]=255
            self.assertIsNone(sources.candidate(cv.imencode('.png',big)[1].tobytes(),ref))

    def test_discovery_and_selection(self):
        from io import BytesIO
        ref=read(ASSETS/'MajSoul_JP/logo.png')
        site='https://mahjongsoul.com/'
        def response(request,timeout):
            url=request.full_url
            if url.endswith('.png'):
                scale=4 if 'large' in url else 2
                data=cv.imencode('.png',cv.resize(ref,None,fx=scale,fy=scale))[1].tobytes()
            else:
                data=b'<img src="/logo-small.png"><img src="/logo-large.png"><img src="https://invalid.example/logo.png">'
            stream=BytesIO(data)
            stream.url=url
            return stream
        with tempfile.TemporaryDirectory(dir=ROOT) as tmp,patch.object(sources,'OUT',Path(tmp)),patch.object(sources,'build_opener') as opener:
            opener.return_value.open.side_effect=response
            self.assertTrue(sources.collect(dict(id='MajSoul_JP',site=site,news=site)))
            info=json.loads((Path(tmp)/'MajSoul_JP.json').read_text())
            self.assertEqual(info['url'],site+'logo-large.png')
            self.assertEqual(info['sha256'],hashlib.sha256((Path(tmp)/'MajSoul_JP.png').read_bytes()).hexdigest())
            self.assertTrue(all(call.args[0].full_url.startswith((site,"https://webusstatic.yo-star.com/")) for call in opener.return_value.open.call_args_list))

if __name__=='__main__':
    unittest.main()
