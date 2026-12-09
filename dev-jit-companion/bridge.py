"""Private Preview development JIT bridge. JSON lines over stdin/stdout."""
import argparse
import json
import os
from pathlib import Path
import plistlib
import pty
import queue
import re
import select
import shlex
import signal
import subprocess
import sys
import tempfile
import threading
import time
import zipfile

BUNDLE = 'com.ralaunch.tmltest'
ANSI = re.compile(r'\x1b\[[0-?]*[ -/]*[@-~]')


def emit(kind, **fields):
    print(json.dumps(dict(event=kind, **fields)), flush=True)


def coredevice(arguments):
    with tempfile.TemporaryDirectory(prefix='preview-dev-jit-') as folder:
        output = Path(folder) / 'result.json'
        command = ['/usr/bin/xcrun', 'devicectl'] + arguments + ['--quiet', '--timeout', '45', '--json-output', str(output)]
        result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, timeout=55)
        if result.returncode:
            raise RuntimeError(result.stdout.strip() or 'CoreDevice command failed. Check USB, unlock the phone, and enable Developer Mode.')
        return json.loads(output.read_text())['result']


def devices():
    result = coredevice(['list', 'devices'])
    found = []
    for device in result.get('devices', []):
        hardware = device.get('hardwareProperties', {})
        connection = device.get('connectionProperties', {})
        properties = device.get('deviceProperties', {})
        if hardware.get('platform') != 'iOS' or hardware.get('reality') != 'physical':
            continue
        found.append(dict(id=device['identifier'], name=properties.get('name', 'iOS device'),
                          model=hardware.get('marketingName', ''), transport=connection.get('transportType', 'unknown'),
                          developer=properties.get('developerModeStatus') == 'enabled',
                          connected=connection.get('tunnelState') == 'connected'))
    found.sort(key=lambda item: (item['transport'] != 'wired', not item['connected'], item['name']))
    emit('devices', devices=found)


def validate_info(info):
    if info.get('CFBundleIdentifier') != BUNDLE:
        raise ValueError('Select a private tModLoader Preview development build (com.ralaunch.tmltest).')
    executable = info.get('CFBundleExecutable', '')
    if not executable or Path(executable).name != executable or executable in ('.', '..'):
        raise ValueError('Invalid development executable name.')
    return executable


def prepare_app(source, temporary):
    source = Path(source).resolve()
    if source.suffix.lower() == '.ipa':
        with zipfile.ZipFile(source) as archive:
            names = [name for name in archive.namelist() if re.fullmatch(r'Payload/[^/]+\.app/Info\.plist', name)]
            if len(names) != 1:
                raise ValueError('The IPA must contain one application.')
            info = plistlib.loads(archive.read(names[0]))
            executable = validate_info(info)
            prefix = names[0][:-len('Info.plist')]
            app = Path(temporary) / 'Preview.app'
            for relative in ['Info.plist', executable, 'Frameworks/CoreCLR/libcoreclr.dylib']:
                member = archive.getinfo(prefix + relative)
                if member.file_size > 150 * 1024 * 1024:
                    raise ValueError('Unexpectedly large development symbol file.')
                destination = app / relative
                destination.parent.mkdir(parents=True, exist_ok=True)
                destination.write_bytes(archive.read(member))
    else:
        app = source
        info = plistlib.loads((app / 'Info.plist').read_bytes())
        executable = validate_info(info)
    if not (app / executable).is_file() or not (app / 'Frameworks/CoreCLR/libcoreclr.dylib').is_file():
        raise ValueError('This app does not include the experimental CoreCLR backend.')
    return app, executable, info


class SessionParser:
    """Continue only after CoreDevice finishes its asynchronous attachment."""
    def __init__(self):
        self.buffer = ''
        self.attached = False
        self.resumed = False
        self.last_stop = 0

    def feed(self, value):
        self.buffer = (self.buffer + ANSI.sub('', value))[-48000:]
        events = []
        if not self.attached and re.search(r'Target \d+: .* stopped\.', self.buffer):
            self.attached = True
            events.append('attach_complete')
            self.buffer = ''
        if self.attached and not self.resumed and re.search(r'Process \d+ resuming', self.buffer):
            self.resumed = True
            events.append('connected')
        if 'RAL_COMPANION_PROBE_OK' in self.buffer:
            events.append('ready')
            self.buffer = self.buffer.split('RAL_COMPANION_PROBE_OK')[-1]
        if re.search(r'Process \d+ exited', self.buffer):
            events.append('exited')
            self.buffer = ''
        elif self.resumed and ('stop reason =' in self.buffer or 'authorization failed:' in self.buffer or 'invalid RX allocation' in self.buffer):
            events.append('paused')
            self.buffer = ''
        return events


