"""Build a universal macOS development companion without touching release apps."""
import argparse
from pathlib import Path
import plistlib
import shutil
import subprocess

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--app', type=Path, default=root / '.artifacts/coreclr-release/bin/RotatingArtLauncher.iOS/release_ios-arm64/RotatingArtLauncher.iOS.app')
parser.add_argument('--output', type=Path, default=root / '.artifacts/dev-jit-companion')
args = parser.parse_args()
source = args.app.resolve()
info = plistlib.loads((source / 'Info.plist').read_bytes())
if info.get('CFBundleIdentifier') != 'com.ralaunch.tmltest':
    raise SystemExit('Only the private Preview development app can be bundled.')
output = args.output.resolve(); output.mkdir(parents=True, exist_ok=True)
app = output / 'Preview Dev JIT.app'
if app.exists(): shutil.rmtree(app)
macos = app / 'Contents/MacOS'; macos.mkdir(parents=True)
resources = app / 'Contents/Resources'; resources.mkdir()
for name in ['bridge.py', 'README.md']:
    shutil.copy2(root / 'dev-jit-companion' / name, resources / name)
shutil.copy2(root / 'scripts/coreclr_ios_jit.py', resources / 'coreclr_ios_jit.py')
symbols = resources / 'DeviceSupport/Preview.app'
for relative in ['Info.plist', info['CFBundleExecutable'], 'Frameworks/CoreCLR/libcoreclr.dylib']:
    destination = symbols / relative; destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source / relative, destination)
shutil.copy2(root / 'LICENSE', resources / 'LICENSE')
plist = dict(CFBundleIdentifier='com.ralaunch.preview.devjit', CFBundleName='Preview Dev JIT',
             CFBundleDisplayName='Preview Dev JIT', CFBundleExecutable='PreviewDevJIT', CFBundlePackageType='APPL',
             CFBundleShortVersionString='0.1.0', CFBundleVersion='1', LSMinimumSystemVersion='13.0',
             NSHighResolutionCapable=True, NSPrincipalClass='NSApplication')
(app / 'Contents/Info.plist').write_bytes(plistlib.dumps(plist))
for architecture in ['arm64', 'x86_64']:
    subprocess.run(['/usr/bin/xcrun', 'swiftc', '-swift-version', '5', '-parse-as-library', '-O',
                    '-target', architecture + '-apple-macos13.0', '-framework', 'SwiftUI', '-framework', 'AppKit',
                    str(root / 'dev-jit-companion/PreviewDevJIT.swift'), '-o', str(output / ('companion-' + architecture))], check=True)
subprocess.run(['/usr/bin/lipo', '-create', str(output / 'companion-arm64'), str(output / 'companion-x86_64'),
                '-output', str(macos / 'PreviewDevJIT')], check=True)
subprocess.run(['/usr/bin/codesign', '--force', '--sign', '-', str(app)], check=True)
subprocess.run(['/usr/bin/codesign', '--verify', '--deep', '--strict', str(app)], check=True)
archive = output / 'Preview-Dev-JIT-macOS.zip'
if archive.exists(): archive.unlink()
subprocess.run(['/usr/bin/ditto', '-c', '-k', '--sequesterRsrc', '--keepParent', str(app), str(archive)], check=True)
print(app)
print(archive)
