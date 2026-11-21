#!/usr/bin/env python3
from pathlib import Path
import hashlib,importlib.util,json,shutil,subprocess,tempfile
ROOT=Path(__file__).resolve().parents[3];D=ROOT/'helper/native/dist';image=D/'Ather2D-0.2.0-macOS-arm64.dmg'
spec=importlib.util.spec_from_file_location('shipping',ROOT/'scripts/package-release.py');shipping=importlib.util.module_from_spec(spec);spec.loader.exec_module(shipping)
def run(*args):return subprocess.run([str(x) for x in args],check=True,capture_output=True,text=True)
report=json.loads((D/'macOS-NOTARIZATION.json').read_text());assert report['app']['status']=='Accepted' and report['dmg']['status']=='Accepted';assert hashlib.sha256(image.read_bytes()).hexdigest()==report['sha256']
mount=Path(tempfile.mkdtemp(prefix='ather-mac-distribution-check-'))
try:
 run('hdiutil','attach',image,'-readonly','-nobrowse','-mountpoint',mount)
 app=mount/'Ather2D.app';resources=app/'Contents/Resources'
 run('codesign','--verify','--deep','--strict',app)
 run('xcrun','stapler','validate',app);run('xcrun','stapler','validate',image)
 policy=run('syspolicy_check','distribution',app)
 assert str(Path.home()).encode() not in (app/'Contents/MacOS/ather2d').read_bytes()
 assert not list(resources.rglob('*.pdb'))
 assert 'UFL.txt' in (resources/'THIRD_PARTY_RUST_LICENSES.txt').read_text()
 manifest=json.loads((resources/'runtime/launcher-manifest.json').read_text());host=resources/'runtime/preparer'/manifest['preparerHost'];assert hashlib.sha256(host.read_bytes()).hexdigest()==manifest['preparerHostSha256']
 test=subprocess.run([str(host)],capture_output=True,text=True,timeout=30);assert 'usage' in (test.stdout+test.stderr).lower()
 shipping.audit_ipa(resources/'runtime/launcher.ipa',resources/'runtime/launcher-manifest.json','osx-arm64')
 (D/'macOS-VERIFICATION.txt').write_text(policy.stdout+'\nVerified final DMG/app signatures, staple tickets, manifest hashes, native preparation startup and game-free IPA. No maintainer home path or portable PDB files found in the release.\n')
 print('PASS: final mounted macOS release signatures, tickets, distribution policy, runtime and game-free payload audit.')
finally:
 run('hdiutil','detach',mount);shutil.rmtree(mount)
