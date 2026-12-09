import importlib.util
import pathlib
import plistlib
import queue
import tempfile
import unittest
from unittest.mock import patch
from unittest.mock import Mock
import zipfile

spec = importlib.util.spec_from_file_location('bridge', pathlib.Path(__file__).with_name('bridge.py'))
bridge = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bridge)


class AttachmentTests(unittest.TestCase):
    def test_waits_for_full_asynchronous_attachment(self):
        parser = bridge.SessionParser()
        self.assertEqual(parser.feed('(lldb) device process attach -p 1\n(lldb) '), [])
        self.assertEqual(parser.feed('Process 1 stopped\nstop reason = signal SIGSTOP\nTarget 0: (Preview) stop'), [])
        self.assertEqual(parser.feed('ped.\n'), ['attach_complete'])
        self.assertEqual(parser.feed('Process 1 resuming\n'), ['connected'])
        self.assertEqual(parser.feed('(lldb) '), [])
        self.assertEqual(parser.feed('RAL_COMPANION_PROBE_OK\n'), ['ready'])

    def test_ansi_and_split_probe_marker(self):
        parser = bridge.SessionParser()
        self.assertEqual(parser.feed('\x1b[1G\x1b[JTarget 0: (Preview) stopped.\n'), ['attach_complete'])
        self.assertEqual(parser.feed('Process 1 resuming\nRAL_COMPA'), ['connected'])
        self.assertEqual(parser.feed('NION_PROBE_OK\n'), ['ready'])

    def test_memory_stop_is_reported_without_automatic_resume(self):
        parser = bridge.SessionParser()
        parser.feed('Target 0: (Preview) stopped.\n')
        parser.feed('Process 1 resuming\n')
        self.assertEqual(parser.feed('stop reason = EXC_RESOURCE (RESOURCE_TYPE_MEMORY limit=2348 MB)\n'), ['paused'])
        self.assertEqual(parser.feed('Target 0: (Preview) stopped.\n'), [])
        self.assertEqual(parser.feed('Process 1 exited with status = 9\n'), ['exited'])


class BuildValidationTests(unittest.TestCase):
    def test_rejects_release_bundle(self):
        with self.assertRaises(ValueError):
            bridge.validate_info({'CFBundleIdentifier': 'com.ralaunch.ios', 'CFBundleExecutable': 'Preview'})

    def test_rejects_executable_path_traversal(self):
        with self.assertRaises(ValueError):
            bridge.validate_info({'CFBundleIdentifier': bridge.BUNDLE, 'CFBundleExecutable': '../Preview'})

    def test_ipa_extracts_only_development_symbols(self):
        with tempfile.TemporaryDirectory() as folder:
            ipa = pathlib.Path(folder) / 'preview.ipa'
            info = {'CFBundleIdentifier': bridge.BUNDLE, 'CFBundleExecutable': 'Preview'}
            with zipfile.ZipFile(ipa, 'w') as archive:
                archive.writestr('Payload/Preview.app/Info.plist', plistlib.dumps(info))
                archive.writestr('Payload/Preview.app/Preview', b'executable')
                archive.writestr('Payload/Preview.app/Frameworks/CoreCLR/libcoreclr.dylib', b'library')
                archive.writestr('Payload/Preview.app/../../outside', b'unused')
                archive.writestr('Payload/Preview.app/Assets/game.dat', b'not-needed')
            app, executable, _ = bridge.prepare_app(ipa, pathlib.Path(folder) / 'symbols')
            self.assertEqual(executable, 'Preview')
            self.assertEqual(sorted(str(p.relative_to(app)) for p in app.rglob('*') if p.is_file()),
                             ['Frameworks/CoreCLR/libcoreclr.dylib', 'Info.plist', 'Preview'])

    def test_failed_debugger_start_resumes_suspended_phone_app(self):
        calls = []
        def device(arguments):
            calls.append(arguments)
            if 'launch' in arguments:
                return {'process': {'processIdentifier': 123}}
            return {}
        with tempfile.TemporaryDirectory() as folder:
            app = pathlib.Path(folder) / 'Preview.app'
            (app / 'Frameworks/CoreCLR').mkdir(parents=True)
            (app / 'Info.plist').write_bytes(plistlib.dumps({'CFBundleIdentifier': bridge.BUNDLE, 'CFBundleExecutable': 'Preview'}))
            (app / 'Preview').write_bytes(b'')
            (app / 'Frameworks/CoreCLR/libcoreclr.dylib').write_bytes(b'')
            with patch.object(bridge, 'coredevice', side_effect=device), patch.object(bridge.subprocess, 'Popen', side_effect=OSError('test failure')), patch.object(bridge.threading.Thread, 'start'), patch.object(bridge, 'emit'):
                with self.assertRaises(OSError):
                    bridge.session('test-phone', str(app))
        self.assertTrue(any('resume' in call and '123' in call for call in calls))
        self.assertFalse(any('terminate' in call for call in calls))

    def run_command(self, command):
        calls = []
        commands = queue.Queue()
        commands.put(command)
        debugger = Mock()
        debugger.poll.side_effect = [None, 0, 0]
        def device(arguments):
            calls.append(arguments)
            return {'process': {'processIdentifier': 123}} if 'launch' in arguments else {}
        with tempfile.TemporaryDirectory() as folder:
            app = pathlib.Path(folder) / 'Preview.app'
            (app / 'Frameworks/CoreCLR').mkdir(parents=True)
            (app / 'Info.plist').write_bytes(plistlib.dumps({'CFBundleIdentifier': bridge.BUNDLE, 'CFBundleExecutable': 'Preview'}))
            (app / 'Preview').touch()
            (app / 'Frameworks/CoreCLR/libcoreclr.dylib').touch()
            with patch.object(bridge, 'coredevice', side_effect=device), patch.object(bridge.queue, 'Queue', return_value=commands), patch.object(bridge.subprocess, 'Popen', return_value=debugger), patch.object(bridge.threading.Thread, 'start'), patch.object(bridge.select, 'select', return_value=([], [], [])), patch.object(bridge.os, 'write', return_value=5), patch.object(bridge, 'emit'):
                if command == 'disconnect':
                    with self.assertRaises(RuntimeError): bridge.session('test-phone', str(app))
                else:
                    bridge.session('test-phone', str(app))
        return calls

    def test_explicit_stop_terminates_only_selected_process(self):
        calls = self.run_command('stop')
        self.assertIn(['device', 'process', 'terminate', '--device', 'test-phone', '--pid', '123', '--kill'], calls)
        self.assertFalse(any('resume' in call for call in calls))

    def test_unexpected_disconnect_preserves_and_resumes_app(self):
        calls = self.run_command('disconnect')
        self.assertTrue(any('resume' in call for call in calls))
        self.assertFalse(any('terminate' in call for call in calls))


if __name__ == '__main__':
    unittest.main()
