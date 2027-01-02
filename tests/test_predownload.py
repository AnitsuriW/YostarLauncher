import hashlib
import json
import subprocess
import tempfile
import unittest
from pathlib import Path
from urllib.parse import quote

ROOT = Path(__file__).resolve().parents[1]
PREDOWNLOAD_JS = ROOT / 'scripts' / 'runtime' / 'predownload.js'
INSTALL_JS = ROOT / 'scripts' / 'runtime' / 'install.js'


def run_node(script, env=None):
    proc = subprocess.run(
        ['node', '-e', script],
        cwd=str(ROOT),
        capture_output=True,
        text=True,
        encoding='utf-8',
        env=env,
        timeout=30,
    )
    if proc.returncode != 0:
        raise AssertionError(f'node exited {proc.returncode}\nstdout:\n{proc.stdout}\nstderr:\n{proc.stderr}')
    return proc.stdout.strip()


class PredownloadRuntimeTest(unittest.TestCase):
    def test_content_refresh_does_not_requery_game_versions(self):
        run_node("""
const assert=require('node:assert/strict'),fs=require('fs'),vm=require('vm');
const calls=[];
const Axios={get:async url=>{calls.push(url);return {code:200,data:{}};}};
vm.runInNewContext(fs.readFileSync('scripts/runtime/feed-main.js','utf8'),{
  Axios,process:{env:{YOSTAR_CONTENT_ONLY:'1',YOSTAR_PUBLIC_RESULT:'result'}},setTimeout:()=>{},
  require:name=>name==='fs'?{writeFileSync:()=>{},renameSync:()=>{}}:
    name==='electron'?{app:{exit:()=>{}}}:require('./scripts/runtime/predownload')
});
assert.equal(calls.length,3);
assert(!calls.includes('/api/launcher/game/config'));
""")

    def test_light_refresh_uses_two_routes_and_distinguishes_withdrawal(self):
        run_node("""
const assert=require('node:assert/strict'), fs=require('fs'), vm=require('vm');
const src=fs.readFileSync('scripts/runtime/feed-main.js','utf8');
const pre=require('./scripts/runtime/predownload');
async function poll(data){
  const calls=[];
  const result=await new Promise(resolve=>{
    const Axios={get:async(url,options)=>{
      assert.equal(url,'/api/launcher/game/config');
      calls.push(options.params?.version_type||0);
      if(options.params){
        if(data==='limited')throw {response:{status:429,headers:{'retry-after':'240'}}};
        return {code:200,data};
      }
      return {code:200,data:{game_latest_version:'1.6.4',game_latest_file_path:'final'}};
    }};
    vm.runInNewContext(src,{Axios,process:{env:{YOSTAR_VERSION_ONLY:'1',YOSTAR_PUBLIC_RESULT:'result'}},
      setTimeout:()=>{}, require:name=>name==='fs'?{writeFileSync:(_,body)=>resolve(JSON.parse(body)),renameSync:()=>{}}:
        name==='electron'?{app:{exit:()=>{}}}:pre});
  });
  assert.deepEqual(calls.sort(),[0,1]);
  assert.equal(result.game.game_latest_file_path,'final');
  return result;
}
(async()=>{
  assert.equal((await poll(null)).status.preload,'none');
  assert.equal((await poll({game_latest_version:'1.6.2',game_latest_file_path:'pre'})).status.preload,'none');
  assert.equal((await poll({game_latest_version:'1.7.0',game_latest_file_path:'pre'})).status.preload,'ok');
  for(const v of ['-1.0','1..2','1.7-beta','2147483648.0'])
    assert.equal((await poll({game_latest_version:v,game_latest_file_path:'x'})).status.preload,'invalid');
  const limited=await poll('limited');
  assert.equal(limited.status.preload,'unavailable');
  assert.equal(limited.retryAfter,240);
})().catch(err=>{console.error(err);process.exitCode=1});
""")

    def test_cache_directory_matches_official_format(self):
        version = '1.1.0'
        basis = 'prod/AZUPRO_JP/1.1.0'
        digest = hashlib.sha256(f'{version}\0{basis}'.encode('utf-8')).hexdigest()[:16]
        expected_leaf = f'v-{quote(version, safe="")[:60]}-{digest}'
        with tempfile.TemporaryDirectory() as tmp:
            out = run_node(
                f"""
                const pd = require({json.dumps(str(PREDOWNLOAD_JS))});
                const core = require({json.dumps(str(ROOT / 'scripts' / 'runtime' / 'download-core.js'))});
                const dir = pd.getCacheDirectory({json.dumps(tmp)}, {{version: {json.dumps(version)}, basis: {json.dumps(basis)}}});
                console.log(dir);
                """
            )
            # Match Node's path.resolve(), which preserves Windows 8.3 names in TEMP.
            self.assertEqual(Path(out), Path(tmp).absolute() / '.predownload' / expected_leaf / 'data')

    def test_parse_predownload_target_filtering(self):
        out = run_node(
            f"""
            const pd = require({json.dumps(str(PREDOWNLOAD_JS))});
            const cases = [
              pd.parsePredownloadTarget(null, '1.0.2', ''),
              pd.parsePredownloadTarget({{version_type: 0, game_latest_version: '1.1.0', game_latest_file_path: 'p'}}, '1.0.2', ''),
              pd.parsePredownloadTarget({{version_type: 1, is_online: false, game_latest_version: '1.1.0', game_latest_file_path: 'p'}}, '1.0.2', ''),
              pd.parsePredownloadTarget({{version_type: 1, is_preload: 0, game_latest_version: '1.1.0', game_latest_file_path: 'p'}}, '1.0.2', ''),
              pd.parsePredownloadTarget({{version_type: 1, game_latest_version: '1.0.2', game_latest_file_path: 'p'}}, '1.0.2', ''),
              pd.parsePredownloadTarget({{version_type: 1, is_online: 1, is_preload: true, game_latest_version: '1.1.0', game_latest_file_path: 'prod/1.1.0', size: '2MB', decompression_size: '3.5GB'}}, '1.0.2', 'https://azurpromilia.jp/news/1'),
              pd.parsePredownloadTarget({{version_type: 1, game_latest_version: '1.1.0', game_latest_file_path: 'prod/1.1.0'}}, '1.0.2', 'javascript:alert(1)'),
            ];
            console.log(JSON.stringify(cases));
            """
        )
        cases = json.loads(out)
        self.assertIsNone(cases[0])
        self.assertIsNone(cases[1])
        self.assertIsNone(cases[2])
        self.assertIsNone(cases[3])
        self.assertIsNone(cases[4])
        self.assertEqual(cases[5]['version'], '1.1.0')
        self.assertEqual(cases[5]['basis'], 'prod/1.1.0')
        self.assertEqual(cases[5]['size'], 2 * 1024 * 1024)
        self.assertEqual(cases[5]['decompression_size'], int(3.5 * (1024 ** 3)))
        self.assertEqual(cases[5]['description_url'], 'https://azurpromilia.jp/news/1')
        self.assertEqual(cases[6]['description_url'], '')

    def test_plan_and_download_resume_pause_limit_and_safety(self):
        with tempfile.TemporaryDirectory() as tmp:
            out = run_node(
                f"""
                const fs = require('fs');
                const path = require('path');
                const crypto = require('crypto');
                const {{Readable}} = require('stream');
                const pd = require({json.dumps(str(PREDOWNLOAD_JS))});
                const core = require({json.dumps(str(ROOT / 'scripts' / 'runtime' / 'download-core.js'))});

                function hashOf(buf) {{
                  // Simple deterministic test hash injected via api.hash
                  return String(BigInt('0x' + crypto.createHash('sha256').update(buf).digest('hex').slice(0, 12)));
                }}

                (async () => {{
                  const root = path.join({json.dumps(tmp)}, 'game');
                  fs.mkdirSync(root, {{recursive: true}});
                  fs.writeFileSync(path.join(root, 'game-launcher-config.json'), JSON.stringify({{
                    tag: 'AZUPRO_JP', name: 'AzurPromiliaJP.exe', params: [], version: '1.0.2'
                  }}));

                  const exeData = Buffer.from('EXE-UNCHANGED');
                  const pakData = Buffer.from('0123456789'.repeat(20)); // 200 bytes
                  const extraData = Buffer.from('EXTRA-FILE-PAYLOAD');
                  fs.writeFileSync(path.join(root, 'AzurPromiliaJP.exe'), exeData);

                  const target = {{version: '1.1.0', basis: 'prod/1.1.0'}};
                  const cacheDir = pd.getCacheDirectory(root, target);
                  fs.mkdirSync(path.join(cacheDir, 'data'), {{recursive: true}});
                  // Pre-populate 50 bytes partial cache for resume
                  fs.writeFileSync(path.join(cacheDir, 'data', 'patch.pak.tmp'), pakData.subarray(0, 50));

                  const files = {{
                    'AzurPromiliaJP.exe': exeData,
                    'data/patch.pak': pakData,
                    'data/extra.bin': extraData,
                  }};
                  const manifest = {{
                    source: '/v110',
                    file: Object.entries(files).map(([p, b]) => ({{path: p, size: String(b.length), hash: hashOf(b)}}))
                  }};
                  fs.writeFileSync(path.join(path.dirname(cacheDir), 'meta.json'), JSON.stringify({{
                    id: 'AZUPRO_JP',
                    version: target.version,
                    basis: target.basis,
                    manifestHash: core.computeManifestHash(manifest.file)
                  }}));
                  const apiBase = {{
                    game: async () => ({{game_latest_version: '1.0.2', game_lowest_version: '1.0.0'}}),
                    preload: async () => ({{version_type: 1, game_latest_version: '1.1.0', game_latest_file_path: 'prod/1.1.0'}}),
                    manifestUrl: async () => 'https://example.invalid/manifest.json',
                    manifest: async () => manifest,
                    domains: async () => ({{primary_cdn: 'https://cdn.example.invalid'}}),
                    hash: async file => hashOf(fs.readFileSync(file)),
                  }};

                  // 1. Plan mode
                  const planJob = path.join({json.dumps(tmp)}, 'plan.json');
                  const planOut = path.join({json.dumps(tmp)}, 'plan.out.json');
                  fs.writeFileSync(planJob, JSON.stringify({{mode: 'plan', id: 'AZUPRO_JP', folder: root, parent: process.pid}}));
                  await pd(planJob, planOut, apiBase);
                  const legacy = JSON.parse(fs.readFileSync(planOut, 'utf8'));
                  if (legacy.requiredSpace!==218) throw Error('unproven partial must not resume');
                  const metaFile = path.join(path.dirname(cacheDir), 'meta.json');
                  const meta = JSON.parse(fs.readFileSync(metaFile, 'utf8'));
                  meta.trustedPartials = {{'data/patch.pak':meta.manifestHash}};
                  fs.writeFileSync(metaFile, JSON.stringify(meta));
                  await pd(planJob, planOut, apiBase);
                  const plan = JSON.parse(fs.readFileSync(planOut, 'utf8'));

                  // 2. Reject path traversal
                  let traversalBlocked = false;
                  try {{ pd.validateManifest({{source: '/x', file: [{{path: '../evil.exe', size: '1', hash: '1'}}]}}); }}
                  catch (_) {{ traversalBlocked = true; }}
                  let predownloadDirBlocked = false;
                  try {{ pd.validateManifest({{source: '/x', file: [{{path: '.predownload/x', size: '1', hash: '1'}}]}}); }}
                  catch (_) {{ predownloadDirBlocked = true; }}

                  // 3. Download mode with Range resume + dynamic limit file
                  const rangeHeaders = [];
                  const dlJob = path.join({json.dumps(tmp)}, 'dl.json');
                  const dlOut = path.join({json.dumps(tmp)}, 'dl.out.json');
                  fs.writeFileSync(dlJob + '.limit', '1024');
                  fs.writeFileSync(dlJob, JSON.stringify({{mode: 'download', id: 'AZUPRO_JP', folder: root, parent: process.pid, speedLimitKb: 512}}));
                  await pd(dlJob, dlOut, {{
                    ...apiBase,
                    requestFn: async (url, start) => {{
                      rangeHeaders.push({{url, start}});
                      const key = url.split('/v110/')[1];
                      const buf = files[key];
                      const slice = buf.subarray(start);
                      const headers = start ? {{'content-range': `bytes ${{start}}-${{buf.length - 1}}/${{buf.length}}`}} : {{}};
                      const stream = Readable.from([slice]);
                      return {{
                        statusCode: start ? 206 : 200,
                        headers,
                        destroy() {{ stream.destroy(); }},
                        [Symbol.asyncIterator]: () => stream[Symbol.asyncIterator]()
                      }};
                    }}
                  }});
                  const dl = JSON.parse(fs.readFileSync(dlOut, 'utf8'));
                  if (dl.state !== 'done') throw new Error('download failed: ' + JSON.stringify(dl));

                  // 4. Pause signal test
                  fs.unlinkSync(path.join(cacheDir, 'data', 'extra.bin.tmp'));
                  const pauseJob2 = path.join({json.dumps(tmp)}, 'pause2.json');
                  const pauseOut2 = path.join({json.dumps(tmp)}, 'pause2.out.json');
                  fs.writeFileSync(pauseJob2, JSON.stringify({{mode: 'download', id: 'AZUPRO_JP', folder: root, parent: process.pid}}));
                  await pd(pauseJob2, pauseOut2, {{
                    ...apiBase,
                    requestFn: async (url, start, signal) => {{
                      fs.writeFileSync(pauseJob2 + '.pause', '1');
                      async function* slow() {{
                        await new Promise((resolve, reject) => {{
                          const t = setTimeout(resolve, 600);
                          signal.addEventListener('abort', () => {{ clearTimeout(t); reject(Error('paused')); }}, {{once: true}});
                        }});
                        yield Buffer.from('x');
                      }}
                      return {{statusCode: 200, headers: {{}}, destroy() {{}}, [Symbol.asyncIterator]: slow}};
                    }}
                  }});
                  const paused = JSON.parse(fs.readFileSync(pauseOut2, 'utf8'));

                  console.log(JSON.stringify({{
                    plan,
                    traversalBlocked,
                    predownloadDirBlocked,
                    dl,
                    rangeHeaders,
                    pausedState: paused.state,
                    gamePatchExists: fs.existsSync(path.join(root, 'data', 'patch.pak')),
                    cachedPatchSize: fs.statSync(path.join(cacheDir, 'data', 'patch.pak.tmp')).size
                  }}));
                }})();
                """
            )
            data = json.loads(out)
            self.assertEqual(data['plan']['state'], 'plan')
            self.assertEqual(data['plan']['downloadSize'], 200 + 18)
            self.assertEqual(data['plan']['requiredSpace'], 150 + 18)
            self.assertEqual(data['plan']['cachedBytes'], 50)
            self.assertEqual(data['plan']['remainingDownloadSize'], 168)
            self.assertFalse(data['plan']['noDownloadRequired'])
            self.assertFalse(data['plan']['complete'])
            self.assertTrue(data['traversalBlocked'])
            self.assertTrue(data['predownloadDirBlocked'])
            self.assertEqual(data['dl']['state'], 'done')
            self.assertFalse(data['gamePatchExists'])
            self.assertEqual(data['cachedPatchSize'], 200)
            patch_req = next(r for r in data['rangeHeaders'] if r['url'].endswith('/data/patch.pak'))
            self.assertEqual(patch_req['start'], 50)
            self.assertEqual(data['pausedState'], 'paused')

    def test_install_reuses_predownload_cache_and_cleans_obsolete(self):
        with tempfile.TemporaryDirectory() as tmp:
            out = run_node(
                f"""
                const fs = require('fs');
                const path = require('path');
                const crypto = require('crypto');
                const pd = require({json.dumps(str(PREDOWNLOAD_JS))});
                const core = require({json.dumps(str(ROOT / 'scripts' / 'runtime' / 'download-core.js'))});
                const install = require({json.dumps(str(INSTALL_JS))});

                function hashOf(buf) {{
                  return String(BigInt('0x' + crypto.createHash('sha256').update(buf).digest('hex').slice(0, 12)));
                }}

                (async () => {{
                  const root = path.join({json.dumps(tmp)}, 'game');
                  fs.mkdirSync(root, {{recursive: true}});
                  fs.writeFileSync(path.join(root, 'game-launcher-config.json'), JSON.stringify({{
                    tag: 'AZUPRO_JP', name: 'AzurPromiliaJP.exe', params: [], version: '1.0.2'
                  }}));

                  const exeBuf = Buffer.from('NEW-EXE-1.1.0');
                  const pakBuf = Buffer.from('NEW-PAK-1.1.0');
                  const oldTarget = {{version: '1.0.9', basis: 'prod/1.0.9'}};
                  const newTarget = {{version: '1.1.0', basis: 'prod/1.1.0'}};
                  const futureTarget = {{version: '1.2.0', basis: 'prod/1.2.0'}};

                  const oldCache = pd.getCacheDirectory(root, oldTarget);
                  const newCache = pd.getCacheDirectory(root, newTarget);
                  const futureCache = pd.getCacheDirectory(root, futureTarget);
                  const unknownTarget = {{version: '1.0.8', basis: 'prod/1.0.8'}};
                  const unknownCache = pd.getCacheDirectory(root, unknownTarget);
                  fs.mkdirSync(path.join(newCache, 'data'), {{recursive: true}});
                  fs.mkdirSync(oldCache, {{recursive: true}});
                  fs.mkdirSync(futureCache, {{recursive: true}});
                  fs.mkdirSync(unknownCache, {{recursive: true}});
                  fs.writeFileSync(path.join(newCache, 'AzurPromiliaJP.exe.tmp'), exeBuf);
                  fs.writeFileSync(path.join(newCache, 'data', 'big.pak.tmp'), pakBuf);
                  fs.writeFileSync(path.join(oldCache, 'obsolete.tmp'), 'old');
                  fs.writeFileSync(path.join(futureCache, 'keep.tmp'), 'future');
                  fs.writeFileSync(path.join(unknownCache, 'unknown.tmp'), 'unowned');
                  // Only individually registered files are eligible for cleanup.
                  fs.writeFileSync(path.join(path.dirname(oldCache), 'meta.json'), JSON.stringify({{id: 'AZUPRO_JP', ...oldTarget,
                    manifestHash:'old', trustedPartials:{{'obsolete':'old'}}}}));
                  fs.writeFileSync(path.join(path.dirname(newCache), 'meta.json'), JSON.stringify({{id: 'AZUPRO_JP', ...newTarget,
                    manifestHash:'new', trustedPartials:{{'AzurPromiliaJP.exe':'new','data/big.pak':'new'}}}}));

                  const jobFile = path.join({json.dumps(tmp)}, 'install.json');
                  const outFile = path.join({json.dumps(tmp)}, 'install.out.json');
                  fs.writeFileSync(jobFile, JSON.stringify({{
                    id: 'AZUPRO_JP', exe: 'AzurPromiliaJP.exe', args: [], folder: root, parent: process.pid
                  }}));

                  await install(jobFile, outFile, {{
                    game: async () => ({{
                      game_latest_version: '1.1.0',
                      game_latest_file_path: 'prod/1.1.0',
                      game_start_exe_name: 'AzurPromiliaJP.exe',
                      game_start_params: []
                    }}),
                    manifestUrl: async () => 'https://example.invalid/manifest.json',
                    manifest: async () => ({{
                      source: '/v110',
                      file: [
                        {{path: 'AzurPromiliaJP.exe', size: String(exeBuf.length), hash: hashOf(exeBuf)}},
                        {{path: 'data/big.pak', size: String(pakBuf.length), hash: hashOf(pakBuf)}}
                      ]
                    }}),
                    domains: async () => {{throw Error('unexpected node lookup');}},
                    hash: async file => hashOf(fs.readFileSync(file)),
                    writeManifest: (file, v, b, name, files) => fs.writeFileSync(file, JSON.stringify({{version: v, basis: b, name, files}})),
                    writeConfig: (file, data) => fs.writeFileSync(file, JSON.stringify(data)),
                  }});

                  const res = JSON.parse(fs.readFileSync(outFile, 'utf8'));
                  console.log(JSON.stringify({{
                    res,
                    exeContent: fs.readFileSync(path.join(root, 'AzurPromiliaJP.exe'), 'utf8'),
                    pakContent: fs.readFileSync(path.join(root, 'data', 'big.pak'), 'utf8'),
                    oldCacheExists: fs.existsSync(path.dirname(oldCache)),
                    newCacheExists: fs.existsSync(path.dirname(newCache)),
                    futureCacheExists: fs.existsSync(path.dirname(futureCache)),
                    unknownCacheExists: fs.existsSync(path.dirname(unknownCache)),
                  }}));
                }})();
                """
            )
            data = json.loads(out)
            self.assertEqual(data['res']['state'], 'done')
            self.assertEqual(data['res']['version'], '1.1.0')
            self.assertEqual(data['exeContent'], 'NEW-EXE-1.1.0')
            self.assertEqual(data['pakContent'], 'NEW-PAK-1.1.0')
            self.assertFalse(data['oldCacheExists'])
            self.assertFalse(data['newCacheExists'])
            self.assertTrue(data['futureCacheExists'])
            self.assertTrue(data['unknownCacheExists'])


if __name__ == '__main__':
    unittest.main()
