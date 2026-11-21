#!/usr/bin/env python3
"""Build the game-free IPA and per-platform preparation runtimes without Node/Electron."""
from pathlib import Path
import hashlib,json,os,re,shutil,subprocess,tempfile,zipfile
ROOT=Path(__file__).resolve().parents[3];N=ROOT/'helper/native'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def run(*args,**kw):subprocess.run([str(x) for x in args],check=True,**kw)
if __name__=='__main__':
 with tempfile.TemporaryDirectory(prefix='ather-game-free-build-') as temp:
  temp=Path(temp);source=temp/'source';shutil.copytree(ROOT,source,ignore=shutil.ignore_patterns('.git','.netlify','.artifacts','bin','obj','helper','node_modules','dist','__pycache__'))
  env=os.environ.copy();env.pop('RAL_TERRARIA_EXE',None)
  run('/bin/bash',source/'scripts/build-ios.sh','ios-arm64','-p:EnableCodeSigning=false','-p:BuildIpa=false',cwd=source,env=env)
  apps=list((source/'bin/Release/net10.0-ios/ios-arm64').glob('*.app'));assert len(apps)==1
  app=apps[0];shutil.rmtree(app/'_CodeSignature',ignore_errors=True);(app/'embedded.mobileprovision').unlink(missing_ok=True)
  ipa=temp/'launcher.ipa'
  with zipfile.ZipFile(ipa,'w',compression=zipfile.ZIP_DEFLATED) as z:
   for p in sorted(app.rglob('*')):
    assert not p.is_symlink(),'Symlink in IPA'
    assert not any(v=='BundledGames' or re.match(r'^(Terraria|tModLoader)(\.|$)',v,re.I) for v in p.relative_to(app).parts),'Game payload in IPA'
    if p.is_file():z.write(p,'Payload/'+app.name+'/'+p.relative_to(app).as_posix())
  import plistlib
  bundle=plistlib.loads((app/'Info.plist').read_bytes())['CFBundleIdentifier']
  expected=re.search(r'TerrariaHash\s*=\s*"([A-Fa-f0-9]{64})"',(ROOT/'TModLoaderCompatibility.cs').read_text())[1]
  for rid in ['osx-arm64','win-x64','linux-x64']:
   runtime=N/'build/resources'/rid/'runtime';runtime.mkdir(parents=True,exist_ok=True);shutil.copy2(ipa,runtime/'launcher.ipa')
   run('dotnet','publish',ROOT/'scripts/prepare-tmodloader/PrepareTModLoader.csproj','-c','Release','-r',rid,'--self-contained','true','-p:UseAppHost=true','-o',runtime/'preparer')
   for p in (runtime/'preparer').glob('*.pdb'):p.unlink()
   host='PrepareTModLoader.exe' if rid.startswith('win') else 'PrepareTModLoader'
   metadata={'schema':1,'bundleId':bundle,'gameContentInIpa':False,'terrariaSha256':expected,'ipaSha256':sha(ipa),'preparerSha256':sha(runtime/'preparer/PrepareTModLoader.dll'),'preparerHost':host,'preparerRuntimeId':rid,'preparerHostSha256':sha(runtime/'preparer'/host)}
   (runtime/'launcher-manifest.json').write_text(json.dumps(metadata,indent=2))
 print('Game-free IPA and three preparation runtimes built. Build/copy matching Rust USB bridges before signing.')