def session(device, source):
    commands = queue.Queue()
    def read_commands():
        for line in sys.stdin:
            try:
                commands.put(json.loads(line).get('command'))
            except ValueError:
                pass
        commands.put('disconnect')
    threading.Thread(target=read_commands, daemon=True).start()
    debugger = None
    master = slave = None
    pid = None
    stopping = False
    with tempfile.TemporaryDirectory(prefix='preview-jit-symbols-') as temporary:
        app, executable, info = prepare_app(source, temporary)
        emit('log', text='Using Preview {} ({})'.format(info.get('CFBundleShortVersionString', '?'), info.get('CFBundleVersion', '?')))
        try:
            emit('state', state='connecting', message='Opening Preview and attaching the debugger…')
            # Never terminate an existing game to enable JIT. CoreDevice returns
            # the exact bundle's PID, avoiding guesses based on executable names.
            launched = coredevice(['device', 'process', 'launch', '--device', device, '--start-stopped', BUNDLE])
            pid = int(launched['process']['processIdentifier'])
            master, slave = pty.openpty()
            helper = Path(__file__).with_name('coreclr_ios_jit.py')
            environment = dict(os.environ, RAL_JIT_COMPANION='1', TERM='dumb', PYTHONDONTWRITEBYTECODE='1')
            debugger = subprocess.Popen(['/usr/bin/xcrun', 'lldb', str(app / executable),
                '-o', 'command script import ' + shlex.quote(str(helper)),
                '-o', 'device select ' + shlex.quote(device),
                '-o', 'device process attach -p ' + str(pid)],
                stdin=slave, stdout=slave, stderr=slave, env=environment, start_new_session=True)
            os.close(slave)
            slave = None
            parser = SessionParser()
            started = time.monotonic()
            ready_reported = False
            line_buffer = ''
            last_data = ''
            while debugger.poll() is None:
                while not commands.empty():
                    action = commands.get()
                    if action == 'disconnect':
                        raise RuntimeError('The companion closed. The debugger session has ended; reconnect before continuing JIT play.')
                    elif action == 'stop':
                        stopping = True
                        emit('state', state='stopping', message='Stopping Preview and disconnecting…')
                        coredevice(['device', 'process', 'terminate', '--device', device, '--pid', str(pid), '--kill'])
                        os.write(master, b'quit\n')
                    elif action == 'resume' and parser.attached:
                        os.write(master, b'continue\n')
                        ready_reported = False
                        emit('state', state='connected', message='Resuming the development test. The iOS memory limit is unchanged.')
                if not parser.attached and time.monotonic() - started > 70:
                    raise RuntimeError('Debugger attachment timed out. Unlock the phone and check Developer Mode and the development signature.')
                readable, _, _ = select.select([master], [], [], 0.25)
                if not readable:
                    continue
                try:
                    data = os.read(master, 65536).decode('utf-8', errors='replace')
                except OSError:
                    break
                if not data:
                    break
                last_data = (last_data + data)[-8000:]
                line_buffer += ANSI.sub('', data).replace('\r', '')
                while '\n' in line_buffer:
                    line, line_buffer = line_buffer.split('\n', 1)
                    if line.strip():
                        emit('log', text=line)
                for event in parser.feed(data):
                    if event == 'attach_complete':
                        # This runs after the full attachment stop, never as an
                        # LLDB -o continue that can race CoreDevice setup.
                        os.write(master, b'continue\n')
                    elif event == 'connected':
                        emit('state', state='connected', message='Debugger connected. Waiting for the launcher’s JIT check…')
                    elif event == 'ready':
                        if not ready_reported:
                            emit('state', state='ready', message='JIT enabled. Select JIT in Preview, then play. Keep this app open.')
                            ready_reported = True
                    elif event == 'paused':
                        ready_reported = False
                        emit('state', state='paused', message='The debugger paused the app. Check the stop reason in the log; memory warnings and authorization failures need attention. Resume only if you want to continue this test.')
                    elif event == 'exited':
                        emit('state', state='ended', message='Preview stopped. Enable JIT again after reopening it.')
                        os.write(master, b'quit\n')
                if any(token in last_data for token in ['attach failed', 'failed to attach', 'error: attach', 'Failed to attach']):
                    raise RuntimeError('Couldn’t attach to Preview. Use the matching development build, enable Developer Mode, and unlock the phone. See the session log.')
            if not parser.attached and not stopping:
                raise RuntimeError('Debugger exited before attaching. Check the selected build and session log.')
        finally:
            if debugger and debugger.poll() is None:
                try:
                    os.killpg(debugger.pid, signal.SIGTERM)
                    debugger.wait(timeout=5)
                except (ProcessLookupError, subprocess.TimeoutExpired):
                    if debugger.poll() is None:
                        os.killpg(debugger.pid, signal.SIGKILL)
            # A failed attach must never leave the launcher suspended and black.
            if pid is not None and not stopping:
                try:
                    coredevice(['device', 'process', 'resume', '--device', device, '--pid', str(pid)])
                except Exception:
                    pass
            if master is not None:
                os.close(master)
            if slave is not None:
                os.close(slave)
    emit('state', state='ended', message='Development JIT session ended.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['devices', 'session'])
    parser.add_argument('--device')
    parser.add_argument('--app')
    args = parser.parse_args()
    if args.mode == 'devices':
        devices()
    elif not args.device or not args.app:
        parser.error('session requires --device and --app')
    else:
        session(args.device, args.app)


if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        emit('state', state='error', message=str(error))
        sys.exit(1)
