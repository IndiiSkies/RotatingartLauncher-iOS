#!/usr/bin/env python3
"""Repair a private debug IPA with a matched prepared Legacy FNA/helper pair."""
import argparse,pathlib,plistlib,shutil,subprocess,tempfile,zipfile,hashlib
p=argparse.ArgumentParser(description=__doc__);p.add_argument('ipa',type=pathlib.Path);p.add_argument('output',type=pathlib.Path);p.add_argument('--fna',required=True,type=pathlib.Path);p.add_argument('--helper',required=True,type=pathlib.Path);p.add_argument('--sign',required=True);p.add_argument('--game',type=pathlib.Path);p.add_argument('--hooks',type=pathlib.Path);p.add_argument('--detours',type=pathlib.Path);p.add_argument('--max-bytes',type=int);a=p.parse_args()
if bool(a.game) != bool(a.hooks):p.error('--game and --hooks must be supplied together')
repo=pathlib.Path(__file__).resolve().parent.parent
# Refuse the old vanilla FNA that caused deferred texture registration failures.
subprocess.run(['dotnet','run','--project',str(repo/'scripts/test-legacy-textures/TestLegacyTextures.csproj'),'-c','Release','--',str(a.fna.resolve())],check=True)
with tempfile.TemporaryDirectory(prefix='ral-repair-runtime-') as directory:
 stage=pathlib.Path(directory)
 with zipfile.ZipFile(a.ipa) as z:
  for i in z.infolist():
   if not i.filename.startswith('Payload/'):continue
   assert '..' not in pathlib.PurePosixPath(i.filename).parts
   z.extract(i,stage);mode=(i.external_attr>>16)&0o777
   if mode:(stage/i.filename).chmod(mode)
 app=next((stage/'Payload').glob('*.app'));legacy=app/'BundledGames/tModLoader-1.3'
 assert (legacy/'tModLoader.Legacy.exe').exists(),'IPA does not include a Legacy game payload'
 sources=[(a.fna,'FNA.dll'),(a.helper,'LegacyTextureStreaming.dll')]
 if a.detours:sources.append((a.detours,'MonoMod.RuntimeDetour.dll'))
 if a.game:sources.extend([(a.game,'tModLoader.Legacy.exe'),(a.hooks,'TerrariaHooks.dll')])
 for source,name in sources:shutil.copy2(source,legacy/name)
 r=subprocess.run(['codesign','-d','--entitlements',':-',str(app)],check=True,capture_output=True)
 ent=stage/'entitlements.plist';ent.write_bytes(plistlib.dumps(plistlib.loads(r.stdout)))
 subprocess.run(['xattr','-cr',str(app)],check=True)
 subprocess.run(['codesign','--force','--sign',a.sign,'--entitlements',str(ent),'--generate-entitlement-der','--timestamp=none',str(app)],check=True)
 subprocess.run(['codesign','--verify','--deep','--strict',str(app)],check=True)
 a.output.parent.mkdir(parents=True,exist_ok=True)
 temporary=a.output.with_name(a.output.name+'.pending')
 try:
  subprocess.run(['ditto','-c','-k','--keepParent',str(stage/'Payload'),str(temporary.resolve())],check=True)
  with zipfile.ZipFile(temporary) as z:
   assert z.testzip() is None
   for source,name in sources:
    assert hashlib.sha256(z.read('Payload/'+app.name+'/BundledGames/tModLoader-1.3/'+name)).digest()==hashlib.sha256(source.read_bytes()).digest()
  if a.max_bytes is not None and temporary.stat().st_size > a.max_bytes:
   raise ValueError(f"IPA exceeds size limit: {temporary.stat().st_size} > {a.max_bytes} bytes")
  temporary.replace(a.output)
 finally:
  if temporary.exists():temporary.unlink()
print('Verified and re-signed matched Legacy runtime:',a.output)
