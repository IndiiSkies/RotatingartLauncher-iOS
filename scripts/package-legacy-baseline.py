#!/usr/bin/env python3
"""Package a native app with the pinned Legacy game/audio assets and approved compatibility updates."""
import argparse,hashlib,json,pathlib,plistlib,shutil,subprocess,sys,tempfile,zipfile
repo=pathlib.Path(__file__).resolve().parent.parent
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--app',required=True,type=pathlib.Path,help='Newly built native .app')
p.add_argument('--helper',type=pathlib.Path,help='Optional helper override; must match the archived baseline hash')
p.add_argument('--memory-helper',type=pathlib.Path,help='Opt-in bounded-upload helper matching low-memory-helper.json')
p.add_argument('--hdr-game',type=pathlib.Path,help='Approved HDR game executable; requires the complete HDR runtime')
p.add_argument('--hdr-runtime',type=pathlib.Path,help='Directory containing approved HDR runtime DLLs')
p.add_argument('--compatibility-ipa',required=True,type=pathlib.Path,help='Approved IPA supplying display/IL compatibility binaries')
p.add_argument('--sign',required=True)
p.add_argument('--entitlements',required=True,type=pathlib.Path)
p.add_argument('--provisioning-profile',type=pathlib.Path,help='Refreshed Preview profile; otherwise use the locally cached profile recorded for Preview')
p.add_argument('--output',required=True,type=pathlib.Path)
a=p.parse_args();m=json.loads((repo/'scripts/legacy-baseline.json').read_text())
reference=repo/m['baseline']['ipa'];output=a.output.resolve()
if a.helper and a.memory_helper:p.error('Choose --helper or --memory-helper')
memory_profile=json.loads((repo/'scripts/low-memory-helper.json').read_text()) if a.memory_helper else None
if a.memory_helper and hashlib.sha256(a.memory_helper.read_bytes()).hexdigest()!=memory_profile['helper_sha256']:p.error('Memory helper does not match the reviewed low-memory profile')
if output==reference.resolve():p.error('The reference baseline must remain immutable')
channels=json.loads((repo/'scripts/launcher-channels.json').read_text())
if output in {(repo/i['path']).resolve() for i in channels['ather2d_ios_release']['artifacts']}:
 p.error('Preview must not overwrite a frozen Ather2D release artifact')
info=plistlib.loads((a.app/'Info.plist').read_bytes())
if info.get('CFBundleIdentifier')!=channels['preview']['bundle_id'] or info.get('CFBundleDisplayName')!=channels['preview']['name']:
 p.error('Private package must use the tModLoader Preview name and bundle ID')
profile=a.provisioning_profile
provisioning=channels['preview'].get('provisioning',{})
if profile is None and provisioning.get('profile_uuid'):
 for folder in [pathlib.Path.home()/'Library/Developer/Xcode/UserData/Provisioning Profiles',pathlib.Path.home()/'Library/MobileDevice/Provisioning Profiles']:
  candidate=folder/(provisioning['profile_uuid']+'.mobileprovision')
  if candidate.exists():profile=candidate;break
if provisioning.get('added_device_udid') and profile is None:
 p.error('The refreshed Preview profile is missing locally; provide --provisioning-profile')
if profile:
 provision=plistlib.loads(subprocess.check_output(['security','cms','-D','-i',str(profile)]))
 if not provision['Entitlements']['application-identifier'].endswith('.'+info['CFBundleIdentifier']):p.error('Profile belongs to a different app')
 if provisioning.get('added_device_udid') and provisioning['added_device_udid'] not in provision.get('ProvisionedDevices',[]):p.error('Profile is missing the newly provisioned Preview device')
