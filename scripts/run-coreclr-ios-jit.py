"""Launch an already installed Preview build with its matching JIT debugger."""
import argparse
import json
from pathlib import Path
import plistlib
import shlex
import subprocess
import tempfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--device', required=True, help='CoreDevice identifier')
parser.add_argument('--app', required=True, type=Path, help='Matching signed local .app')
parser.add_argument('--mode', choices=('launcher', 'self-test', 'game-test'), default='launcher')
args = parser.parse_args()
app = args.app.resolve()
with (app / 'Info.plist').open('rb') as stream:
    info = plistlib.load(stream)
bundle = info['CFBundleIdentifier']
if bundle != 'com.ralaunch.tmltest':
    parser.error('This development helper only targets the private Preview bundle.')
executable = app / info['CFBundleExecutable']
helper = Path(__file__).resolve().with_name('coreclr_ios_jit.py')
if not executable.is_file() or not (app / 'Frameworks/CoreCLR/libcoreclr.dylib').is_file():
    parser.error('The local app must contain the experimental CoreCLR backend.')

launch = ['xcrun', 'devicectl', 'device', 'process', 'launch', '--device', args.device,
          '--start-stopped', '--terminate-existing', bundle]
if args.mode != 'launcher':
    launch.append('--ral-coreclr-' + args.mode)
subprocess.run(launch, check=True)
with tempfile.TemporaryDirectory(prefix='ral-jit-process-') as temporary:
    result = Path(temporary) / 'processes.json'
    subprocess.run(['xcrun', 'devicectl', 'device', 'info', 'processes', '--device', args.device,
                    '--quiet', '--json-output', str(result)], check=True)
    processes = json.loads(result.read_text())['result']['runningProcesses']
    matches = [p for p in processes if p.get('executable', '').endswith('/' + executable.name)]
    if len(matches) != 1:
        raise SystemExit('Cannot identify the suspended Preview process; inspect device processes before continuing.')
    pid = matches[0]['processIdentifier']

print('Keep this debugger attached while using JIT. Use process kill, then quit, to stop.')
print('Wait for attachment to stop at dyld, then enter continue at the LLDB prompt.')
subprocess.run(['xcrun', 'lldb', str(executable),
                '-o', 'command script import ' + shlex.quote(str(helper)),
                '-o', 'device select ' + shlex.quote(args.device),
                '-o', f'device process attach -p {pid}'], check=True)
