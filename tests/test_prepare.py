import json
import shutil
import struct
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'scripts' / 'runtime'))
import prepare
from seed import Package


def build_asar(path, files):
    tree = {}
    body = bytearray()
    for rel, content in files.items():
        data = content.encode('utf-8') if isinstance(content, str) else bytes(content)
        node = tree
        parts = rel.split('/')
        for part in parts[:-1]:
            node = node.setdefault(part, {'files': {}})['files']
        node[parts[-1]] = {'size': len(data), 'offset': str(len(body))}
        body.extend(data)
    header_json = json.dumps({'files': tree}).encode('utf-8')
    json_len = len(header_json)
    pad = (4 - (json_len % 4)) % 4
    header_size = json_len + pad
    header = struct.pack('<IIII', 4, 8 + header_size, 4 + header_size, json_len)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(header + header_json + (b'\x00' * pad) + bytes(body))


def make_synthetic_entry(extra_requires=''):
    return (
        'const types = require("./types-111.js");\n'
        'const constant = require("./constant-222.js");\n'
        'const config = require("./config-333.js");\n'
        + extra_requires
        + 'const workerLogger = CreateLogger({ foo: 1 });\n'
        'const Axios = axios.create({});\n'
        'system();\n'
    )


def make_worker_chunk():
    return (
        'function insertManifestFile(file, v, b, files) {\n'
        '  return null;\n'
        '}\n'
        'function insertGameConfigFile(file, data) {\n'
        '  return null;\n'
        '}\n'
    )


class PrepareTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.base = Path(self.tmp.name)
        self.root = self.base / 'YostarLauncher'
        (self.root / 'runtime' / 'locales').mkdir(parents=True)
        (self.root / 'runtime' / 'Desktop.exe').write_bytes(b'stub-exe')
        (self.root / 'runtime' / 'locales' / 'en-US.pak').write_bytes(b'stub-pak')
        for rel in prepare.SCRIPT_FILES:
            dest = self.root / rel
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(ROOT / rel, dest)

    def tearDown(self):
        self.tmp.cleanup()

    def write_launcher(self, tag, files, version='1.9.2'):
        all_files = {'package.json': json.dumps({'name': tag, 'version': version})}
        all_files.update(files)
        asar = self.base / (tag + '_Gamelauncher') / 'resources' / 'app.asar'
        build_asar(asar, all_files)
        return asar

    def test_asar_helper_round_trips_with_seed_package(self):
        asar = self.write_launcher('AZUPRO_JP', {
            'out/main/index.js': 'console.log("hi");\n',
            'out/main/cache-3462a023.js': 'module.exports = {};\n',
        })
        pkg = Package(asar)
        try:
            self.assertEqual(pkg.read('out/main/cache-3462a023.js'), b'module.exports = {};\n')
            self.assertEqual(json.loads(pkg.read('package.json'))['version'], '1.9.2')
        finally:
            pkg.stream.close()

    def test_copies_cache_and_transitive_chunks_and_cleans_stale(self):
        asar = self.write_launcher('AZUPRO_JP', {
            'out/main/index.js': make_synthetic_entry('const cache = require("./cache-3462a023.js");\n'),
            'out/main/types-111.js': 'exports.t = 1;\n',
            'out/main/constant-222.js': 'exports.c = 2;\n',
            'out/main/config-333.js': 'exports.g = 3;\n',
            'out/main/cache-3462a023.js': 'const helper = require("./helper-999.js");\nexports.h = helper;\n',
            'out/main/helper-999.js': 'exports.ok = true;\n',
            'out/main/index-8754e1a9.js': make_worker_chunk(),
            'out/main/logReport-600fb64e.js': 'exports.bad = "log.aliyuncs.com";\n',
            'out/main/worker-6e1e7816.js': 'new worker_threads.Worker("x");\n',
        })
        main_dir = self.root / 'providers' / 'AZUPRO_JP' / 'resources' / 'app' / 'out' / 'main'
        main_dir.mkdir(parents=True)
        (main_dir / 'old-chunk.js').write_text('stale', encoding='utf-8')

        with patch.object(prepare, 'ROOT', self.root):
            prepare.build('AZUPRO_JP')

        for expected in ('types-111.js', 'constant-222.js', 'config-333.js', 'cache-3462a023.js', 'helper-999.js',
                         'display.js', 'download-core.js', 'install.js', 'predownload.js', 'index.js'):
            self.assertTrue((main_dir / expected).is_file(), f'Missing {expected}')
        for unwanted in ('logReport-600fb64e.js', 'worker-6e1e7816.js', 'index-8754e1a9.js', 'old-chunk.js'):
            self.assertFalse((main_dir / unwanted).exists(), f'Unexpected {unwanted}')

        pkg_json = json.loads((self.root / 'providers' / 'AZUPRO_JP' / 'resources' / 'app' / 'package.json').read_text('utf-8'))
        meta = pkg_json['yostarProvider']
        stat = asar.stat()
        self.assertEqual(meta['schema'], prepare.PROVIDER_SCHEMA)
        self.assertEqual(meta['sourceSize'], stat.st_size)
        self.assertEqual(meta['sourceMtime'], int(stat.st_mtime))
        self.assertEqual(meta['scriptHash'], prepare.script_fingerprint(self.root))
        expected_prefix = 'module.paths.unshift(' + json.dumps(str(asar / 'node_modules')) + ');\n'
        for name in ('display.js', 'cache-3462a023.js', 'helper-999.js'):
            content = (main_dir / name).read_text('utf-8')
            self.assertTrue(content.startswith(expected_prefix), f'{name} missing module.paths.unshift header')

    def test_provider_rename_retries_only_transient_windows_errors(self):
        source, target = self.root / 'main.new', self.root / 'main'
        source.mkdir()
        denied = PermissionError('temporary Windows handle')
        denied.winerror = 5
        with patch.object(prepare.time, 'sleep') as delay:
            with patch.object(Path, 'replace', side_effect=[denied, denied, target]) as rename:
                self.assertEqual(prepare.replace_provider(source, target), target)
                self.assertEqual(rename.call_count, 3)
                self.assertEqual(delay.call_count, 2)
            with patch.object(Path, 'replace', side_effect=denied) as rename:
                with self.assertRaises(PermissionError):
                    prepare.replace_provider(source, target)
                self.assertEqual(rename.call_count, 4)
            with patch.object(Path, 'replace', side_effect=FileNotFoundError()) as rename:
                with self.assertRaises(FileNotFoundError):
                    prepare.replace_provider(source, target)
                self.assertEqual(rename.call_count, 1)

    def test_package_replace_failure_restores_matching_provider(self):
        self.write_launcher('AZUPRO_JP', {
            'out/main/index.js': make_synthetic_entry('const cache = require("./cache.js");\n'),
            'out/main/types-111.js': 'exports.t = 1;',
            'out/main/constant-222.js': 'exports.c = 2;',
            'out/main/config-333.js': 'exports.g = 3;',
            'out/main/cache.js': 'exports.ok = true;',
            'out/main/index-worker.js': make_worker_chunk(),
        })
        app = self.root / 'providers/AZUPRO_JP/resources/app'
        main = app / 'out/main'
        replace = Path.replace

        def interrupt(src, dst):
            if src.name == 'package.json.new':
                raise PermissionError('package busy')
            return replace(src, dst)

        with patch.object(prepare, 'ROOT', self.root):
            prepare.build('AZUPRO_JP')
            old = (app / 'package.json').read_bytes()
            self.assertIn('cache.js', json.loads(old)['yostarProvider']['chunks'])
            (main / 'marker').write_text('old')
            with patch.object(Path, 'replace', interrupt), self.assertRaises(PermissionError):
                prepare.build('AZUPRO_JP')
            self.assertEqual((app / 'package.json').read_bytes(), old)
            self.assertEqual((main / 'marker').read_text(), 'old')
            prepare.build('AZUPRO_JP')
            self.assertFalse((main / 'marker').exists())

    def test_missing_chunk_raises(self):
        self.write_launcher('AZUPRO_JP', {
            'out/main/index.js': make_synthetic_entry('const m = require("./missing-123.js");\n'),
            'out/main/types-111.js': '',
            'out/main/constant-222.js': '',
            'out/main/config-333.js': '',
            'out/main/index-8754e1a9.js': make_worker_chunk(),
        })
        with patch.object(prepare, 'ROOT', self.root):
            with self.assertRaisesRegex(RuntimeError, 'Missing local chunk'):
                prepare.build('AZUPRO_JP')

    def test_forbidden_telemetry_in_chunk_raises(self):
        self.write_launcher('AZUPRO_JP', {
            'out/main/index.js': make_synthetic_entry('require("./cache-bad.js");\n'),
            'out/main/types-111.js': '',
            'out/main/constant-222.js': '',
            'out/main/config-333.js': '',
            'out/main/cache-bad.js': 'const host = "log.aliyuncs.com";\n',
            'out/main/index-8754e1a9.js': make_worker_chunk(),
        })
        with patch.object(prepare, 'ROOT', self.root):
            with self.assertRaisesRegex(RuntimeError, 'telemetry'):
                prepare.build('AZUPRO_JP')

    def test_forbidden_worker_in_chunk_raises(self):
        self.write_launcher('AZUPRO_JP', {
            'out/main/index.js': make_synthetic_entry('require("./cache-worker.js");\n'),
            'out/main/types-111.js': '',
            'out/main/constant-222.js': '',
            'out/main/config-333.js': '',
            'out/main/cache-worker.js': 'new worker_threads.Worker("evil.js");\n',
            'out/main/index-8754e1a9.js': make_worker_chunk(),
        })
        with patch.object(prepare, 'ROOT', self.root):
            with self.assertRaisesRegex(RuntimeError, 'worker'):
                prepare.build('AZUPRO_JP')

    def test_path_traversal_require_raises(self):
        self.write_launcher('AZUPRO_JP', {
            'out/main/index.js': make_synthetic_entry('require("../escape.js");\n'),
            'out/main/types-111.js': '',
            'out/main/constant-222.js': '',
            'out/main/config-333.js': '',
            'out/main/index-8754e1a9.js': make_worker_chunk(),
        })
        with patch.object(prepare, 'ROOT', self.root):
            with self.assertRaisesRegex(RuntimeError, 'Unsafe relative require'):
                prepare.build('AZUPRO_JP')


if __name__ == '__main__':
    unittest.main()