with tempfile.TemporaryDirectory(prefix='ral-baseline-package-') as directory:
 stage=pathlib.Path(directory);app=stage/'Payload'/a.app.name
 app.parent.mkdir();shutil.copytree(a.app,app,symlinks=True)
 prefix='Payload/RotatingArtLauncher.iOS.app/'
 with zipfile.ZipFile(reference) as z:
  for item in z.infolist():
   if not item.filename.startswith(prefix+'BundledGames/') or item.is_dir() or any(part.startswith('._') for part in pathlib.PurePosixPath(item.filename).parts):continue
   relative=pathlib.PurePosixPath(item.filename.removeprefix(prefix));assert '..' not in relative.parts
   target=app/relative;target.parent.mkdir(parents=True,exist_ok=True)
   with z.open(item) as src,target.open('wb') as dst:shutil.copyfileobj(src,dst)
   mode=(item.external_attr>>16)&0o777
   if mode:target.chmod(mode)
  (app/'embedded.mobileprovision').write_bytes(z.read(prefix+'embedded.mobileprovision'))
 if profile:(app/'embedded.mobileprovision').write_bytes(profile.read_bytes())
 with zipfile.ZipFile(a.compatibility_ipa) as z:
  for name,key in [('tModLoader.Legacy.exe','allowed_game_sha256'),('MonoMod.RuntimeDetour.dll','detours_sha256')]:
   data=z.read(prefix+'BundledGames/tModLoader-1.3/'+name);digest=hashlib.sha256(data).hexdigest();expected=m[key]
   if not (digest in expected if isinstance(expected,list) else digest==expected):raise ValueError('Unapproved compatibility binary: '+name)
   (app/'BundledGames/tModLoader-1.3'/name).write_bytes(data)
 if a.helper:
  if hashlib.sha256(a.helper.read_bytes()).hexdigest()!=m['helper_sha256']:raise ValueError('Helper differs from archived XR baseline')
  shutil.copy2(a.helper,app/'BundledGames/tModLoader-1.3/LegacyTextureStreaming.dll')
 if a.memory_helper:
  shutil.copy2(a.memory_helper,app/'BundledGames/tModLoader-1.3/LegacyTextureStreaming.dll')
  (app/'Assets/low-memory-helper.json').write_text(json.dumps(memory_profile,indent=2)+'\n')
 if bool(a.hdr_game)!=bool(a.hdr_runtime):raise ValueError('HDR game and runtime must be provided together')
 if a.hdr_game:
  if hashlib.sha256(a.hdr_game.read_bytes()).hexdigest() not in m.get('hdr_game_sha256',[]):raise ValueError('Unapproved HDR game')
  shutil.copy2(a.hdr_game,app/'BundledGames/tModLoader-1.3/tModLoader.Legacy.exe')
  for name,digest in m['hdr_runtime_sha256'].items():
   data=(a.hdr_runtime/name).read_bytes()
   if hashlib.sha256(data).hexdigest()!=digest:raise ValueError('Unapproved HDR runtime: '+name)
   (app/'BundledGames/tModLoader-1.3'/name).write_bytes(data)
 if json.loads((app/'Assets/legacy-baseline.json').read_text())!=m:raise ValueError('Build the native app with the current baseline manifest')
 subprocess.run(['xattr','-cr',str(app)],check=True)
 subprocess.run(['codesign','--force','--sign',a.sign,'--entitlements',str(a.entitlements.resolve()),'--generate-entitlement-der','--timestamp=none',str(app)],check=True)
 subprocess.run(['codesign','--verify','--deep','--strict',str(app)],check=True)
 output.parent.mkdir(parents=True,exist_ok=True);pending=output.with_name(output.name+'.pending')
 if pending.exists():raise FileExistsError(pending)
 try:
  subprocess.run(['ditto','-c','-k','--keepParent',str(app.parent),str(pending)],check=True)
  subprocess.run([sys.executable,str(repo/'scripts/verify-legacy-baseline.py'),str(pending),*(['--memory-helper'] if a.memory_helper else [])],check=True)
  pending.replace(output)
 finally:
  if pending.exists():pending.unlink()
 print('Signed baseline package:',output)
