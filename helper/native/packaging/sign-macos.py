#!/usr/bin/env python3
"""Package, Developer ID sign, notarize and staple the native Rust helper."""
import hashlib,json,os,plistlib,re,shutil,subprocess,tempfile
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
NATIVE=ROOT/'helper/native'
DIST=NATIVE/'dist'
def run(args,**kw):return subprocess.run([str(a) for a in args],check=True,**kw)
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def native(p):
 if not p.is_file() or p.is_symlink():return False
 with p.open('rb') as f:return f.read(4) in [bytes.fromhex(x) for x in ['feedface','feedfacf','cafebabe','cafebabf','cefaedfe','cffaedfe']]
def main():
 DIST.mkdir(exist_ok=True)
 identities=subprocess.check_output(['security','find-identity','-v','-p','codesigning'],text=True)
 choices=re.findall(r'([A-F0-9]{40}) "(Developer ID Application:[^"]+)"',identities)
 selected=os.environ.get('ATHER_SIGN_IDENTITY');choices=[v for v in choices if not selected or selected in v]
 if len(choices)!=1:raise RuntimeError('Select one Developer ID Application identity with ATHER_SIGN_IDENTITY.')
 identity=choices[0][0];profile=os.environ.get('ATHER_NOTARY_PROFILE','ather2d-notary')
 with tempfile.TemporaryDirectory(prefix='ather-rust-mac-sign-') as tmp:
  tmp=Path(tmp);app=tmp/'Ather2D.app';contents=app/'Contents';mac=contents/'MacOS';resources=contents/'Resources';mac.mkdir(parents=True);resources.mkdir()
  shutil.copy2(NATIVE/'target/release/ather2d',mac/'ather2d')
  for p in (NATIVE/'build/resources/osx-arm64').iterdir():
   if p.is_dir():shutil.copytree(p,resources/p.name,ignore=shutil.ignore_patterns('*.pdb'))
   else:shutil.copy2(p,resources/p.name)
  shutil.copy2(ROOT/'LICENSE',resources/'LICENSE')
  shutil.copytree(ROOT/'helper/licenses',resources/'licenses')
  shutil.copy2(NATIVE/'THIRD_PARTY_RUST_LICENSES.txt',resources/'THIRD_PARTY_RUST_LICENSES.txt')
  iconset=tmp/'AppIcon.iconset';iconset.mkdir()
  for size in [16,32,128,256,512]:
   for scale in [1,2]:
    suffix='@2x' if scale==2 else ''
    run(['sips','-z',size*scale,size*scale,ROOT/'helper/assets/icon.png','--out',iconset/f'icon_{size}x{size}{suffix}.png'],stdout=subprocess.DEVNULL)
  run(['iconutil','-c','icns',iconset,'-o',resources/'AppIcon.icns'])
  (contents/'Info.plist').write_bytes(plistlib.dumps({'CFBundleIdentifier':'com.ather.helper','CFBundleName':'Ather2D','CFBundleDisplayName':'Ather2D','CFBundleExecutable':'ather2d','CFBundlePackageType':'APPL','CFBundleShortVersionString':'0.2.0','CFBundleVersion':'2','CFBundleIconFile':'AppIcon.icns','LSMinimumSystemVersion':'12.0','NSHighResolutionCapable':True,'NSHumanReadableCopyright':'GPL-3.0-only'}))
  run(['xattr','-cr',app])
  binaries=sorted([p for p in resources.rglob('*') if native(p)],key=lambda p:len(p.parts),reverse=True)
  for p in binaries:
   args=['codesign','--force','--sign',identity,'--timestamp','--options','runtime']
   if p.name=='PrepareTModLoader':args+=['--entitlements',NATIVE/'packaging/entitlements.mac.plist']
   run(args+[p])
  manifest_path=resources/'runtime/launcher-manifest.json';manifest=json.loads(manifest_path.read_text());manifest['preparerHostSha256']=digest(resources/'runtime/preparer'/manifest['preparerHost']);manifest_path.write_text(json.dumps(manifest,indent=2))
  run(['codesign','--force','--sign',identity,'--timestamp','--options','runtime',app])
  run(['codesign','--verify','--deep','--strict',app])
  zip_path=tmp/'Ather2D-notary.zip';run(['ditto','-c','-k','--keepParent',app,zip_path])
  result=subprocess.check_output(['xcrun','notarytool','submit',str(zip_path),'--keychain-profile',profile,'--wait','--output-format','json'],text=True);v=json.loads(result)
  if v.get('status')!='Accepted':raise RuntimeError('App notarization was not accepted: '+json.dumps(v))
  run(['xcrun','stapler','staple',app]);run(['xcrun','stapler','validate',app]);run(['spctl','--assess','--type','execute','--verbose=2',app])
  dmg=tmp/'Ather2D-0.2.0-macOS-arm64.dmg';run(['hdiutil','create','-volname','Ather2D','-srcfolder',app,'-ov','-format','UDZO',dmg])
  run(['codesign','--sign',identity,'--timestamp',dmg])
  result=subprocess.check_output(['xcrun','notarytool','submit',str(dmg),'--keychain-profile',profile,'--wait','--output-format','json'],text=True);d=json.loads(result)
  if d.get('status')!='Accepted':raise RuntimeError('DMG notarization was not accepted: '+json.dumps(d))
  run(['xcrun','stapler','staple',dmg]);run(['xcrun','stapler','validate',dmg])
  run(['codesign','--verify','--strict',dmg])
  partial=DIST/(dmg.name+'.partial');shutil.copy2(dmg,partial);os.replace(partial,DIST/dmg.name)
  (DIST/'macOS-NOTARIZATION.json').write_text(json.dumps({'app':v,'dmg':d,'sha256':digest(dmg)},indent=2))
  print('Signed and notarized DMG ready:',DIST/dmg.name)
if __name__=='__main__':main()
