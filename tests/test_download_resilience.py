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

  // After 150ms, restore network connectivity.
  setTimeout(() => {{ online = true; }}, 150);

  await core.runDownloadQueue({{
    tasks,
    hosts: ['http://cdn1.local', 'http://cdn2.local'],
    signal: new AbortController().signal,
    retryBackoffMs: [20, 40],
    offlineProbeDelaysMs: [40, 40],
    offlineBudgetMs: 5000,
    onStateChange: st => states.push(st),
    probeHost: async () => online,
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

  console.log(JSON.stringify({{states, attemptCount: attempts.length, aOk: fs.existsSync(tasks[0].target), bOk: fs.existsSync(tasks[1].target)}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertTrue(data['aOk'])
            self.assertTrue(data['bOk'])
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

  // Case B: journal.json with valid first entry and invalid last entry -> abort before rolling back first entry.
  const gameB = path.join(root, 'gameB');
  const stageB = path.join(gameB, '.yostar-install');
  fs.mkdirSync(path.join(stageB, 'old'), {{recursive: true}});
  fs.writeFileSync(path.join(stageB, 'owner.json'), JSON.stringify('AZUPRO_JP'));
  fs.writeFileSync(path.join(stageB, 'old', 'a.bin'), 'old-a');
  fs.writeFileSync(path.join(gameB, 'a.bin'), 'new-a');
  fs.writeFileSync(path.join(stageB, 'journal.json'), JSON.stringify({{
    changes: [{{name: 'a.bin'}}, {{name: '../escape.bin'}}]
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
  fs.copyFileSync = function(src, dst) {{
    if (path.resolve(src) === path.resolve(cachedFile)) {{
      fs.writeFileSync(cachedFile, Buffer.from('CORRUPT!!!'));
    }}
    return origCopy.call(this, src, dst);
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
  console.log(JSON.stringify({{res, seenRangeStart, gameMatches}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
            self.assertEqual(data['res']['state'], 'done')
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
    onProgress: count => progressEvents.push(count)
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
  let caught = null;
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
        await new Promise(r => setTimeout(r, 80));
        if (sig && sig.aborted) throw Error('paused');
        throw Error('manifest');
      }},
      downloadTask: async task => {{
        if (task.name === 'missing') {{
          const e = new Error('network'); e.httpStatus = 404; e.nonNodeError = true; throw e;
        }}
        await new Promise(r => setTimeout(r, 20));
        const e = new Error('space'); e.code = 'ENOSPC'; throw e;
      }},
      verifyTask: async () => true
    }});
  }} catch (e) {{
    caught = e.message;
  }}
  console.log(JSON.stringify({{caught}}));
}})().catch(e => {{ console.error(e); process.exit(1); }});
"""
            data = json.loads(run_node(script).strip())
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
    id: 'AZUPRO_JP',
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
    id: 'AZUPRO_JP',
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
    firstPassAttempts: 4,
    catchUpRounds: 2,
    catchUpAttemptsPerRound: 2,
    maxTotalAttempts: 8,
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


if __name__ == '__main__':
    unittest.main()
