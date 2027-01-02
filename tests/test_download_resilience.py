import json
import subprocess
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
INSTALL_JS = ROOT / 'scripts' / 'runtime' / 'install.js'
PREDOWNLOAD_JS = ROOT / 'scripts' / 'runtime' / 'predownload.js'
CORE_JS = ROOT / 'scripts' / 'runtime' / 'download-core.js'


def run_node(script, env=None):
    proc = subprocess.run(
        ['node', '-e', script],
        capture_output=True,
        text=True,
        encoding='utf-8',
        env=env,
        timeout=30,
    )
    if proc.returncode != 0:
        raise AssertionError(f'node failed ({proc.returncode}):\nSTDOUT:\n{proc.stdout}\nSTDERR:\n{proc.stderr}')
    return proc.stdout


class DownloadResilienceTest(unittest.TestCase):
    def test_resumed_formal_download_reports_total_progress(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const core = require({json.dumps(str(CORE_JS))});
const install = require({json.dumps(str(INSTALL_JS))});

(async () => {{
  const base = {json.dumps(tmp)};
  const gameDir = path.join(base, 'game');
  const stageNew = path.join(gameDir, '.yostar-install', 'new');
  fs.mkdirSync(stageNew, {{recursive: true}});
  fs.writeFileSync(path.join(gameDir, '.yostar-install', 'owner.json'), JSON.stringify('AZUPRO_JP'));

  const dataA = Buffer.alloc(1000, 65);
  const dataB = Buffer.alloc(2000, 66);
  const dataC = Buffer.alloc(3000, 67);
  const hashFn = file => String(fs.readFileSync(file).reduce((a, b) => (a + b) >>> 0, 1));
  const hashBuf = buf => String(buf.reduce((a, b) => (a + b) >>> 0, 1));

  // Pre-populate: a.bin complete & verified, b.bin partial (700 bytes), c.bin missing.
  fs.writeFileSync(path.join(stageNew, 'a.bin'), dataA);
  fs.writeFileSync(path.join(stageNew, 'b.bin'), dataB.subarray(0, 700));
  const exeBuf = Buffer.from('exe');
  const manifestFiles = [
    {{path: 'a.bin', size: String(dataA.length), hash: hashBuf(dataA)}},
    {{path: 'b.bin', size: String(dataB.length), hash: hashBuf(dataB)}},
    {{path: 'c.bin', size: String(dataC.length), hash: hashBuf(dataC)}},
    {{path: 'Game.exe', size: String(exeBuf.length), hash: hashBuf(exeBuf)}}
  ];
  fs.writeFileSync(path.join(gameDir, '.yostar-install', 'target.json'), JSON.stringify({{
    id: 'AZUPRO_JP',
    version: '1.0.0',
    basis: 'v1',
    manifestHash: core.computeManifestHash(manifestFiles)
  }}));

  const jobFile = path.join(base, 'job.json');
  const outFile = path.join(base, 'out.json');
  fs.writeFileSync(jobFile, JSON.stringify({{
    id: 'AZUPRO_JP',
    exe: 'Game.exe',
    args: [],
    process: 'Game.exe',
    folder: gameDir,
    parent: process.pid
  }}));

  const payloads = {{
    '/res/a.bin': dataA,
    '/res/b.bin': dataB,
    '/res/c.bin': dataC,
    '/res/Game.exe': exeBuf
  }};
  const totalExpected = dataA.length + dataB.length + dataC.length + exeBuf.length;
  const initialExpected = dataA.length + 700;

  const reports = [];
  const origRename = fs.renameSync;
  fs.renameSync = function(src, dst) {{
    if (path.resolve(dst) === path.resolve(outFile)) {{
      const snap = JSON.parse(fs.readFileSync(src, 'utf8'));
      reports.push(snap);
    }}
    return origRename.call(this, src, dst);
  }};

  const api = {{
    game: async () => ({{
      game_latest_version: '1.0.0',
      game_latest_file_path: 'v1',
      game_start_exe_name: 'Game.exe',
      game_start_params: []
    }}),
    manifestUrl: async () => 'http://127.0.0.1/manifest.json',
    manifest: async () => ({{
      source: '/res',
      file: [
        {{path: 'a.bin', size: String(dataA.length), hash: hashBuf(dataA)}},
        {{path: 'b.bin', size: String(dataB.length), hash: hashBuf(dataB)}},
        {{path: 'c.bin', size: String(dataC.length), hash: hashBuf(dataC)}},
        {{path: 'Game.exe', size: String(exeBuf.length), hash: hashBuf(exeBuf)}}
      ]
    }}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local', back_up_cdn: 'http://cdn2.local'}}),
    hash: async file => hashFn(file),
    writeManifest: (file, v, b, id, files) => fs.writeFileSync(file, JSON.stringify({{name: id, version: v, basis: b, files}})),
    writeConfig: (file, cfg) => fs.writeFileSync(file, JSON.stringify(cfg)),
    requestFn: async (url, start) => {{
      const p = new URL(url).pathname;
      const buf = payloads[p];
      if (!buf) return {{statusCode: 404, headers: {{}}, destroy() {{}}, resume() {{}}}};
      const body = start ? buf.subarray(start) : buf;
      const statusCode = start ? 206 : 200;
      const headers = start ? {{'content-range': `bytes ${{start}}-${{buf.length - 1}}/${{buf.length}}`}} : {{}};
      const s = Readable.from([body]);
      s.statusCode = statusCode;
      s.headers = headers;
      return s;
    }},
    retryBackoffMs: [20, 40]
  }};

  await install(jobFile, outFile, api);
  const finalState = JSON.parse(fs.readFileSync(outFile, 'utf8'));
  const firstDl = reports.find(r => r.state === 'downloading');
  console.log(JSON.stringify({{finalState, firstDl, totalExpected, initialExpected}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['finalState']['state'], 'done')
            self.assertIsNotNone(data['firstDl'])
            self.assertEqual(data['firstDl']['total'], data['totalExpected'])
            self.assertEqual(data['firstDl']['received'], data['initialExpected'])
            expected_pct = int((data['initialExpected'] * 100) / data['totalExpected'])
            self.assertEqual(data['firstDl']['percent'], expected_pct)

    def test_progress_eperm_does_not_abort_download(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const install = require({json.dumps(str(INSTALL_JS))});

(async () => {{
  const base = {json.dumps(tmp)};
  const gameDir = path.join(base, 'game');
  const jobFile = path.join(base, 'job.json');
  const outFile = path.join(base, 'out.json');
  fs.writeFileSync(jobFile, JSON.stringify({{
    id: 'AZUPRO_JP',
    exe: 'Game.exe',
    args: [],
    process: 'Game.exe',
    folder: gameDir,
    parent: process.pid
  }}));

  const buf = Buffer.from('hello world');
  const hashBuf = b => String(b.reduce((a, x) => (a + x) >>> 0, 1));
  let blockedProgress = 0;
  const origRename = fs.renameSync;
  fs.renameSync = function(src, dst) {{
    if (String(src).includes('.progress.new')) {{
      blockedProgress++;
      const err = new Error('EPERM: operation not permitted');
      err.code = 'EPERM';
      throw err;
    }}
    return origRename.call(this, src, dst);
  }};

  const api = {{
    game: async () => ({{
      game_latest_version: '1.0.0',
      game_latest_file_path: 'v1',
      game_start_exe_name: 'Game.exe',
      game_start_params: []
    }}),
    manifestUrl: async () => 'http://127.0.0.1/manifest.json',
    manifest: async () => ({{
      source: '/res',
      file: [{{path: 'Game.exe', size: String(buf.length), hash: hashBuf(buf)}}]
    }}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async file => hashBuf(fs.readFileSync(file)),
    writeManifest: (file, v, b, id, files) => fs.writeFileSync(file, JSON.stringify({{name: id, version: v, basis: b, files}})),
    writeConfig: (file, cfg) => fs.writeFileSync(file, JSON.stringify(cfg)),
    requestFn: async () => {{
      const s = Readable.from([buf]);
      s.statusCode = 200;
      s.headers = {{}};
      return s;
    }}
  }};

  await install(jobFile, outFile, api);
  const finalState = JSON.parse(fs.readFileSync(outFile, 'utf8'));
  console.log(JSON.stringify({{finalState, blockedProgress}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['finalState']['state'], 'done')
            self.assertGreater(data['blockedProgress'], 0)
            self.assertIn("progress=EPERM", data['finalState']['progressWarning'])

    def test_failover_offline_recovery_and_catchup_in_queue(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const core = require({json.dumps(str(CORE_JS))});

(async () => {{
  const states = [];
  const attempts = [];
  let online = false;
  let corruptOnce = true;

  const tasks = [
    {{name: 'a.bin', target: path.join({json.dumps(tmp)}, 'a.bin'), size: 10}},
    {{name: 'b.bin', target: path.join({json.dumps(tmp)}, 'b.bin'), size: 10}}
  ];

  // Recover on the second probe, independent of retry jitter.
  let probes = 0;

  await core.runDownloadQueue({{
    tasks,
    hosts: ['http://cdn1.local', 'http://cdn2.local'],
    signal: new AbortController().signal,
    retryBackoffMs: [20, 40],
    offlineProbeDelaysMs: [40, 40],
    offlineBudgetMs: 5000,
    onStateChange: st => states.push(st),
    probeHost: async () => {{ online = ++probes >= 2; return online; }},
    downloadTask: async (task, host) => {{
      attempts.push({{name: task.name, host, online}});
      if (!online) {{
        const err = new Error('network');
        err.code = 'ECONNRESET';
        throw err;
      }}
      if (host.includes('cdn1') && task.name === 'a.bin' && attempts.filter(a => a.online && a.host.includes('cdn1')).length === 1) {{
        const err = new Error('network');
        err.httpStatus = 503;
        err.retryAfterMs = 20;
        throw err;
      }}
      fs.writeFileSync(task.target, Buffer.alloc(10, task.name === 'a.bin' ? 1 : 2));
    }},
    verifyTask: async task => {{
      if (task.name === 'b.bin' && corruptOnce) {{
        corruptOnce = false;
        return false;
      }}
      return fs.existsSync(task.target) && fs.statSync(task.target).size === 10;
    }}
  }});

  console.log(JSON.stringify({{states, attempts, aOk: fs.existsSync(tasks[0].target), bOk: fs.existsSync(tasks[1].target)}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertTrue(data['aOk'])
            self.assertTrue(data['bOk'])
            # Four failures shared by two files cool the primary before either exhausts its own block.
            self.assertEqual([a['host'] for a in data['attempts'][:5]], ['http://cdn1.local'] * 4 + ['http://cdn2.local'])
            self.assertIn('waiting', data['states'])
            self.assertIn('downloading', data['states'])

    def test_token_bucket_low_limit_large_chunk_and_unlimited_wake(self):
        script = f"""
const {{TokenBucketLimiter}} = require({json.dumps(str(PREDOWNLOAD_JS))});

(async () => {{
  // 1 KiB/s with a 64 KiB chunk should make progress and NOT hang.
  // We switch to unlimited (0) after 220ms and verify it wakes immediately.
  const limiter = new TokenBucketLimiter(1);
  const start = Date.now();
  const wakeTimer = setTimeout(() => limiter.setLimitKb(0), 220);
  await limiter.consume(64 * 1024, new AbortController().signal);
  clearTimeout(wakeTimer);
  const elapsed = Date.now() - start;

  // Also test consuming 100 bytes at 1 KiB/s completes incrementally without deadlock.
  const limiter2 = new TokenBucketLimiter(1);
  const start2 = Date.now();
  await limiter2.consume(1200, new AbortController().signal);
  const elapsed2 = Date.now() - start2;

  console.log(JSON.stringify({{elapsed, elapsed2}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
        data = json.loads(run_node(script).strip())
        self.assertLess(data['elapsed'], 1200)
        self.assertGreaterEqual(data['elapsed'], 180)
        self.assertGreaterEqual(data['elapsed2'], 100)

    def test_run_id_seq_final_file_and_stage_target_identity(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const install = require({json.dumps(str(INSTALL_JS))});

(async () => {{
  const base = {json.dumps(tmp)};
  const gameDir = path.join(base, 'game');
  const stageDir = path.join(gameDir, '.yostar-install');
  const stageNew = path.join(stageDir, 'new');
  fs.mkdirSync(stageNew, {{recursive: true}});
  fs.writeFileSync(path.join(stageDir, 'owner.json'), JSON.stringify('AZUPRO_JP'));
  // Mismatched target identity: complete valid file must be reused, partial file must be discarded.
  fs.writeFileSync(path.join(stageDir, 'target.json'), JSON.stringify({{
    id: 'AZUPRO_JP', version: '0.9.0', basis: 'old', manifestHash: 'deadbeef'
  }}));

  const dataA = Buffer.alloc(500, 65);
  const dataB = Buffer.alloc(1000, 66);
  const exeBuf = Buffer.from('exe');
  const hashBuf = b => String(b.reduce((a, x) => (a + x) >>> 0, 1));
  const hashFn = f => hashBuf(fs.readFileSync(f));

  fs.writeFileSync(path.join(stageNew, 'a.bin'), dataA);
  fs.writeFileSync(path.join(stageNew, 'b.bin'), Buffer.alloc(400, 99)); // stale partial from old target

  const jobFile = path.join(base, 'job.json');
  const outFile = path.join(base, 'out.json');
  fs.writeFileSync(jobFile, JSON.stringify({{
    id: 'AZUPRO_JP', exe: 'Game.exe', args: [], process: 'Game.exe',
    folder: gameDir, runId: 'run-test-123', parent: process.pid
  }}));

  const payloads = {{'/res/a.bin': dataA, '/res/b.bin': dataB, '/res/Game.exe': exeBuf}};
  const seenRange = {{}};
  const reports = [];
  const origRename = fs.renameSync;
  fs.renameSync = function(src, dst) {{
    if (path.resolve(dst) === path.resolve(outFile)) {{
      reports.push(JSON.parse(fs.readFileSync(src, 'utf8')));
    }}
    return origRename.call(this, src, dst);
  }};

  const api = {{
    game: async () => ({{
      game_latest_version: '1.0.0', game_latest_file_path: 'v1',
      game_start_exe_name: 'Game.exe', game_start_params: []
    }}),
    manifestUrl: async () => 'http://127.0.0.1/manifest.json',
    manifest: async () => ({{
      source: '/res',
      file: [
        {{path: 'a.bin', size: String(dataA.length), hash: hashBuf(dataA)}},
        {{path: 'b.bin', size: String(dataB.length), hash: hashBuf(dataB)}},
        {{path: 'Game.exe', size: String(exeBuf.length), hash: hashBuf(exeBuf)}}
      ]
    }}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async f => hashFn(f),
    writeManifest: (f, v, b, id, files) => fs.writeFileSync(f, JSON.stringify({{name: id, version: v, basis: b, files}})),
    writeConfig: (f, cfg) => fs.writeFileSync(f, JSON.stringify(cfg)),
    requestFn: async (url, start) => {{
      const p = new URL(url).pathname;
      seenRange[p] = start;
      const buf = payloads[p];
      const s = Readable.from([buf]);
      s.statusCode = 200;
      s.headers = {{}};
      return s;
    }}
  }};

  await install(jobFile, outFile, api);
  const finalExists = fs.existsSync(outFile + '.final');
  const finalObj = JSON.parse(fs.readFileSync(outFile + '.final', 'utf8'));
  const firstDl = reports.find(r => r.state === 'downloading');
  const seqs = reports.filter(r => r.runId === 'run-test-123').map(r => r.seq);
  const monotonic = seqs.every((v, i) => i === 0 || v > seqs[i - 1]);
  const bMatches = fs.readFileSync(path.join(gameDir, 'b.bin')).equals(dataB);
  console.log(JSON.stringify({{finalExists, finalObj, firstDl, seenRange, monotonic, bMatches}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertTrue(data['finalExists'])
            self.assertEqual(data['finalObj']['state'], 'done')
            self.assertEqual(data['finalObj']['runId'], 'run-test-123')
            self.assertTrue(data['monotonic'])
            self.assertTrue(data['bMatches'])
            # Complete valid a.bin reused; mismatched partial b.bin restarted from 0!
            self.assertEqual(data['seenRange'].get('/res/b.bin'), 0)
            self.assertNotIn('/res/a.bin', data['seenRange'])
            self.assertEqual(data['firstDl']['received'], 500)

    def test_404_single_merged_refresh_and_fail_fast(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const path = require('path');
const core = require({json.dumps(str(CORE_JS))});

(async () => {{
  let refreshCount = 0;
  let attempts = 0;
  let errOut = null;
  try {{
    await core.runDownloadQueue({{
      tasks: [{{name: 'missing.bin', target: path.join({json.dumps(tmp)}, 'missing.bin'), size: 10}}],
      hosts: ['http://cdn1.local', 'http://cdn2.local'],
      signal: new AbortController().signal,
      retryBackoffMs: [10, 10],
      onAuthOrMissingRefresh: async () => {{ refreshCount++; return {{hosts: ['http://cdn1.local']}}; }},
      downloadTask: async () => {{
        attempts++;
        const err = new Error('network');
        err.httpStatus = 404;
        err.nonNodeError = true;
        throw err;
      }},
      verifyTask: async () => true
    }});
  }} catch (e) {{
    errOut = e.message;
  }}
  console.log(JSON.stringify({{refreshCount, attempts, errOut}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['refreshCount'], 1)
            self.assertEqual(data['attempts'], 2)
            self.assertEqual(data['errOut'], 'manifest')

    def test_progress_reporter_backs_off_on_persistent_eperm(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const core = require({json.dumps(str(CORE_JS))});

let attempts = 0;
const origRename = fs.renameSync;
fs.renameSync = function(src, dst) {{
  if (String(src).includes('.progress.new')) {{
    attempts++;
    const e = new Error('EPERM');
    e.code = 'EPERM';
    throw e;
  }}
  return origRename.call(this, src, dst);
}};

const out = path.join({json.dumps(tmp)}, 'out.json');
const reporter = core.createProgressReporter(out, 250);
for (let i = 0; i < 100; i++) {{
  reporter.report({{state: 'downloading', percent: i, received: i, total: 100}}, i === 0);
}}
console.log(JSON.stringify({{attempts, pendingPct: reporter.getLast().percent}}));
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['attempts'], 1)
            self.assertEqual(data['pendingPct'], 99)

    def test_rate_limit_cooldown_not_cleared_by_success_or_offline_recovery(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const path = require('path');
const core = require({json.dumps(str(CORE_JS))});

(async () => {{
  const events = [];
  const start = Date.now();
  let cdn1Hit = 0;
  let online = true;
  await core.runDownloadQueue({{
    tasks: [
      {{name: 't1', target: path.join({json.dumps(tmp)}, 't1'), size: 1}},
      {{name: 't2', target: path.join({json.dumps(tmp)}, 't2'), size: 1}}
    ],
    hosts: ['http://cdn1.local', 'http://cdn2.local'],
    signal: new AbortController().signal,
    maxConcurrency: 1,
    retryBackoffMs: [10, 10],
    offlineProbeDelaysMs: [20, 20],
    probeHost: async () => online,
    downloadTask: async (task, host) => {{
      const elapsed = Date.now() - start;
      events.push({{task: task.name, host, elapsed}});
      if (host.includes('cdn1') && cdn1Hit === 0) {{
        cdn1Hit++;
        const e = new Error('network');
        e.httpStatus = 429;
        e.isRateLimit = true;
        e.retryAfterMs = 220;
        throw e;
      }}
    }},
    verifyTask: async () => true
  }});
  console.log(JSON.stringify({{events}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            # After 429 sets 220ms rateLimitUntil on all hosts, the next dispatch must wait >= 180ms.
            self.assertGreaterEqual(len(data['events']), 3)
            self.assertGreaterEqual(data['events'][1]['elapsed'] - data['events'][0]['elapsed'], 180)

    def test_offline_recovery_is_bounded(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const path = require('path');
const core = require({json.dumps(str(CORE_JS))});

(async () => {{
  let attempts = 0;
  let errMsg = null;
  try {{
    await core.runDownloadQueue({{
      tasks: [{{name: 'flaky.bin', target: path.join({json.dumps(tmp)}, 'flaky.bin'), size: 10}}],
      hosts: ['http://cdn1.local'],
      signal: new AbortController().signal,
      firstPassAttempts: 2,
      catchUpRounds: 1,
      catchUpAttemptsPerRound: 1,
      maxTotalAttempts: 3,
      maxOfflineRecoveriesPerTask: 2,
      retryBackoffMs: [10, 10],
      offlineProbeDelaysMs: [10, 10],
      offlineBudgetMs: 5000,
      probeHost: async () => true,
      downloadTask: async () => {{
        attempts++;
        const e = new Error('network');
        e.code = 'ECONNRESET';
        throw e;
      }},
      verifyTask: async () => true
    }});
  }} catch (e) {{
    errMsg = e.message;
  }}
  console.log(JSON.stringify({{attempts, errMsg}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['errMsg'], 'network')
            self.assertEqual(data['attempts'], 3)

    def test_target_json_not_written_when_interrupted_during_check(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const install = require({json.dumps(str(INSTALL_JS))});

(async () => {{
  const base = {json.dumps(tmp)};
  const gameDir = path.join(base, 'game');
  const stageDir = path.join(gameDir, '.yostar-install');
  const stageNew = path.join(stageDir, 'new');
  fs.mkdirSync(stageNew, {{recursive: true}});
  fs.writeFileSync(path.join(stageDir, 'owner.json'), JSON.stringify('AZUPRO_JP'));
  fs.writeFileSync(path.join(stageDir, 'target.json'), JSON.stringify({{
    id: 'AZUPRO_JP', version: '0.9.0', basis: 'old', manifestHash: 'oldhash'
  }}));
  fs.writeFileSync(path.join(stageNew, 'a.bin'), Buffer.alloc(200, 1));
  fs.writeFileSync(path.join(stageNew, 'b.bin'), Buffer.alloc(50, 2));

  const jobFile = path.join(base, 'job.json');
  const outFile = path.join(base, 'out.json');
  const pauseFile = jobFile + '.pause';
  fs.writeFileSync(jobFile, JSON.stringify({{
    id: 'AZUPRO_JP', exe: 'Game.exe', args: [], process: 'Game.exe',
    folder: gameDir, runId: 'abort-check', parent: process.pid
  }}));

  let hashCalls = 0;
  const api = {{
    game: async () => ({{
      game_latest_version: '1.0.0', game_latest_file_path: 'v1',
      game_start_exe_name: 'Game.exe', game_start_params: []
    }}),
    manifestUrl: async () => 'http://127.0.0.1/manifest.json',
    manifest: async () => ({{
      source: '/res',
      file: [
        {{path: 'a.bin', size: '200', hash: '1'}},
        {{path: 'b.bin', size: '200', hash: '2'}},
        {{path: 'Game.exe', size: '3', hash: '3'}}
      ]
    }}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async () => {{
      hashCalls++;
      // Trigger pause during checking loop.
      fs.writeFileSync(pauseFile, '');
      await new Promise(r => setTimeout(r, 320));
      return '999';
    }},
    writeManifest: () => {{}},
    writeConfig: () => {{}},
    requestFn: async () => {{ throw Error('should not download'); }}
  }};

  await install(jobFile, outFile, api);
  const targetExists = fs.existsSync(path.join(stageDir, 'target.json'));
  const finalState = JSON.parse(fs.readFileSync(outFile + '.final', 'utf8'));
  console.log(JSON.stringify({{targetExists, finalState, hashCalls}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertFalse(data['targetExists'])
            self.assertEqual(data['finalState']['state'], 'paused')

    def test_post_commit_cleanup_failure_still_reports_done(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const install = require({json.dumps(str(INSTALL_JS))});

(async () => {{
  const base = {json.dumps(tmp)};
  const gameDir = path.join(base, 'game');
  const jobFile = path.join(base, 'job.json');
  const outFile = path.join(base, 'out.json');
  fs.writeFileSync(jobFile, JSON.stringify({{
    id: 'AZUPRO_JP', exe: 'Game.exe', args: [], process: 'Game.exe',
    folder: gameDir, runId: 'cleanup-fail', parent: process.pid
  }}));
  const buf = Buffer.from('exe');
  const hashBuf = b => String(b.reduce((a, x) => (a + x) >>> 0, 1));

  const origUnlink = fs.unlinkSync;
  fs.unlinkSync = function(p) {{
    if (String(p).includes('target.json') || String(p).includes('owner.json')) {{
      const e = new Error('EBUSY');
      e.code = 'EBUSY';
      throw e;
    }}
    return origUnlink.call(this, p);
  }};

  const api = {{
    game: async () => ({{
      game_latest_version: '1.0.0', game_latest_file_path: 'v1',
      game_start_exe_name: 'Game.exe', game_start_params: []
    }}),
    manifestUrl: async () => 'http://127.0.0.1/manifest.json',
    manifest: async () => ({{
      source: '/res',
      file: [{{path: 'Game.exe', size: String(buf.length), hash: hashBuf(buf)}}]
    }}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async f => hashBuf(fs.readFileSync(f)),
    writeManifest: (f, v, b, id, files) => fs.writeFileSync(f, JSON.stringify({{name: id, version: v, basis: b, files}})),
    writeConfig: (f, cfg) => fs.writeFileSync(f, JSON.stringify(cfg)),
    requestFn: async () => {{
      const s = Readable.from([buf]);
      s.statusCode = 200;
      s.headers = {{}};
      return s;
    }}
  }};

  await install(jobFile, outFile, api);
  const finalObj = JSON.parse(fs.readFileSync(outFile + '.final', 'utf8'));
  const installed = fs.existsSync(path.join(gameDir, 'Game.exe'));
  console.log(JSON.stringify({{finalObj, installed}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['finalObj']['state'], 'done')
            self.assertTrue(data['installed'])

    def test_clear_obsolete_predownload_respects_meta_owner(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const pre = require({json.dumps(str(PREDOWNLOAD_JS))});

const root = {json.dumps(tmp)};
const dirA = path.dirname(pre.getCacheDirectory(root, {{version: '1.0.0', basis: 'a'}}));
const dirB = path.dirname(pre.getCacheDirectory(root, {{version: '1.0.0', basis: 'b'}}));
fs.mkdirSync(dirA, {{recursive: true}});
fs.mkdirSync(dirB, {{recursive: true}});
fs.writeFileSync(path.join(dirA, 'meta.json'), JSON.stringify({{id: 'OTHER_GAME', version: '1.0.0', basis: 'a'}}));
fs.writeFileSync(path.join(dirB, 'meta.json'), JSON.stringify({{id: 'AZUPRO_JP', version: '1.0.0', basis: 'b'}}));

const removed = pre.clearObsoletePredownloadCaches(root, '1.1.0', 'AZUPRO_JP');
console.log(JSON.stringify({{removed, aExists: fs.existsSync(dirA), bExists: fs.existsSync(dirB)}}));
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['removed'], 1)
            self.assertTrue(data['aExists'])
            self.assertFalse(data['bExists'])

    def test_v13_strict_rules_retry_after_idle_flush_unowned_cache_and_fatal_abort(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const core = require({json.dumps(str(CORE_JS))});
const pre = require({json.dumps(str(PREDOWNLOAD_JS))});

(async () => {{
  const root = {json.dumps(tmp)};
  // 1) Retry-After 300s must NOT be clamped to 120s.
  const ra300 = core.parseRetryAfterMs('300');

  // 2) Unknown/no-meta cache directory must be preserved by clearObsoletePredownloadCaches.
  const noMetaDir = path.dirname(pre.getCacheDirectory(root, {{version: '1.0.0', basis: 'nometa'}}));
  fs.mkdirSync(noMetaDir, {{recursive: true}});
  const removedNoMeta = pre.clearObsoletePredownloadCaches(root, '1.2.0', 'AZUPRO_JP');

  // 3) Progress reporter idle flush retries after backoff, and stop() cancels pending writes.
  let failOnce = true;
  let pubCount = 0;
  const out = path.join(root, 'prog.json');
  const origRename = fs.renameSync;
  fs.renameSync = function(s, d) {{
    if (String(s).includes('.progress.new')) {{
      pubCount++;
      if (failOnce) {{
        failOnce = false;
        const e = new Error('EPERM'); e.code = 'EPERM'; throw e;
      }}
    }}
    return origRename.call(this, s, d);
  }};
  const rep = core.createProgressReporter(out, 50, {{runId: 'r1'}});
  rep.report({{state: 'waiting', percent: 50, received: 50, total: 100}}, true);
  await new Promise(r => setTimeout(r, 120));
  const flushedState = fs.existsSync(out) ? JSON.parse(fs.readFileSync(out, 'utf8')).state : null;
  rep.stop();
  const countAfterStop = pubCount;
  rep.report({{state: 'downloading', percent: 99, received: 99, total: 100}}, true);
  await new Promise(r => setTimeout(r, 100));
  const stayedStopped = pubCount === countAfterStop;
  fs.renameSync = origRename;

  // 4) Fatal ENOSPC aborts sibling in-flight download and preserves reason='space'.
  let siblingAborted = false;
  let fatalErr = null;
  try {{
    await core.runDownloadQueue({{
      tasks: [
        {{name: 'a', target: path.join(root, 'a'), size: 10}},
        {{name: 'b', target: path.join(root, 'b'), size: 10}}
      ],
      hosts: ['http://cdn1.local'],
      signal: new AbortController().signal,
      maxConcurrency: 2,
      downloadTask: async (task, host, sig) => {{
        if (task.name === 'a') {{
          const e = new Error('space'); e.code = 'ENOSPC'; throw e;
        }}
        await new Promise((resolve, reject) => {{
          const t = setTimeout(resolve, 2000);
          sig.addEventListener('abort', () => {{
            clearTimeout(t); siblingAborted = true; reject(Error('paused'));
          }}, {{once: true}});
        }});
      }},
      verifyTask: async () => true
    }});
  }} catch (e) {{
    fatalErr = e.message;
  }}

  console.log(JSON.stringify({{
    ra300, removedNoMeta, noMetaExists: fs.existsSync(noMetaDir),
    flushedState, stayedStopped, siblingAborted, fatalErr
  }}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['ra300'], 300000)
            self.assertEqual(data['removedNoMeta'], 0)
            self.assertTrue(data['noMetaExists'])
            self.assertEqual(data['flushedState'], 'waiting')
            self.assertTrue(data['stayedStopped'])
            self.assertTrue(data['siblingAborted'])
            self.assertEqual(data['fatalErr'], 'space')

    def test_v14_transaction_safety_200_verify_throttle_flush_and_predownload_meta(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const core = require({json.dumps(str(CORE_JS))});
const install = require({json.dumps(str(INSTALL_JS))});
const pre = require({json.dumps(str(PREDOWNLOAD_JS))});

(async () => {{
  const root = {json.dumps(tmp)};

  // 1) R05: Uncleaned corrupt committed.json MUST abort install and keep the receipt file.
  const game1 = path.join(root, 'game1');
  const stage1 = path.join(game1, '.yostar-install');
  fs.mkdirSync(stage1, {{recursive: true}});
  fs.writeFileSync(path.join(stage1, 'owner.json'), JSON.stringify('AZUPRO_JP'));
  fs.writeFileSync(path.join(stage1, 'committed.json'), JSON.stringify({{unknown: 123}}));
  const job1 = path.join(root, 'job1.json');
  const out1 = path.join(root, 'out1.json');
  fs.writeFileSync(job1, JSON.stringify({{id: 'AZUPRO_JP', exe: 'Game.exe', args: [], folder: game1, runId: 'r05', parent: process.pid}}));
  await install(job1, out1, {{}});
  const res1 = JSON.parse(fs.readFileSync(out1 + '.final', 'utf8'));
  const receiptKept = fs.existsSync(path.join(stage1, 'committed.json'));

  // 2) R09: HTTP 200 full restart with bad checksum MUST preserve the existing partial prefix at target.
  const target2 = path.join(root, 'partial.bin');
  const origPrefix = Buffer.from('12345');
  fs.writeFileSync(target2, origPrefix);
  let err2 = null;
  try {{
    await core.downloadFileResilient({{
      url: 'http://cdn1.local/partial.bin',
      target: target2,
      size: 10,
      signal: new AbortController().signal,
      requestFn: async () => {{
        const s = Readable.from([Buffer.from('BADBADBAD!')]);
        s.statusCode = 200;
        s.headers = {{}};
        return s;
      }},
      verifyFile: async () => false
    }});
  }} catch (e) {{
    err2 = e.message;
  }}
  const prefixPreserved = fs.readFileSync(target2).equals(origPrefix);

  // 3) R10: Normal throttled trailing progress snapshot is flushed after minIntervalMs.
  const prog3 = path.join(root, 'prog3.json');
  const rep3 = core.createProgressReporter(prog3, 80, {{runId: 'r10'}});
  rep3.report({{state: 'downloading', percent: 10, received: 10, total: 100}}, true);
  rep3.report({{state: 'downloading', percent: 55, received: 55, total: 100}}, false);
  await new Promise(r => setTimeout(r, 150));
  const trailingPct = JSON.parse(fs.readFileSync(prog3, 'utf8')).percent;
  rep3.stop();

  // 4) R02/R03: Predownload rejects unowned existing cache directory (no meta.json) in download mode.
  const game4 = path.join(root, 'game4');
  fs.mkdirSync(game4, {{recursive: true}});
  fs.writeFileSync(path.join(game4, 'game-launcher-config.json'), JSON.stringify({{tag: 'AZUPRO_JP', version: '1.0.0'}}));
  const unownedDir = path.dirname(pre.getCacheDirectory(game4, {{version: '1.1.0', basis: 'v11'}}));
  fs.mkdirSync(unownedDir, {{recursive: true}});
  const job4 = path.join(root, 'job4.json');
  const out4 = path.join(root, 'out4.json');
  fs.writeFileSync(job4, JSON.stringify({{mode: 'download', id: 'AZUPRO_JP', folder: game4, version: '1.1.0', basis: 'v11', runId: 'r02', parent: process.pid}}));
  await pre(job4, out4, {{
    game: async () => ({{game_latest_version: '1.0.0'}}),
    preload: async () => ({{version_type: 1, game_latest_version: '1.1.0', game_latest_file_path: 'v11', size: 10}}),
    manifestUrl: async () => 'http://127.0.0.1/m',
    manifest: async () => ({{source: '/s', file: [{{path: 'a.bin', size: '10', hash: '1'}}]}}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async () => '999',
    requestFn: async () => {{ throw Error('should not download'); }}
  }});
  const res4 = JSON.parse(fs.readFileSync(out4 + '.final', 'utf8'));

  console.log(JSON.stringify({{res1, receiptKept, err2, prefixPreserved, trailingPct, res4}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['res1']['state'], 'error')
            self.assertEqual(data['res1']['reason'], 'path')
            self.assertTrue(data['receiptKept'])
            self.assertEqual(data['err2'], 'checksum')
            self.assertTrue(data['prefixPreserved'])
            self.assertEqual(data['trailingPct'], 55)
            self.assertEqual(data['res4']['state'], 'error')
            self.assertEqual(data['res4']['reason'], 'cache_conflict')

    def test_v16_r05_coexisting_receipt_and_journal_and_invalid_last_entry(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const install = require({json.dumps(str(INSTALL_JS))});

(async () => {{
  const root = {json.dumps(tmp)};

  // Case A: committed.json and journal.json coexist -> abort without touching files or backups.
  const gameA = path.join(root, 'gameA');
  const stageA = path.join(gameA, '.yostar-install');
  fs.mkdirSync(path.join(stageA, 'old'), {{recursive: true}});
  fs.writeFileSync(path.join(stageA, 'owner.json'), JSON.stringify('AZUPRO_JP'));
  fs.writeFileSync(path.join(stageA, 'old', 'keep.bin'), 'backup');
  fs.writeFileSync(path.join(stageA, 'committed.json'), JSON.stringify({{changes: [{{name: 'keep.bin'}}]}}));
  fs.writeFileSync(path.join(stageA, 'journal.json'), JSON.stringify({{changes: [{{name: 'keep.bin'}}]}}));
  const jobA = path.join(root, 'jobA.json');
  const outA = path.join(root, 'outA.json');
  fs.writeFileSync(jobA, JSON.stringify({{id: 'AZUPRO_JP', exe: 'Game.exe', args: [], folder: gameA, runId: 'r05a', parent: process.pid}}));
  await install(jobA, outA, {{}});
  const resA = JSON.parse(fs.readFileSync(outA + '.final', 'utf8'));

  // Case B: the first entry in reverse order is valid. A late error must not move it.
  const gameB = path.join(root, 'gameB');
  const stageB = path.join(gameB, '.yostar-install');
  fs.mkdirSync(path.join(stageB, 'old'), {{recursive: true}});
  fs.writeFileSync(path.join(stageB, 'owner.json'), JSON.stringify('AZUPRO_JP'));
  fs.writeFileSync(path.join(stageB, 'old', 'a.bin'), 'old-a');
  fs.writeFileSync(path.join(gameB, 'a.bin'), 'new-a');
  fs.writeFileSync(path.join(stageB, 'journal.json'), JSON.stringify({{
    id: 'AZUPRO_JP', version: '1.0', basis: 'v1', manifestHash: 'ab'.repeat(32),
    changes: [{{name: '../escape.bin'}}, {{name: 'a.bin', hadOriginal:true}}]
  }}));
  const jobB = path.join(root, 'jobB.json');
  const outB = path.join(root, 'outB.json');
  fs.writeFileSync(jobB, JSON.stringify({{id: 'AZUPRO_JP', exe: 'Game.exe', args: [], folder: gameB, runId: 'r05b', parent: process.pid}}));
  await install(jobB, outB, {{}});
  const resB = JSON.parse(fs.readFileSync(outB + '.final', 'utf8'));

  console.log(JSON.stringify({{
    resA,
    aCommittedKept: fs.existsSync(path.join(stageA, 'committed.json')),
    aJournalKept: fs.existsSync(path.join(stageA, 'journal.json')),
    aBackupKept: fs.existsSync(path.join(stageA, 'old', 'keep.bin')),
    resB,
    bNewKept: fs.readFileSync(path.join(gameB, 'a.bin'), 'utf8') === 'new-a',
    bBackupKept: fs.existsSync(path.join(stageB, 'old', 'a.bin')),
    bJournalKept: fs.existsSync(path.join(stageB, 'journal.json'))
  }}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['resA']['state'], 'error')
            self.assertEqual(data['resA']['reason'], 'path')
            self.assertTrue(data['aCommittedKept'])
            self.assertTrue(data['aJournalKept'])
            self.assertTrue(data['aBackupKept'])
            self.assertEqual(data['resB']['state'], 'error')
            self.assertEqual(data['resB']['reason'], 'path')
            self.assertTrue(data['bNewKept'])
            self.assertTrue(data['bBackupKept'])
            self.assertTrue(data['bJournalKept'])

    def test_v16_r02_first_create_cdn_failure_leaves_no_unowned_dir_and_retry_succeeds(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const pre = require({json.dumps(str(PREDOWNLOAD_JS))});

(async () => {{
  const root = {json.dumps(tmp)};
  const game = path.join(root, 'game');
  fs.mkdirSync(game, {{recursive: true}});
  fs.writeFileSync(path.join(game, 'game-launcher-config.json'), JSON.stringify({{tag: 'AZUPRO_JP', version: '1.0.0'}}));
  const payload = Buffer.from('0123456789');
  const hashBuf = b => String(b.reduce((a, x) => (a + x) >>> 0, 1));
  const expectedDir = path.dirname(pre.getCacheDirectory(game, {{version: '1.1.0', basis: 'v11'}}));

  const jobFile = path.join(root, 'job.json');
  const out1 = path.join(root, 'out1.json');
  const out2 = path.join(root, 'out2.json');
  fs.writeFileSync(jobFile, JSON.stringify({{
    mode: 'download', id: 'AZUPRO_JP', folder: game, version: '1.1.0', basis: 'v11', runId: 'r02-1', parent: process.pid
  }}));

  let failDomains = true;
  const api = {{
    game: async () => ({{game_latest_version: '1.0.0'}}),
    preload: async () => ({{version_type: 1, game_latest_version: '1.1.0', game_latest_file_path: 'v11', size: payload.length}}),
    manifestUrl: async () => 'http://127.0.0.1/m',
    manifest: async () => ({{source: '/s', file: [{{path: 'a.bin', size: String(payload.length), hash: hashBuf(payload)}}]}}),
    domains: async () => {{
      if (failDomains) {{
        const e = new Error('network'); e.httpStatus = 403; throw e;
      }}
      return {{primary_cdn: 'http://cdn1.local'}};
    }},
    hash: async f => hashBuf(fs.readFileSync(f)),
    requestFn: async () => {{
      const s = Readable.from([payload]);
      s.statusCode = 200; s.headers = {{}};
      return s;
    }}
  }};

  await pre(jobFile, out1, api);
  const res1 = JSON.parse(fs.readFileSync(out1 + '.final', 'utf8'));
  const dirExistsAfterFail = fs.existsSync(expectedDir);
  const preRootEntries = fs.existsSync(path.join(game, '.predownload'))
    ? fs.readdirSync(path.join(game, '.predownload'))
    : [];

  failDomains = false;
  fs.writeFileSync(jobFile, JSON.stringify({{
    mode: 'download', id: 'AZUPRO_JP', folder: game, version: '1.1.0', basis: 'v11', runId: 'r02-2', parent: process.pid
  }}));
  await pre(jobFile, out2, api);
  const res2 = JSON.parse(fs.readFileSync(out2 + '.final', 'utf8'));
  const metaExistsAfterRetry = fs.existsSync(path.join(expectedDir, 'meta.json'));

  console.log(JSON.stringify({{res1, dirExistsAfterFail, preRootEntries, res2, metaExistsAfterRetry}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['res1']['state'], 'error')
            self.assertFalse(data['dirExistsAfterFail'])
            self.assertEqual(data['preRootEntries'], [])
            self.assertEqual(data['res2']['state'], 'done')
            self.assertTrue(data['metaExistsAfterRetry'])

    def test_v16_r03_manifest_change_does_not_delete_unrelated_tmp_or_trust_old_partial(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const pre = require({json.dumps(str(PREDOWNLOAD_JS))});

(async () => {{
  const root = {json.dumps(tmp)};
  const game = path.join(root, 'game');
  fs.mkdirSync(game, {{recursive: true}});
  const xBuf = Buffer.from('local-valid-x');
  const yBuf = Buffer.from('need-download-y');
  const hashBuf = b => String(b.reduce((a, x) => (a + x) >>> 0, 1));
  fs.writeFileSync(path.join(game, 'game-launcher-config.json'), JSON.stringify({{tag: 'AZUPRO_JP', version: '1.0.0'}}));
  fs.writeFileSync(path.join(game, 'x.bin'), xBuf);

  const cacheDir = pre.getCacheDirectory(game, {{version: '1.1.0', basis: 'v11'}});
  const verDir = path.dirname(cacheDir);
  fs.mkdirSync(cacheDir, {{recursive: true}});
  // Old manifestHash forces !trustPartials.
  fs.writeFileSync(path.join(verDir, 'meta.json'), JSON.stringify({{
    id: 'AZUPRO_JP', version: '1.1.0', basis: 'v11', manifestHash: 'oldhash'
  }}));
  const staleX = path.join(cacheDir, 'x.bin.tmp');
  const staleY = path.join(cacheDir, 'y.bin.tmp');
  const unrelatedTmp = path.join(cacheDir, 'unrelated.tmp');
  fs.writeFileSync(staleX, Buffer.from('stale-x'));
  fs.writeFileSync(staleY, Buffer.from('stale'));
  fs.writeFileSync(unrelatedTmp, Buffer.from('keep-me'));

  const jobFile = path.join(root, 'job.json');
  const outFile = path.join(root, 'out.json');
  const outFile2 = path.join(root, 'out2.json');
  fs.writeFileSync(jobFile, JSON.stringify({{
    mode: 'download', id: 'AZUPRO_JP', folder: game, version: '1.1.0', basis: 'v11', runId: 'r03', parent: process.pid
  }}));
  const seenRange = {{}};
  const api = {{
    game: async () => ({{game_latest_version: '1.0.0'}}),
    preload: async () => ({{version_type: 1, game_latest_version: '1.1.0', game_latest_file_path: 'v11', size: yBuf.length}}),
    manifestUrl: async () => 'http://127.0.0.1/m',
    manifest: async () => ({{
      source: '/s',
      file: [
        {{path: 'x.bin', size: String(xBuf.length), hash: hashBuf(xBuf)}},
        {{path: 'y.bin', size: String(yBuf.length), hash: hashBuf(yBuf)}}
      ]
    }}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async f => hashBuf(fs.readFileSync(f)),
    requestFn: async (url, start) => {{
      const p = new URL(url).pathname;
      seenRange[p] = start;
      const buf = p === '/s/x.bin' ? xBuf : yBuf;
      const s = Readable.from([buf.subarray(start)]);
      s.statusCode = start ? 206 : 200;
      s.headers = start ? {{'content-range': `bytes ${{start}}-${{buf.length - 1}}/${{buf.length}}`}} : {{}};
      return s;
    }}
  }};
  await pre(jobFile, outFile, api);
  const res = JSON.parse(fs.readFileSync(outFile + '.final', 'utf8'));
  const unrelatedKept = fs.existsSync(unrelatedTmp) && fs.readFileSync(unrelatedTmp, 'utf8') === 'keep-me';

  // Now remove local x.bin and rerun: stale x.bin.tmp MUST NOT be trusted (must request start=0).
  fs.unlinkSync(path.join(game, 'x.bin'));
  fs.writeFileSync(jobFile, JSON.stringify({{
    mode: 'download', id: 'AZUPRO_JP', folder: game, version: '1.1.0', basis: 'v11', runId: 'r03-2', parent: process.pid
  }}));
  await pre(jobFile, outFile2, api);
  const res2 = JSON.parse(fs.readFileSync(outFile2 + '.final', 'utf8'));
  console.log(JSON.stringify({{
    res,
    res2,
    unrelatedKept,
    xStart: seenRange['/s/x.bin'],
    xMatches: fs.readFileSync(staleX).equals(xBuf),
    yMatches: fs.readFileSync(staleY).equals(yBuf)
  }}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['res']['state'], 'done')
            self.assertEqual(data['res2']['state'], 'done')
            self.assertTrue(data['unrelatedKept'])
            self.assertEqual(data['xStart'], 0)
            self.assertTrue(data['xMatches'])
            self.assertTrue(data['yMatches'])

    def test_v16_r04_candidate_verified_before_overwriting_valid_prefix(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const core = require({json.dumps(str(CORE_JS))});
const install = require({json.dumps(str(INSTALL_JS))});
const pre = require({json.dumps(str(PREDOWNLOAD_JS))});

(async () => {{
  const root = {json.dumps(tmp)};
  const game = path.join(root, 'game');
  const stageDir = path.join(game, '.yostar-install');
  const stageNew = path.join(stageDir, 'new');
  fs.mkdirSync(stageNew, {{recursive: true}});
  fs.writeFileSync(path.join(stageDir, 'owner.json'), JSON.stringify('AZUPRO_JP'));

  const exeBuf = Buffer.from('0123456789');
  const hashBuf = b => String(b.reduce((a, x) => (a + x) >>> 0, 1));
  const manifestFiles = [{{path: 'Game.exe', size: String(exeBuf.length), hash: hashBuf(exeBuf)}}];
  fs.writeFileSync(path.join(stageDir, 'target.json'), JSON.stringify({{
    id: 'AZUPRO_JP', version: '1.0.0', basis: 'v1', manifestHash: core.computeManifestHash(manifestFiles)
  }}));

  // Valid partial prefix (5 bytes) in stage/new/Game.exe.
  fs.writeFileSync(path.join(stageNew, 'Game.exe'), exeBuf.subarray(0, 5));

  // Cached complete candidate exists and passes first hash check, then mutates right before copyFileSync.
  const cacheDir = pre.getCacheDirectory(game, {{version: '1.0.0', basis: 'v1'}});
  fs.mkdirSync(cacheDir, {{recursive: true}});
  const cachedFile = path.join(cacheDir, 'Game.exe.tmp');
  fs.writeFileSync(cachedFile, exeBuf);
  const origCopy = fs.copyFileSync;
  let mutations = 0;
  fs.copyFileSync = function(src, dst, ...args) {{
    if (path.resolve(src) === path.resolve(cachedFile)) {{
      mutations++;
      fs.writeFileSync(cachedFile, Buffer.from('CORRUPT!!!'));
    }}
    return origCopy.call(this, src, dst, ...args);
  }};

  const jobFile = path.join(root, 'job.json');
  const outFile = path.join(root, 'out.json');
  fs.writeFileSync(jobFile, JSON.stringify({{
    id: 'AZUPRO_JP', exe: 'Game.exe', args: [], process: 'Game.exe',
    folder: game, runId: 'r04', parent: process.pid
  }}));

  let seenRangeStart = null;
  await install(jobFile, outFile, {{
    game: async () => ({{
      game_latest_version: '1.0.0', game_latest_file_path: 'v1',
      game_start_exe_name: 'Game.exe', game_start_params: []
    }}),
    manifestUrl: async () => 'http://127.0.0.1/m',
    manifest: async () => ({{source: '/res', file: manifestFiles}}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async f => hashBuf(fs.readFileSync(f)),
    writeManifest: (f, v, b, id, files) => fs.writeFileSync(f, JSON.stringify({{name: id, version: v, basis: b, files}})),
    writeConfig: (f, cfg) => fs.writeFileSync(f, JSON.stringify(cfg)),
    requestFn: async (_url, start) => {{
      seenRangeStart = start;
      const body = exeBuf.subarray(start);
      const s = Readable.from([body]);
      s.statusCode = start ? 206 : 200;
      s.headers = start ? {{'content-range': `bytes ${{start}}-${{exeBuf.length - 1}}/${{exeBuf.length}}`}} : {{}};
      return s;
    }}
  }});
  const res = JSON.parse(fs.readFileSync(outFile + '.final', 'utf8'));
  const gameMatches = fs.readFileSync(path.join(game, 'Game.exe')).equals(exeBuf);
  console.log(JSON.stringify({{res, seenRangeStart, gameMatches, mutations}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['res']['state'], 'done')
            self.assertEqual(data['mutations'], 1)
            self.assertEqual(data['seenRangeStart'], 5)
            self.assertTrue(data['gameMatches'])

    def test_v16_r14_low_speed_slices_1024_byte_chunk_incrementally(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const core = require({json.dumps(str(CORE_JS))});
const {{TokenBucketLimiter}} = require({json.dumps(str(PREDOWNLOAD_JS))});

(async () => {{
  const target = path.join({json.dumps(tmp)}, 'slow.bin');
  const data = Buffer.alloc(1024, 42);
  const limiter = new TokenBucketLimiter(1); // 1 KiB/s -> step = 256 bytes
  const progressEvents = [];
  const res = await core.downloadFileResilient({{
    url: 'http://cdn1.local/slow.bin',
    target,
    size: data.length,
    signal: new AbortController().signal,
    limiter,
    requestFn: async () => {{
      const s = Readable.from([data]);
      s.statusCode = 200; s.headers = {{}};
      return s;
    }},
    onNetwork: n => require('assert').strictEqual(n, data.length),
    onProgress: count => {{
      if(count) require('assert').ok(fs.statSync(target).size >= count);
      progressEvents.push(count);
    }}
  }});
  console.log(JSON.stringify({{progressEvents, res, size: fs.statSync(target).size}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['size'], 1024)
            self.assertEqual(data['res']['transferredBytes'], 1024)
            self.assertIn(256, data['progressEvents'])
            self.assertIn(512, data['progressEvents'])
            self.assertIn(768, data['progressEvents'])
            self.assertEqual(data['progressEvents'][-1], 1024)

    def test_v16_r10_enospc_not_overwritten_by_refresh_manifest_error(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const path = require('path');
const core = require({json.dumps(str(CORE_JS))});

(async () => {{
  const root = {json.dumps(tmp)};
  let caught = null, entered, late = false;
  const refreshing = new Promise(r => {{ entered = r; }});
  try {{
    await core.runDownloadQueue({{
      tasks: [
        {{name: 'diskfull', target: path.join(root, 'a'), size: 10}},
        {{name: 'missing', target: path.join(root, 'b'), size: 10}}
      ],
      hosts: ['http://cdn1.local'],
      signal: new AbortController().signal,
      maxConcurrency: 2,
      onAuthOrMissingRefresh: async (_err, sig) => {{
        // Trigger ENOSPC from sibling while refresh is in flight.
        entered();
        await new Promise(r => sig.addEventListener('abort', r, {{once:true}}));
        late = true;
        throw Error('manifest');
      }},
      downloadTask: async task => {{
        if (task.name === 'missing') {{
          const e = new Error('network'); e.httpStatus = 404; e.nonNodeError = true; throw e;
        }}
        await refreshing;
        const e = new Error('space'); e.code = 'ENOSPC'; throw e;
      }},
      verifyTask: async () => true
    }});
  }} catch (e) {{
    caught = e.message;
  }}
  console.log(JSON.stringify({{caught, late}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertTrue(data['late'])
            self.assertEqual(data['caught'], 'space')

    def test_p0_rollback_preserves_original_when_backup_missing_and_rejects_parent_child_conflict(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const install = require({json.dumps(str(INSTALL_JS))});

(async () => {{
  const root = {json.dumps(tmp)};

  // Case 1: hadOriginal=true with missing backup must NOT move formal file away.
  const g1 = path.join(root, 'g1');
  const s1 = path.join(g1, '.yostar-install');
  fs.mkdirSync(s1, {{recursive: true}});
  fs.writeFileSync(path.join(s1, 'owner.json'), JSON.stringify('AZUPRO_JP'));
  fs.writeFileSync(path.join(g1, 'keep.bin'), 'only-copy');
  fs.writeFileSync(path.join(s1, 'journal.json'), JSON.stringify({{
    id: 'AZUPRO_JP', version:'1.0', basis:'v1', manifestHash:'ab'.repeat(32),
    changes: [{{name: 'keep.bin', hadOriginal: true}}]
  }}));
  const j1 = path.join(root, 'j1.json'), o1 = path.join(root, 'o1.json');
  fs.writeFileSync(j1, JSON.stringify({{id: 'AZUPRO_JP', exe: 'Game.exe', args: [], folder: g1, runId: 'rb1', parent: process.pid}}));
  await install(j1, o1, {{}});
  const r1 = JSON.parse(fs.readFileSync(o1 + '.final', 'utf8'));

  // Case 2: parent/child path conflict in journal must abort without touching files.
  const g2 = path.join(root, 'g2');
  const s2 = path.join(g2, '.yostar-install');
  fs.mkdirSync(s2, {{recursive: true}});
  fs.writeFileSync(path.join(s2, 'owner.json'), JSON.stringify('AZUPRO_JP'));
  fs.writeFileSync(path.join(s2, 'journal.json'), JSON.stringify({{
    id: 'AZUPRO_JP', version:'1.0', basis:'v1', manifestHash:'ab'.repeat(32),
    changes: [{{name: 'dir'}}, {{name: 'dir/file.bin'}}]
  }}));
  const j2 = path.join(root, 'j2.json'), o2 = path.join(root, 'o2.json');
  fs.writeFileSync(j2, JSON.stringify({{id: 'AZUPRO_JP', exe: 'Game.exe', args: [], folder: g2, runId: 'rb2', parent: process.pid}}));
  await install(j2, o2, {{}});
  const r2 = JSON.parse(fs.readFileSync(o2 + '.final', 'utf8'));

  console.log(JSON.stringify({{
    r1, r2,
    keepIntact: fs.existsSync(path.join(g1, 'keep.bin')) && fs.readFileSync(path.join(g1, 'keep.bin'), 'utf8') === 'only-copy',
    j1Kept: fs.existsSync(path.join(s1, 'journal.json')),
    j2Kept: fs.existsSync(path.join(s2, 'journal.json'))
  }}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['r1']['state'], 'error')
            self.assertEqual(data['r1']['reason'], 'path')
            self.assertTrue(data['keepIntact'])
            self.assertTrue(data['j1Kept'])
            self.assertEqual(data['r2']['state'], 'error')
            self.assertEqual(data['r2']['reason'], 'path')
            self.assertTrue(data['j2Kept'])

    def test_p0_durable_last_receipt_survives_finish_commit(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const install = require({json.dumps(str(INSTALL_JS))});

(async () => {{
  const root = {json.dumps(tmp)};
  const game = path.join(root, 'game');
  const jobFile = path.join(root, 'job.json');
  const outFile = path.join(root, 'out.json');
  fs.writeFileSync(jobFile, JSON.stringify({{
    id: 'AZUPRO_JP', exe: 'Game.exe', args: [], process: 'Game.exe',
    folder: game, runId: 'receipt-keep-1', parent: process.pid
  }}));
  const buf = Buffer.from('exe-data');
  const hashBuf = b => String(b.reduce((a, x) => (a + x) >>> 0, 1));
  await install(jobFile, outFile, {{
    game: async () => ({{game_latest_version: '1.0.0', game_latest_file_path: 'v1', game_start_exe_name: 'Game.exe', game_start_params: []}}),
    manifestUrl: async () => 'http://127.0.0.1/m',
    manifest: async () => ({{source: '/res', file: [{{path: 'Game.exe', size: String(buf.length), hash: hashBuf(buf)}}]}}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async f => hashBuf(fs.readFileSync(f)),
    writeManifest: (f, v, b, id, files) => fs.writeFileSync(f, JSON.stringify({{name: id, version: v, basis: b, files}})),
    writeConfig: (f, cfg) => fs.writeFileSync(f, JSON.stringify(cfg)),
    requestFn: async () => {{
      const s = Readable.from([buf]);
      s.statusCode = 200; s.headers = {{}};
      return s;
    }}
  }});
  const lrPath = path.join(game, '.yostar-install', 'last-receipt.json');
  const lr = fs.existsSync(lrPath) ? JSON.parse(fs.readFileSync(lrPath, 'utf8')) : null;
  const committedExists = fs.existsSync(path.join(game, '.yostar-install', 'committed.json'));
  console.log(JSON.stringify({{lr, committedExists}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertFalse(data['committedExists'])
            self.assertIsNotNone(data['lr'])
            self.assertEqual(data['lr']['state'], 'done')
            self.assertEqual(data['lr']['runId'], 'receipt-keep-1')
            self.assertEqual(data['lr']['version'], '1.0.0')

    def test_p0_4th_attempt_404_still_refreshes_and_succeeds_in_catchup(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const path = require('path');
const core = require({json.dumps(str(CORE_JS))});

(async () => {{
  let attempts = 0;
  let refreshCount = 0;
  await core.runDownloadQueue({{
    tasks: [{{name: 'a.bin', target: path.join({json.dumps(tmp)}, 'a.bin'), size: 10}}],
    hosts: ['http://cdn1.local'],
    signal: new AbortController().signal,
    retryBackoffMs: [5, 5, 5],
    offlineProbeDelaysMs: [10, 10],
    probeHost: async () => true,
    onAuthOrMissingRefresh: async () => {{ refreshCount++; return {{hosts: ['http://cdn1.local']}}; }},
    downloadTask: async () => {{
      attempts++;
      if (attempts <= 3) {{
        const e = new Error('network'); e.code = 'ECONNRESET'; throw e;
      }}
      if (attempts === 4) {{
        const e = new Error('network'); e.httpStatus = 404; e.nonNodeError = true; throw e;
      }}
      // Attempt 5 (catch-up round 1) succeeds after refresh on attempt 4.
    }},
    verifyTask: async () => true
  }});
  console.log(JSON.stringify({{attempts, refreshCount}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['refreshCount'], 1)
            self.assertEqual(data['attempts'], 5)

    def test_p0_pre_done_reverify_catches_deleted_skipped_local_file(self):
        with tempfile.TemporaryDirectory() as tmp:
            script = f"""
const fs = require('fs');
const path = require('path');
const {{Readable}} = require('stream');
const install = require({json.dumps(str(INSTALL_JS))});
const pre = require({json.dumps(str(PREDOWNLOAD_JS))});

(async () => {{
  const root = {json.dumps(tmp)};
  const hashBuf = b => String(b.reduce((a, x) => (a + x) >>> 0, 1));
  const keepBuf = Buffer.from('local-keep');
  const dlBuf = Buffer.from('dl-file');

  // 1) install.js: keep.bin deleted during download of Game.exe -> MUST fail with checksum.
  const g1 = path.join(root, 'g1');
  fs.mkdirSync(g1, {{recursive: true}});
  fs.writeFileSync(path.join(g1, 'keep.bin'), keepBuf);
  fs.writeFileSync(path.join(g1, 'game-launcher-config.json'), JSON.stringify({{
    tag: 'AZUPRO_JP', name: 'Game.exe', params: [], version: '1.0.0'
  }}));
  const j1 = path.join(root, 'j1.json'), o1 = path.join(root, 'o1.json');
  fs.writeFileSync(j1, JSON.stringify({{id: 'AZUPRO_JP', exe: 'Game.exe', args: [], process: 'Game.exe', folder: g1, runId: 'v1', parent: process.pid}}));
  await install(j1, o1, {{
    game: async () => ({{game_latest_version: '1.1.0', game_latest_file_path: 'v11', game_start_exe_name: 'Game.exe', game_start_params: []}}),
    manifestUrl: async () => 'http://127.0.0.1/m',
    manifest: async () => ({{source: '/s', file: [
      {{path: 'keep.bin', size: String(keepBuf.length), hash: hashBuf(keepBuf)}},
      {{path: 'Game.exe', size: String(dlBuf.length), hash: hashBuf(dlBuf)}}
    ]}}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async f => hashBuf(fs.readFileSync(f)),
    writeManifest: () => {{}},
    writeConfig: () => {{}},
    requestFn: async () => {{
      if (fs.existsSync(path.join(g1, 'keep.bin'))) fs.unlinkSync(path.join(g1, 'keep.bin'));
      const s = Readable.from([dlBuf]); s.statusCode = 200; s.headers = {{}}; return s;
    }}
  }});
  const r1 = JSON.parse(fs.readFileSync(o1 + '.final', 'utf8'));

  // 2) predownload.js: keep.bin deleted during download of y.bin -> MUST fail with checksum.
  const g2 = path.join(root, 'g2');
  fs.mkdirSync(g2, {{recursive: true}});
  fs.writeFileSync(path.join(g2, 'keep.bin'), keepBuf);
  fs.writeFileSync(path.join(g2, 'game-launcher-config.json'), JSON.stringify({{tag: 'AZUPRO_JP', version: '1.0.0'}}));
  const j2 = path.join(root, 'j2.json'), o2 = path.join(root, 'o2.json');
  fs.writeFileSync(j2, JSON.stringify({{mode: 'download', id: 'AZUPRO_JP', folder: g2, version: '1.1.0', basis: 'v11', runId: 'v2', parent: process.pid}}));
  await pre(j2, o2, {{
    game: async () => ({{game_latest_version: '1.0.0'}}),
    preload: async () => ({{version_type: 1, game_latest_version: '1.1.0', game_latest_file_path: 'v11', size: dlBuf.length}}),
    manifestUrl: async () => 'http://127.0.0.1/m',
    manifest: async () => ({{source: '/s', file: [
      {{path: 'keep.bin', size: String(keepBuf.length), hash: hashBuf(keepBuf)}},
      {{path: 'y.bin', size: String(dlBuf.length), hash: hashBuf(dlBuf)}}
    ]}}),
    domains: async () => ({{primary_cdn: 'http://cdn1.local'}}),
    hash: async f => hashBuf(fs.readFileSync(f)),
    requestFn: async () => {{
      if (fs.existsSync(path.join(g2, 'keep.bin'))) fs.unlinkSync(path.join(g2, 'keep.bin'));
      const s = Readable.from([dlBuf]); s.statusCode = 200; s.headers = {{}}; return s;
    }}
  }});
  const r2 = JSON.parse(fs.readFileSync(o2 + '.final', 'utf8'));

  console.log(JSON.stringify({{r1, r2}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['r1']['state'], 'error')
            self.assertEqual(data['r1']['reason'], 'checksum')
            self.assertEqual(data['r2']['state'], 'error')
            self.assertEqual(data['r2']['reason'], 'checksum')

    def exercise(self, body):
        with tempfile.TemporaryDirectory() as tmp:
            result = run_node(f"""
const fs = require('fs'), path = require('path'), assert = require('assert/strict');
const core = require({json.dumps(str(CORE_JS))});
const install = require({json.dumps(str(INSTALL_JS))});
const pre = require({json.dumps(str(PREDOWNLOAD_JS))});
const root = {json.dumps(tmp)}, stage = path.join(root, '.yostar-install');
const save = (file, data) => fs.writeFileSync(file, JSON.stringify(data));
const read = file => JSON.parse(fs.readFileSync(file, 'utf8'));
const job = {{folder:root, id:'TEST', exe:'Game.exe', args:[], runId:'run', parent:process.pid}};
const target = {{version:'2.0', basis:'v2'}}, cache = pre.getCacheDirectory(root, target);
const cfg = path.join(root, 'game-launcher-config.json');
save(cfg, {{tag:job.id, version:'1.0'}});
const files = [{{path:job.exe, size:'10', hash:'10'}}];
const api = {{
  game:async()=>({{game_latest_version:'2.0',game_latest_file_path:'v2',game_start_exe_name:job.exe,game_start_params:[]}}),
  preload:async()=>({{game_latest_version:'3.0',game_latest_file_path:'v3'}}),
  manifestUrl:async()=>'https://test.invalid/m', manifest:async()=>({{file:files,source:'/s'}}),
  domains:async()=>({{primary_cdn:'https://test.invalid'}}),
  hash:async f=>String(fs.statSync(f).size),
  requestFn:async(_,start)=>Object.assign(require('stream').Readable.from([Buffer.from('0123456789'.slice(start))]),
    {{statusCode:start?206:200,headers:start?{{'content-range':'bytes '+start+'-9/10'}}:{{}}}}),
  writeManifest:(f,v,b,id,items)=>save(f,{{name:id,version:v,basis:b,files:items}}), writeConfig:save
}};
async function run(fn, data=job) {{
  const request=path.join(root,'request'), result=path.join(root,'result');
  save(request,data);
  await fn(request,result,api);
  return read(result+'.final');
}}
(async()=>{{
{body}
console.log('finished');
}})().catch(e=>{{console.error(e); process.exitCode=1;}});
""")
            self.assertEqual(result.strip(), 'finished')

    def test_external_update_wins(self):
        self.exercise(r"""
const req=api.requestFn;
api.requestFn=async (...args)=>{
  save(cfg,{tag:job.id,version:'3.0',name:job.exe});
  save(path.join(root,'manifest.json'),{name:job.id,version:'3.0',files:[{path:job.exe,size:14,hash:'14'}]});
  fs.writeFileSync(path.join(root,job.exe),'newer_external');
  return req(...args);
};
const r=await run(install,{...job,expectedVersion:target.version,expectedBasis:target.basis});
assert.equal(r.reason,'occupied');
assert.equal(read(cfg).version,'3.0');
assert.equal(fs.readFileSync(path.join(root,job.exe),'utf8'),'newer_external');
""")

    def test_preload_external_update(self):
        self.exercise(r"""
const p={...job,version:'3.0',basis:'v3'};
let cfgUsed=0;
const plan=await run(pre,{...p,mode:'plan'});
const prev=api.manifest;
api.manifest=(...a)=>{
  save(cfg,{tag:job.id,version:'3.0',name:job.exe});
  return prev(...a);
};
const req=api.requestFn;
api.requestFn=(...args)=>{
  cfgUsed++;
  return req(...args);
};
const r=await run(pre,{...p,mode:'download',approved:plan});
assert.equal(r.reason,'occupied');
assert.equal(cfgUsed,0);
""")

    def test_late_modified_removal(self):
        self.exercise(r"""
const removed=path.join(root,'outdated.bin');
fs.writeFileSync(removed,'old');
save(path.join(root,'manifest.json'),{name:job.id,version:'1.0',files:[{path:'outdated.bin',size:'3',hash:'3'}]});
const write=api.writeConfig;
api.writeConfig=(...args)=>{
  fs.writeFileSync(removed,'user changed data');
  write(...args);
};
const r=await run(install);
assert.equal(r.reason,'occupied');
assert.equal(fs.readFileSync(removed,'utf8'),'user changed data');
""")

    def test_late_created_target(self):
        self.exercise(r"""
fs.unlinkSync(cfg);
const req=api.requestFn;
api.requestFn=async(...args)=>{
  fs.writeFileSync(path.join(root,job.exe),'my_existing_file');
  return req(...args);
};
const r=await run(install);
assert.equal(r.reason,'occupied');
assert.equal(fs.readFileSync(path.join(root,job.exe),'utf8'),'my_existing_file');
""")

    def test_late_modified_retained_file(self):
        self.exercise(r"""
const oldHash=api.hash;
const p=path.join(root,job.exe);
fs.writeFileSync(p,'0123456789');
const old=path.join(root,'obsolete');
fs.writeFileSync(old,'old');
save(path.join(root,'manifest.json'),{name:job.id,version:'1.0',files:[{path:'obsolete',size:'3',hash:'3'}]});
api.hash=async (f)=>{
  const r=await oldHash(f);
  if(f===old)fs.writeFileSync(p,'other');
  return r;
};
const res=await run(install);
assert.equal(res.reason,'occupied');
assert.equal(read(cfg).version,'1.0');
""")

    def test_no_delete_from_mismatched_manifest(self):
        self.exercise(r"""
const old=path.join(root,'untouched.bin');
fs.writeFileSync(old,'older');
save(path.join(root,'manifest.json'),{name:job.id,version:'3.0',files:[{path:'untouched.bin',size:5,hash:'5'}]});
const x=await run(install);
assert.equal(x.state,'done');
assert(fs.existsSync(old));
""")

    def test_recreated_cache_survives_cleanup(self):
        self.exercise(r"""
job.moveCache=true;
fs.mkdirSync(cache,{recursive:true});
const src=path.join(cache,job.exe+'.tmp');
save(path.join(cache,'..','meta.json'),{...target,id:job.id,manifestHash:'old',trustedPartials:{'game.exe':'old'}});
fs.writeFileSync(src,'0123456789');
const rename=fs.renameSync;
fs.renameSync=(from,to)=>{
  rename(from,to);
  if(from===src)throw Error('interrupted');
};
await run(install);
fs.renameSync=rename;
fs.writeFileSync(src,'XXXXXXXXXX');
api.hash=async f=>fs.readFileSync(f,'utf8')==='0123456789'?'10':'77';
const b=await run(install,{...job,runId:'retry'});
assert.equal(b.state,'done');
assert.equal(fs.readFileSync(src,'utf8'),'XXXXXXXXXX');
pre.clearObsoletePredownloadCaches(root,'2.0',job.id);assert(fs.existsSync(src));
""")

    def test_missing_source_proof_uses_staged_file(self):
        self.exercise(r"""
job.moveCache=true;
fs.mkdirSync(cache,{recursive:true});
const src=path.join(cache,job.exe+'.tmp');
save(path.join(cache,'..','meta.json'),{...target,id:job.id,manifestHash:'old',trustedPartials:{'game.exe':'old'}});
fs.writeFileSync(src,'0123456789');
const rename=fs.renameSync;
fs.renameSync=(from,to)=>{
  rename(from,to);
  if(from===src)throw Error('interrupted');
};
await run(install);
fs.renameSync=rename;
fs.unlinkSync(path.join(cache,'..','meta.json'));
api.domains=async()=>{
  throw Error('unexpected network');
};
api.hash=async f=>fs.readFileSync(f,'utf8')==='0123456789'?'10':'77';
const b=await run(install,{...job,runId:'retry'});
assert.equal(b.state,'done');
assert.equal(read(cfg).version,'2.0');
""")

    def test_writer_must_publish_valid_metadata(self):
        self.exercise(r"""
api.writeConfig=(out,data)=>{
  save(out,{...data,version:'1.3'});
};
const obsolete=pre.getCacheDirectory(root,{version:'1.9',basis:'v19'});
fs.mkdirSync(obsolete,{recursive:true});
save(path.join(obsolete,'..','meta.json'),{version:'1.9',basis:'v19',id:job.id,manifestHash:'old',trustedPartials:{'a.bin':'old'}});
fs.writeFileSync(path.join(obsolete,'a.bin.tmp'),'abc');
const r=await run(install);
assert.equal(r.reason,'manifest');
assert.equal(read(cfg).version,'1.0');
assert(fs.existsSync(obsolete));
""")

    def test_critical_proofs_synced(self):
        self.exercise(r"""
const write=core.writeCriticalJson, seen=[];
core.writeCriticalJson=(file,body,n,durable)=>{
  if(['journal.json','last-receipt.json'].includes(path.basename(file)))seen.push(durable);
  return write(file,body,n,durable);
};
assert.equal((await run(install)).state,'done');
assert.deepEqual(seen,[true,true]);
""")

    def test_invalid_local_version_blocks_both_modes(self):
        self.exercise(r"""
save(cfg,{tag:job.id,version:'3-beta.0',name:job.exe});
const r=await run(install);
assert.equal(r.reason,'version');
assert.equal((await run(pre,{...job,mode:'plan'})).reason,'version');
assert(!fs.existsSync(stage));
""")

    def test_reauthorization_checks_minimum(self):
        self.exercise(r"""
const old=api.game;
let n=0;
api.game=async()=>({...await old(),game_lowest_version:++n>1?'3.0':'1.0'});
const request=api.requestFn;
let m=0;
api.requestFn=async(...a)=>{
  if(++m===1)throw Object.assign(Error('network'),{httpStatus:403});
  return request(...a);
};
const result=await run(install,{...job,expectedVersion:'2.0',expectedBasis:'v2'});
assert.equal(result.reason,'version');
assert.equal(m,1);
""")

    def test_withdrawal_during_reauthorization(self):
        self.exercise(r"""
let calls=0,queries=0;
const preload=api.preload;
api.preload=async()=>++queries===1?preload():null;
api.requestFn=async()=>{calls++;throw Object.assign(Error('network'),{httpStatus:403})};
const r=await run(pre,{...job,mode:'download',version:'3.0',basis:'v3'});
assert.equal(r.reason,'unavailable');
assert.equal(calls,1);
assert.equal(queries,2);
""")

    def test_space_shortfall_reaches_both_receipts(self):
        self.exercise(r"""
const p={...job,version:'3.0',basis:'v3'};
const plan=await run(pre,{...p,mode:'plan'});
assert.equal(plan.volume,String(fs.statSync(root,{bigint:true}).dev));
core.reserveSpace=async()=>{throw Object.assign(Error('space'),{shortfall:12345})};
const a=await run(install);
const b=await run(pre,{...p,mode:'download',approved:plan});
for(const result of [a,b]){
  assert.equal(result.reason,'space');
  assert.equal(result.shortfall,12345);
}
""")

    def test_optional_update_space_failure_preserves_play(self):
        self.exercise(r"""
fs.writeFileSync(path.join(root,job.exe),'older');
const req=api.game;
api.game=async()=>({...await req(),game_lowest_version:'1.0'});
fs.statfsSync=()=>({bavail:1,bsize:1});
const r=await run(install);
assert.equal(r.reason,'space');
assert(!fs.existsSync(path.join(stage,'owner.json')));
assert.equal(read(cfg).version,'1.0');
""")

    def test_preload_cannot_enter_pending_install(self):
        self.exercise(r"""
job.moveCache=true;
const dir=pre.getCacheDirectory(root,{version:'1.8',basis:'old'});
fs.mkdirSync(dir,{recursive:true});
save(path.join(dir,'..','meta.json'),{version:'1.8',basis:'old',id:job.id,manifestHash:'old',trustedPartials:{'game.exe':'old'}});
fs.writeFileSync(path.join(dir,job.exe+'.tmp'),'0123456789');
const rename=fs.renameSync;
fs.renameSync=(from,to)=>{
  rename(from,to);
  if(from.endsWith('.tmp') && from.startsWith(dir))throw Error('interrupted');
};
await run(install);
fs.renameSync=rename;
const p={...job,version:'3.0',basis:'v3'};
const plan=await run(pre,{...p,mode:'plan'});
const d=await run(pre,{...p,mode:'download',approved:plan});
assert.equal(plan.reason,'cache_conflict');
assert.equal(d.reason,'cache_conflict');
""")

    def test_bounded_local_errors(self):
        self.exercise(r"""
api.retryBackoffMs=[0];Math.random=()=>0;
let n=0, q=0; const req=api.requestFn;api.requestFn=(...a)=>{q++;return req(...a)};
api.hash=async(f)=>{
  if(++n<=14)throw Error('read failure');
  return '10';
};
const r=await run(install);
assert.equal(r.reason,'files');
assert.equal(q,1);
assert.equal(n,1);
""")

    def test_before_request_local_failure(self):
        self.exercise(r"""
Math.random=()=>0;
const t={name:'x'}, ac=new AbortController();
let n=0;
await assert.rejects(core.runDownloadQueue({
  tasks:[t],hosts:['https://test.invalid'],signal:ac.signal,retryBackoffMs:[0],
  requestFn:()=>assert.fail('transport called after a local failure'),
  downloadTask:async()=>{
    if(++n===15)ac.abort();
    throw Object.assign(Error('cannot access local file'),{code:'ENAMETOOLONG'});
  },
  verifyTask:async()=>true
}),e=>e.code==='ENAMETOOLONG');
assert.equal(n,1);
assert.equal(t.totalAttempts,0);
""")

    def test_invalid_move_degrades_safely(self):
        self.exercise(r"""
job.moveCache=true;
fs.mkdirSync(cache,{recursive:true});
const src=path.join(cache,job.exe+'.tmp');
save(path.join(cache,'..','meta.json'),{...target,id:job.id,manifestHash:'old',trustedPartials:{'game.exe':'old'}});
fs.writeFileSync(src,'0123456789');
const rename=fs.renameSync;
fs.renameSync=(from,to)=>{
  if(from===src)throw Object.assign(Error('unsupported rename'),{code:'EINVAL'});
  rename(from,to);
};
const r=await run(install);
assert.equal(r.state,'done');
assert.equal(r.movedBytes,0);
assert.equal(r.requiredSpace,10);
""")

    def test_preload_rechecks_prefix_after_domain_lookup(self):
        self.exercise(r"""
const p={...job,version:'3.0',basis:'v3'},dir=pre.getCacheDirectory(root,p),h=core.computeManifestHash(files);
fs.mkdirSync(dir,{recursive:true});
save(path.join(dir,'..','meta.json'),{id:job.id,version:p.version,basis:p.basis,manifestHash:h,trustedPartials:{'game.exe':h}});
const file=path.join(dir,job.exe+'.tmp');
fs.writeFileSync(file,'012345678');
const approved=await run(pre,{...p,mode:'plan'});
let start=-1;
const prev=api.domains;
api.domains=async()=>{
  fs.truncateSync(file,0);
  return prev();
};
const req=api.requestFn;
api.requestFn=(url,offset)=>{
  start=offset;
  return req(url,offset);
};
const r=await run(pre,{...p,mode:'download',approved});
assert.equal(r.reason,'plan_changed');
assert.equal(start,-1);
""")

    def test_preload_full_restart_needs_consent(self):
        self.exercise(r"""
const p={...job,version:'3.0',basis:'v3'},dir=pre.getCacheDirectory(root,p),h=core.computeManifestHash(files);
fs.mkdirSync(dir,{recursive:true});
save(path.join(dir,'..','meta.json'),{id:job.id,version:p.version,basis:p.basis,manifestHash:h,trustedPartials:{'game.exe':h}});
const file=path.join(dir,job.exe+'.tmp');
fs.writeFileSync(file,'012345678');
const approved=await run(pre,{...p,mode:'plan'});
let start=-1;
const req=api.requestFn;
api.requestFn=(url,offset)=>{
  start=offset;
  return req(url,0);
};
const r=await run(pre,{...p,mode:'download',approved});
assert.equal(r.reason,'plan_changed');
assert.equal(fs.readFileSync(file,'utf8'),'012345678');
const updated=await run(pre,{...p,mode:'plan'});
assert.equal(updated.remainingDownloadSize,10);
const done=await run(pre,{...p,mode:'download',approved:updated});
assert.equal(done.state,'done');assert.equal(done.networkBytes,10);assert.equal(start,0);
""")

    def test_recovery_rebuild_is_explicit(self):
        self.exercise(r"""
const file=path.join(root,'job'),open=(opts)=>core.openRecovery(file,opts,'a',10);
const a=open(job);a.block(null,50000);fs.appendFileSync(a.file,'\ninvalid\n');
assert.throws(()=>open({...job,runId:'reject'}),/recovery/);
const b=open({...job,runId:'fix',retryRun:'reject'});
assert(b.delay()>40000);assert(fs.readdirSync(root).some(n=>n.includes('.damaged-')));
fs.writeFileSync(b.file,'{"schema":');
assert.throws(()=>open(job),/recovery/);assert.equal(open({...job,retryRun:job.runId}).used({name:'x'}),0);
""")

    def test_no_header_429_blocks_next_file(self):
        self.exercise(r"""
let calls=0;
const ctrl=new AbortController();
const t=[{name:'a'},{name:'b'}];
await assert.rejects(core.runDownloadQueue({
  tasks:t,hosts:['https://test.invalid'],maxConcurrency:1,signal:ctrl.signal,
  downloadTask:async()=>{calls++;throw Object.assign(Error('network'),{httpStatus:429})},
  verifyTask:async()=>true,
  onStateChange:(st,at)=>{
    if(st==='waiting'){
      assert(at-Date.now()>4000);
      ctrl.abort();
    }
  }
}),/paused/);
assert.equal(calls,1);
assert(core.spaceMargin(100)>core.spaceMargin(1));
""")

    def test_manifest_windows_paths_work_twice(self):
        self.exercise(r"""
files.push({path:'data\\a.bin',size:'10',hash:'10'});
const a=await run(install),b=await run(install,{...job,runId:'second'});
assert.equal(a.state,'done');
assert.equal(b.state,'done');
""")

    def test_file_to_tree(self):
        self.exercise(r"""
const p=path.join(root,'data');
fs.writeFileSync(p,'0123456789');
save(path.join(root,'manifest.json'),{name:job.id,version:'1.0',files:[{path:'data',size:'10',hash:'10'}]});
files.push({path:'data/a',size:'10',hash:'10'});
const r=await run(install);
assert.equal(r.state,'done');
assert(fs.existsSync(path.join(p,'a')));
""")

    def test_tree_to_file(self):
        self.exercise(r"""
const p=path.join(root,'data');
fs.mkdirSync(p);
fs.writeFileSync(path.join(p,'part'),'0123456789');
save(path.join(root,'manifest.json'),{name:job.id,version:'1.0',files:[{path:'data/part',size:10,hash:'10'}]});
files.push({path:'data',size:10,hash:'10'});
const res=await run(install);
assert.equal(res.state,'done');
assert(fs.statSync(p).isFile());
assert(!fs.existsSync(path.join(stage,'committed.json')));
""")

    def test_tree_with_user_data_stays_intact(self):
        self.exercise(r"""
const p=path.join(root,'data');
fs.mkdirSync(p);
fs.writeFileSync(path.join(p,'part'),'0123456789');
save(path.join(root,'manifest.json'),{name:job.id,version:'1.0',files:[{path:'data/part',size:10,hash:'10'}]});
files.push({path:'data',size:10,hash:'10'});
fs.writeFileSync(path.join(p,'notes'),'private');
const res=await run(install);
assert.equal(res.state,'error');
assert.equal(fs.readFileSync(path.join(p,'notes'),'utf8'),'private');
""")

    def test_rollback_tree_migration(self):
        self.exercise(r"""
const p=path.join(root,'data');
fs.mkdirSync(p);
fs.writeFileSync(path.join(p,'part'),'0123456789');
save(path.join(root,'manifest.json'),{name:job.id,version:'1.0',files:[{path:'data/part',size:10,hash:'10'}]});
files.push({path:'data',size:10,hash:'10'});
const rename=fs.renameSync;
fs.renameSync=(from,to)=>{
  if(from===cfg)throw Error('break');
  rename(from,to);
};
const res=await run(install);
assert.equal(res.state,'error');
assert.equal(fs.readFileSync(path.join(p,'part'),'utf8'),'0123456789');
fs.renameSync=rename;assert.equal((await run(install)).state,'done');
""")

    def test_cleanup_only_known_stage(self):
        self.exercise(r"""
const extra={path:'extra.bin',size:'10',hash:'10'};
files.push(extra);
const write=api.writeConfig;
api.writeConfig=()=>{throw Error('interrupted')};
assert.equal((await run(install)).state,'error');
const kept=path.join(stage,'new','keep.me');
fs.writeFileSync(kept,'user');
files.pop(); api.writeConfig=write;
const r=await run(install,{...job,runId:'next'});
assert.equal(r.state,'done');
assert(!fs.existsSync(path.join(stage,'new','extra.bin')));
assert.equal(fs.readFileSync(kept,'utf8'),'user');
""")

    def test_replan_keeps_cleanup_evidence_without_reusing_old_prefix(self):
        self.exercise(r"""
fs.mkdirSync(path.join(stage,'new'),{recursive:true});
const stale=path.join(stage,'new','retired.bin');
fs.writeFileSync(stale,'old');
save(path.join(stage,'owner.json'),job.id);
save(path.join(stage,'target.json'),{id:job.id,version:'1.1',basis:'old'});
save(path.join(stage,'staged.json'),{id:job.id,owned:[{name:'retired.bin',token:core.fileToken(stale)}]});
const disk=fs.statfsSync;
fs.statfsSync=()=>({bavail:1,bsize:1});
assert.equal((await run(install)).reason,'space');
assert(!fs.existsSync(path.join(stage,'target.json')));
assert(fs.existsSync(stale));
fs.statfsSync=disk;
assert.equal((await run(install)).state,'done');
assert(!fs.existsSync(stale));
""")

    def test_limiter_fifo_downshift_and_cancel(self):
        self.exercise("""
const bucket=new pre.TokenBucketLimiter(64);
const stop=new AbortController(), order=[];
const requests=[0,1,2,3].map(i=>bucket.consume(65536,i===1?stop.signal:null,true)
  .then(bytes=>{order.push(i);return bytes;}));
bucket.setLimitKb(1);
stop.abort();
await assert.rejects(requests[1],/paused/);
assert.deepEqual(await Promise.all([requests[0],requests[2],requests[3]]),[256,256,256]);
assert.deepEqual(order,[0,2,3]);
assert.equal(bucket.timer,null);
""")

    def test_rollback_mid_commit_with_untouched_config_and_retry(self):
        self.exercise("""
const exe=path.join(root,job.exe), manifest=path.join(root,'manifest.json');
fs.writeFileSync(exe,'old');
save(manifest,{name:job.id,files:[]});
const rename=fs.renameSync;
let hit=0;
fs.renameSync=(a,b)=>{
  if(a===manifest && !hit++) throw Object.assign(Error('locked'),{code:'EPERM'});
  rename(a,b);
};
assert.equal((await run(install)).reason,'access');
assert.equal(hit,1);
assert.equal(fs.readFileSync(exe,'utf8'),'old');
assert.equal(read(cfg).version,'1.0');
assert(!fs.existsSync(path.join(stage,'journal.json')));
assert.equal((await run(install)).state,'done');
assert.equal(read(cfg).version,'2.0');
""")

    def test_legacy_missing_backup_and_foreign_cleanup_are_read_only(self):
        self.exercise("""
fs.mkdirSync(stage);
save(path.join(stage,'idle.json'),job.id);
const file=path.join(root,job.exe), journal=path.join(stage,'journal.json');
fs.writeFileSync(file,'only-copy');
save(journal,[{name:job.exe}]);
assert.equal((await run(install)).reason,'path');
assert.equal(fs.readFileSync(file,'utf8'),'only-copy');
assert(fs.existsSync(journal));
assert(fs.existsSync(path.join(stage,'idle.json')));
fs.unlinkSync(journal);
save(path.join(stage,'pending-cleanup.json'),{id:'other'});
assert.equal((await run(install)).reason,'path');
assert.equal(read(path.join(stage,'pending-cleanup.json')).id,'other');
""")

    def test_durable_receipt_failure_keeps_committed_journal(self):
        self.exercise("""
const rename=fs.renameSync;
fs.renameSync=(a,b)=>{
  if(b.endsWith('last-receipt.json')) throw Error('receipt refused');
  rename(a,b);
};
assert.equal((await run(install)).state,'done');
assert.equal(read(path.join(stage,'committed.json')).runId,job.runId);
""")

    def test_move_fallback_reserves_copy_and_external_source_survives_failure(self):
        self.exercise("""
job.moveCache=true;
fs.mkdirSync(cache,{recursive:true});
const src=path.join(cache,job.exe+'.tmp');
save(path.join(cache,'..','meta.json'),{...target,id:job.id,manifestHash:'m',trustedPartials:{'game.exe':'m'}});
fs.writeFileSync(src,'0123456789');
const rename=fs.renameSync;
fs.renameSync=(from,to)=>{
  if(from===src)throw Object.assign(Error('cross-device'),{code:'EXDEV'});
  rename(from,to);
};
fs.statfsSync=()=>({bavail:9,bsize:1});
const short=await run(install);
assert.equal(short.reason,'space');
assert.equal(short.requiredSpace,10);
assert.equal(fs.readFileSync(src,'utf8'),'0123456789');
fs.statfsSync=()=>({bavail:10,bsize:1});
const done=await run(install);
assert.equal(done.state,'done');
assert.equal(done.movedBytes,0);
assert.equal(done.reuseBytes,10);
""")

    def test_formal_handoff_network_delta_and_cleanup(self):
        self.exercise("""
const old={version:'1.6.2',basis:'pre'};
const dir=pre.getCacheDirectory(root,old);
fs.mkdirSync(dir,{recursive:true});
const owned={};
for(const name of [job.exe,'B','C','D','E']){
  fs.writeFileSync(path.join(dir,name+'.tmp'),name==='D'?'xxxxxxxxxx':'0123456789');
  owned[name]='owner';
}
save(path.join(dir,'..','meta.json'),{...old,id:job.id,manifestHash:'owner',trustedPartials:owned});
for(const name of ['B','C','D','F']) files.push({path:name,size:'10',hash:'10'});
api.hash=async f=>fs.readFileSync(f,'utf8')==='0123456789'?'10':'0';
const request=api.requestFn, hits=[];
api.requestFn=(url,start)=>{hits.push(path.basename(url));return request(url,start);};
const done=await run(install);
assert.equal(done.state,'done');
assert.deepEqual(hits.sort(),['D','F']);
assert.equal(done.downloadSize,20);
assert.equal(done.reuseBytes,30);
assert.equal(done.cleanedBytes,50);
assert(!fs.existsSync(path.join(root,'E')));
assert(!fs.existsSync(dir));
""")

    def test_committed_move_is_not_reversed_on_recovery(self):
        self.exercise("""
job.moveCache=true;
fs.mkdirSync(cache,{recursive:true});
save(path.join(cache,'..','meta.json'),{...target,id:job.id,manifestHash:'m',trustedPartials:{'game.exe':'m'}});
fs.writeFileSync(path.join(cache,job.exe+'.tmp'),'0123456789');
const unlink=fs.unlinkSync;
fs.unlinkSync=file=>{
  if(path.basename(file)==='imports.json')throw Object.assign(Error('locked'),{code:'EBUSY'});
  unlink(file);
};
assert.equal((await run(install)).state,'done');
assert(fs.existsSync(path.join(stage,'imports.json')));
fs.unlinkSync=unlink;
api.domains=async()=>{throw Error('unexpected network');};
assert.equal((await run(install,{...job,runId:'next'})).state,'done');
assert(!fs.existsSync(path.join(stage,'imports.json')));
assert.equal(fs.readFileSync(path.join(root,job.exe),'utf8'),'0123456789');
""")

    def test_offline_finish_validates_receipt_and_releases_pending_cleanup(self):
        self.exercise("""
const rename=fs.renameSync;
fs.renameSync=(from,to)=>{
  if(path.basename(to)==='idle.json') throw Object.assign(Error('busy'),{code:'EBUSY'});
  rename(from,to);
};
assert.equal((await run(install)).state,'done');
fs.renameSync=rename;
api.game=async()=>{throw Error('unexpected network')};
const finish={...job,mode:'finish',version:'2.0',commitRun:job.runId};
assert.equal((await run(install,{...finish,commitRun:'other'})).reason,'path');
assert(fs.existsSync(path.join(stage,'pending-cleanup.json')));
assert.equal((await run(install,finish)).state,'done');
assert(!fs.existsSync(path.join(stage,'owner.json')));
assert(!fs.existsSync(path.join(stage,'pending-cleanup.json')));
assert.equal(read(cfg).version,'2.0');
""")

    def test_finish_imports_only_after_matching_install(self):
        self.exercise("""
job.moveCache=true;
fs.mkdirSync(cache,{recursive:true});
save(path.join(cache,'..','meta.json'),{...target,id:job.id,manifestHash:'m',trustedPartials:{'game.exe':'m'}});
fs.writeFileSync(path.join(cache,job.exe+'.tmp'),'0123456789');
const unlink=fs.unlinkSync;
fs.unlinkSync=f=>{if(path.basename(f)==='imports.json')throw Error('busy');unlink(f);};
assert.equal((await run(install)).state,'done');
fs.unlinkSync=unlink;
const finish={...job,mode:'finish',version:'2.0',commitRun:job.runId};
const log=path.join(stage,'imports.json'), data=read(log);
save(log,{...data,root:path.dirname(root)});
assert.equal((await run(install,finish)).reason,'path');
save(log,data);
assert.equal((await run(install,finish)).state,'done');
assert(!fs.existsSync(log));
assert.equal(fs.readFileSync(path.join(root,job.exe),'utf8'),'0123456789');
""")

    def test_import_damage_isolated_and_only_missing_file_requested(self):
        self.exercise("""
job.moveCache=true;
files.push({path:'keep.bin',size:'10',hash:'10'});
fs.mkdirSync(cache,{recursive:true});
save(path.join(cache,'..','meta.json'),{...target,id:job.id,manifestHash:'m',trustedPartials:{'game.exe':'m','keep.bin':'m'}});
const src=path.join(cache,job.exe+'.tmp');
fs.writeFileSync(src,'0123456789');
fs.writeFileSync(path.join(cache,'keep.bin.tmp'),'0123456789');
const rename=fs.renameSync,request=api.requestFn,requests=[];
api.requestFn=(url,start)=>{requests.push([path.basename(url),start]);return request(url,start);};
fs.renameSync=(from,to)=>{
  rename(from,to);
  if(from===src){fs.truncateSync(to,3);throw Error('interrupted');}
};
assert.equal((await run(install)).state,'error');
fs.renameSync=rename;
assert.equal((await run(install,{...job,runId:'retry'})).state,'done');
assert.deepEqual(requests,[[job.exe,0]]);
assert(fs.readdirSync(stage).some(name=>name.startsWith('preserved-')));
assert.equal(fs.readFileSync(path.join(root,job.exe),'utf8'),'0123456789');
""")

    def test_import_skips_duplicate_hash_but_still_verifies_before_commit(self):
        self.exercise("""
job.moveCache=true;
fs.mkdirSync(cache,{recursive:true});
save(path.join(cache,'..','meta.json'),{...target,id:job.id,manifestHash:'m',trustedPartials:{'game.exe':'m'}});
fs.writeFileSync(path.join(cache,job.exe+'.tmp'),'0123456789');
const hashes=[],hash=api.hash;
api.hash=async file=>{hashes.push(path.basename(file));return hash(file);};
assert.equal((await run(install)).state,'done');
assert.deepEqual(hashes,[job.exe+'.tmp',job.exe]);
""")

    def test_preload_rechecks_manifest_and_confirmed_remaining_bytes(self):
        self.exercise("""
const opts={...job,version:'3.0',basis:'v3'};
const approved=await run(pre,{...opts,mode:'plan'});
assert.equal(approved.remainingDownloadSize,10);
assert.equal(approved.cachedBytes,0);
assert.equal(approved.manifestHash,core.computeManifestHash(files));
let calls=0;
const request=api.requestFn;
api.requestFn=(...args)=>{calls++;return request(...args);};
const download=plan=>run(pre,{...opts,mode:'download',approved:plan});
files.push({path:'extra.bin',size:'10',hash:'10'});
assert.equal((await download(approved)).reason,'plan_changed');
files.pop();
files[0].hash='11';
assert.equal((await download(approved)).reason,'plan_changed');
files[0].hash='10';
assert.equal((await download({...approved,remainingDownloadSize:5})).reason,'plan_changed');
assert.equal((await download({...approved,requiredSpace:9})).reason,'plan_changed');
assert.equal(calls,0);
assert.equal((await download(approved)).state,'done');
assert.equal(calls,1);
""")

    def test_changed_release_requires_new_confirmation(self):
        self.exercise("""
job.expectedVersion='1.5';
assert.equal((await run(install)).reason,'version');
assert.equal(read(cfg).version,'1.0');
assert(!fs.existsSync(stage));
fs.mkdirSync(stage);
save(path.join(stage,'idle.json'),job.id);
job.expectedVersion='2.0';
job.expectedBasis='earlier';
assert.equal((await run(install)).reason,'version');
assert.deepEqual(fs.readdirSync(stage),['idle.json']);
assert.equal(read(cfg).version,'1.0');
""")

    def test_move_import_recovers_after_interrupted_rename(self):
        self.exercise("""
job.moveCache=true;
fs.mkdirSync(cache,{recursive:true});
const source=path.join(cache,job.exe+'.tmp');
save(path.join(cache,'..','meta.json'),{...target,id:job.id,manifestHash:'old',trustedPartials:{'game.exe':'old'}});
fs.writeFileSync(source,'0123456789');
const rename=fs.renameSync;
fs.renameSync=(src,dst)=>{
  rename(src,dst);
  if(src===source) throw Error('interrupted');
};
assert.equal((await run(install)).state,'error');
assert(fs.existsSync(path.join(stage,'imports.json')));
fs.renameSync=rename;
const game=api.game;
api.game=async()=>{assert(fs.existsSync(source));return game();};
const hash=api.hash;let hashes=0;
api.hash=async f=>{hashes++;return hash(f);};
const done=await run(install,{...job,folder:process.platform==='win32'?root.toUpperCase():root});
assert.equal(hashes,2);
assert.equal(done.state,'done');
assert.equal(done.movedBytes,10);
assert.equal(done.requiredSpace,0);
assert.equal(done.networkBytes,0);
assert(!fs.existsSync(path.join(stage,'imports.json')));
assert.equal(fs.readFileSync(path.join(root,job.exe),'utf8'),'0123456789');
""")

    def test_cross_release_only_reuses_verified_complete_files(self):
        self.exercise("""
function candidate(version,basis,bytes,id=job.id){
  const dir=pre.getCacheDirectory(root,{version,basis});
  fs.mkdirSync(dir,{recursive:true});
  save(path.join(dir,'..','meta.json'),{id,version,basis});
  fs.writeFileSync(path.join(dir,job.exe+'.tmp'),bytes);
  return dir;
}
const earlier=candidate('1.9','beta','0123456789');
candidate('2.0','other','xxxxxxxxxx');
candidate('2.0','v2','01234');
candidate('1.99','foreign','0123456789','OTHER');
candidate('3.0','future','0123456789');
let reads=0;
api.hash=async f=>{
  if(f.startsWith(earlier))reads++;
  return fs.readFileSync(f,'utf8')==='0123456789'?'10':'0';
};
api.domains=async()=>{throw Error('unexpected network');};
assert.equal((await run(install)).state,'done');
assert.equal(reads,1);
assert.equal(fs.readFileSync(path.join(root,job.exe),'utf8'),'0123456789');
""")

    def test_shrinking_cache_cannot_replace_longer_formal_prefix(self):
        self.exercise("""
const meta={...target,id:job.id,manifestHash:core.computeManifestHash(files)};
meta.trustedPartials={'game.exe':meta.manifestHash};
fs.mkdirSync(path.join(stage,'new'),{recursive:true});
save(path.join(stage,'owner.json'),job.id);
save(path.join(stage,'target.json'),meta);
fs.writeFileSync(path.join(stage,'new',job.exe),'01234');
fs.mkdirSync(cache,{recursive:true});
save(path.join(cache,'..','meta.json'),meta);
const src=path.join(cache,job.exe+'.tmp');
fs.writeFileSync(src,'01234567');
let hit=0, offset=-1;
const copy=fs.copyFileSync, request=api.requestFn;
fs.copyFileSync=(from,...args)=>{
  if(from===src){hit++;fs.truncateSync(src,2);}
  copy(from,...args);
};
api.requestFn=(url,start)=>{offset=start;return request(url,start);};
assert.equal((await run(install)).state,'done');
assert.equal(hit,1);
assert.equal(offset,5);
""")

    def test_empty_files_need_no_cdn_in_either_mode(self):
        self.exercise("""
fs.writeFileSync(path.join(root,job.exe),'0123456789');
files.push({path:'empty',size:'0',hash:'0'});
let calls=0;
api.domains=async()=>{calls++;throw Error('unexpected CDN request');};
assert.equal((await run(pre,{...job,mode:'download'})).state,'done');
assert.equal(fs.statSync(path.join(pre.getCacheDirectory(root,{version:'3.0',basis:'v3'}),'empty.tmp')).size,0);
files.push({path:'another',size:'0',hash:'0'});
assert.equal((await run(install)).state,'done');
assert.equal(fs.statSync(path.join(root,'another')).size,0);
assert.equal(calls,0);
""")

    def test_late_cache_owner_and_mixed_contents_are_protected(self):
        self.exercise("""
const next={version:'3.0',basis:'v3'};
const dir=pre.getCacheDirectory(root,next), meta=path.join(dir,'..','meta.json');
api.domains=async()=>{
  fs.mkdirSync(dir,{recursive:true});
  save(meta,{...next,id:'other'});
  return {primary_cdn:'https://test.invalid'};
};
assert.equal((await run(pre,{...job,mode:'download'})).reason,'cache_conflict');
assert.equal(read(meta).id,'other');
save(meta,{...next,id:job.id,manifestHash:'old',trustedPartials:{'game.exe':'old'}});
fs.writeFileSync(path.join(dir,'notes.tmp'),'personal');
fs.writeFileSync(path.join(dir,'game.exe.tmp'),'owned');
pre.clearObsoletePredownloadCaches(root,'3.0',job.id);
assert.equal(fs.readFileSync(path.join(dir,'notes.tmp'),'utf8'),'personal');
assert(!fs.existsSync(path.join(dir,'game.exe.tmp')));
""")

    def test_completion_rechecks_cache_hits_without_network(self):
        self.exercise("""
const exe=path.join(root,job.exe), data=path.join(root,'data.bin');
files.push({path:'data.bin',size:1,hash:1});
fs.writeFileSync(exe,'0123456789');
fs.writeFileSync(data,'x');
api.hash=async file=>{
  if(file===data && fs.existsSync(exe))fs.unlinkSync(exe);
  return String(fs.statSync(file).size);
};
api.domains=async()=>{throw Error('unexpected CDN lookup');};
assert.equal((await run(pre)).reason,'checksum');
""")

    def test_manifest_replan_is_bounded_in_both_modes(self):
        for worker in ('install', 'pre'):
            with self.subTest(worker=worker):
                self.exercise("const worker=" + worker + ";"+"""
const request=api.requestFn, seen=[];
let manifests=0;
api.manifest=async()=>++manifests===1 ?
  {source:'/old',file:[{path:job.exe,hash:'20',size:20}]} :
  {source:'/new',file:[{path:'/Game.exe',hash:'10',size:10,extra:'kept'}]};
api.requestFn=async(url,start)=>{
  seen.push(new URL(url).pathname);
  if(seen.length===1)throw Object.assign(Error('network'),{httpStatus:403});
  return request(url,start);
};
assert.equal((await run(worker)).state,'done');
assert.deepEqual(seen,['/old/Game.exe','/new/Game.exe']);
if(worker===install)assert.equal(read(path.join(root,'manifest.json')).files[0].extra,'kept');
manifests=0;
api.manifest=async()=>({source:'/another',file:[{path:job.exe,hash:'20',size:20+(++manifests)}]});
api.requestFn=async()=>{throw Object.assign(Error('network'),{httpStatus:404});};
assert.equal((await run(worker)).reason,'manifest');
assert.equal(manifests,3);
""")

    def test_range_rejection_preserves_prefix_and_only_tries_one_full_body(self):
        self.exercise("""
fs.mkdirSync(path.join(stage,'new'),{recursive:true});
save(path.join(stage,'owner.json'),job.id);
save(path.join(stage,'target.json'),{id:job.id,...target,manifestHash:core.computeManifestHash(files)});
const file=path.join(stage,'new',job.exe), starts=[], request=api.requestFn;
fs.writeFileSync(file,'01234');
api.retryBackoffMs=[0];
api.requestFn=async(url,start)=>{
  starts.push(start);
  assert.equal(fs.readFileSync(file,'utf8'),'01234');
  if(starts.length===4)return request(url,start);
  return {statusCode:416,headers:{'content-range':'bytes */10'},destroy(){}};
};
assert.equal((await run(install)).reason,'manifest');
assert.deepEqual(starts,[5,0]);
assert.equal(fs.readFileSync(file,'utf8'),'01234');
assert.equal((await run(install)).state,'done');
assert.deepEqual(starts,[5,0,5,0]);
assert.equal(fs.readFileSync(path.join(root,job.exe),'utf8'),'0123456789');
""")

    def test_same_private_diagnostics_for_both_download_modes(self):
        self.exercise("""
for(const worker of [pre,install]){
  for(const [code,reason] of [['ECONNRESET','network'],['EPERM','access'],['EIO','files']]){
    api.game=async()=>{throw Object.assign(Error('private/path?token=secret'),{code,syscall:'read'});};
    const original=core.retryMetadata;
    core.retryMetadata=(fn,sig)=>original(fn,sig,{attempts:1});
    const result=await run(worker);
    core.retryMetadata=original;
    assert.equal(result.reason,reason);
    assert.equal(result.detail,'phase=checking code='+code+' op=read');
    assert(!JSON.stringify(result).includes('secret'));
  }
}
""")

    def test_per_file_cdn_order_for_formal_and_predownload(self):
        for worker in ('install', 'pre'):
            with self.subTest(worker=worker):
                self.exercise("const worker=" + worker + ";" + """
files.push({...files[0],path:'other.bin'});
const request=api.requestFn, attempts=[], other=[];
api.domains=async()=>({primary_cdn:'https://main.invalid',back_up_cdn:'https://backup.invalid'});
api.retryBackoffMs=[0];
api.offlineProbeDelaysMs=[1];
api.probeHost=async()=>true;
api.requestFn=async(url,start)=>{
  const {hostname,pathname}=new URL(url);
  const seen=pathname.endsWith(job.exe)?attempts:other;
  seen.push(hostname.split('.')[0]);
  if(seen===attempts && seen.length<10)throw Object.assign(Error('network'),{code:'ECONNRESET'});
  return request(url,start);
};
const result=await run(worker);
assert.deepEqual(other,['main']);
assert.deepEqual(attempts,['main','main','main','main','backup','backup','backup','main','main','main']);
assert.equal(result.state,'done');
""")

    def test_persistent_attempts_waits_and_explicit_retry(self):
        self.exercise("""
const file=path.join(root,'job'), task={name:job.exe,totalAttempts:0};
const open=(setup,hash='a')=>core.openRecovery(file,setup,hash,10);
const a=open(job);
for(let i=0;i<4;i++){a.reserve(task);task.totalAttempts++;}
const other={...job,runId:'second'};
fs.appendFileSync(a.file,'["torn');
assert.equal(open(other).used(task),4);
assert.equal(open(other,'b').used(task),0);
const b=open(other);
b.block('https://main.invalid/path?secret=1',50000);
b.block(null,70000);
for(let i=4;i<10;i++){b.reserve(task);task.totalAttempts++;}
b.progress(5,task,5);
b.save('exhausted');
assert.equal(read(b.file).offsets[0][1],5);
assert(!fs.readFileSync(b.file,'utf8').includes('secret'));
assert.equal(open({...job,retryRun:'stale'}).used(task),10);
const restarted=open({...other,retryRun:job.runId});
assert.equal(restarted.used(task),10);
restarted.save('exhausted');
const explicit=open({...job,retryRun:other.runId});
assert.equal(explicit.used(task),0);
assert(explicit.delay()>60000);
assert(explicit.delay('https://main.invalid')>40000);
save(explicit.file,{schema:99});
assert.throws(()=>open(job),/files/);
assert.equal(read(explicit.file).schema,99);
""")

    def test_cdn_order_resumes_from_request_count_and_stops_at_ten(self):
        self.exercise("""
const seen=[], task={name:'Game.exe'};
await assert.rejects(core.runDownloadQueue({
  tasks:[task], hosts:['main','backup'], retryBackoffMs:[0],
  session:{attempts:new Map([['game.exe',3]])},
  downloadTask:async(_,host)=>{seen.push(host);throw Error('checksum');},
  verifyTask:async()=>true
}),/checksum/);
assert.deepEqual(seen,['main','backup','backup','backup','main','main','main']);
assert.equal(task.totalAttempts,10);
""")

    def test_retry_after_scope_and_tenth_failure(self):
        self.exercise("""
const hosts=['primary','backup'], seen=[];
const queue={hosts,retryBackoffMs:[0],offlineBudgetMs:50,verifyTask:async()=>true};
await core.runDownloadQueue({...queue,tasks:[{name:'x'}],downloadTask:async(_,host)=>{
  seen.push(host);
  if(host==='primary')throw Object.assign(Error('network'),{httpStatus:503,retryAfterMs:3600000});
}});
assert.deepEqual(seen,hosts);
let calls=0,refreshes=0;
await assert.rejects(core.runDownloadQueue({...queue,tasks:[{name:'x',totalAttempts:9}],
  onAuthOrMissingRefresh:async()=>{refreshes++;},
  downloadTask:async()=>{calls++;throw Object.assign(Error('network'),{httpStatus:404});}
}),/manifest/);
assert.equal(calls,1);
assert.equal(refreshes,0);
const pause=new AbortController(), begin=Date.now();
let retryAt=0;
await assert.rejects(core.runDownloadQueue({...queue,tasks:[{name:'y'}],signal:pause.signal,
  onStateChange:(state,at)=>{if(state==='waiting')retryAt=at;},
  offlineBudgetMs:10000, downloadTask:async()=>{
    setTimeout(()=>pause.abort(),20);
    throw Object.assign(Error('network'),{httpStatus:429,retryAfterMs:5000,isRateLimit:true});
  }
}),/paused/);
assert(retryAt>=begin+4900);
""")

    def test_probe_deadline_and_limit_acknowledgement(self):
        self.exercise("""
let calls=0,probes=0;
await assert.rejects(core.runDownloadQueue({
  tasks:[{name:'x'}], hosts:['a','b'], offlineBudgetMs:40, offlineProbeDelaysMs:[1], retryBackoffMs:[0],
  downloadTask:async()=>{calls++;throw Object.assign(Error('network'),{code:'ECONNRESET'});},
  verifyTask:async()=>true, probeHost:async(_,sig,ms)=>{
    probes++;
    assert(ms<=40);
    return new Promise(()=>{});
  }
}),e=>e.offlineExhausted);
assert.equal(calls,5); // Four primary requests, then the first backup failure confirms the outage.
assert.equal(probes,1);
const limit=path.join(root,'request.limit'), ack=limit+'.ack';
const sleep=ms=>new Promise(resolve=>setTimeout(resolve,ms));
const game=api.game;
let actual;
api.game=async()=>{
  fs.writeFileSync(limit,'2:100000');
  for(let i=0;i<40&&!fs.existsSync(ack);i++)await sleep(50);
  fs.writeFileSync(limit,'1:22');
  await sleep(400);
  actual=read(ack);
  return game();
};
assert.equal((await run(pre)).state,'done');
assert.deepEqual(actual,{runId:job.runId,appliedLimitSeq:2,appliedLimitKb:99999});
""")

    def test_coordinator_pipe_failure_produces_component_error(self):
        self.exercise("""
const net=require('net'), original=net.connect;
net.connect=()=>{
  const socket=new (require('stream').PassThrough)();
  process.nextTick(()=>socket.destroy(Object.assign(Error('denied'),{code:'EPERM'})));
  return socket;
};
try{
  for(const fn of [pre,install]){
    const result=await run(fn,{...job,protocol:1,runId:'e'.repeat(32)});
    assert.equal(result.state,'error');
    assert.equal(result.reason,'provider');
    assert.equal(result.protocol,1);
  }
}finally{net.connect=original}
""")

    def test_commands_are_bound_to_the_current_run_and_acknowledged(self):
        self.exercise("""
const pause=path.join(root,'request.pause'), ctl=new AbortController();
const current={...job,protocol:1,runId:'e'.repeat(32)};
const msg={protocol:1,runId:current.runId,op:'pause',seq:1};
for(const invalid of [{runId:'old'},{op:'limit'},{seq:2},{protocol:0}]){
  save(pause,{...msg,...invalid});
  assert.equal(core.checkPause(pause,current,ctl),false);
}
assert(!ctl.signal.aborted);
save(pause,msg);
for(let i=0;i<2;i++){
  assert(core.checkPause(pause,current,ctl));
  assert.deepEqual(read(pause+'.ack'),{protocol:1,runId:current.runId,seq:1,state:'received'});
  fs.unlinkSync(pause+'.ack');
}
assert(ctl.signal.aborted);
assert.equal((await run(pre,{...current,mode:'plan',protocol:99})).reason,'provider');
""")

    def test_exhausted_budget_and_cancelled_metadata_never_restart(self):
        self.exercise("""
let calls=0;
await assert.rejects(core.runDownloadQueue({
  tasks:[{name:'x',totalAttempts:10}],hosts:['https://test.invalid'],
  downloadTask:async()=>{calls++;},verifyTask:async()=>true
}));
assert.equal(calls,0);
const controller=new AbortController();
await assert.rejects(core.retryMetadata(async()=>{controller.abort();return 123;},controller.signal),/paused/);
const blocked=new AbortController();
const waiting=core.retryMetadata(()=>new Promise(()=>{}),blocked.signal);
blocked.abort();
await assert.rejects(waiting,/paused/);
await assert.rejects(core.retryMetadata(async()=>{
  throw {response:{status:429,headers:{'retry-after':'7200'}}};
},null,{attempts:1}),e=>e.rateLimitExceeded && e.retryAfterMs===7200000);
""")


if __name__ == '__main__':
    unittest.main()
