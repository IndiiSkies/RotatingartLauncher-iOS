#!/usr/bin/env python3
"""Verify the user's pinned Legacy runtime and <=300 MB private iPhone package."""
import argparse, hashlib, json, pathlib, plistlib, zipfile
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('ipa',type=pathlib.Path)
parser.add_argument('--memory-helper',action='store_true',help='Verify the opt-in bounded-upload helper profile')
a=parser.parse_args()
m=json.loads((pathlib.Path(__file__).parent/'legacy-baseline.json').read_text())
def check(value,message):
 if not value:raise SystemExit(message)
check(a.ipa.stat().st_size<=m['max_ipa_bytes'],'IPA exceeds 300,000,000 bytes')
with zipfile.ZipFile(a.ipa) as z:
 roots=[n.removesuffix('Info.plist') for n in z.namelist() if n.startswith('Payload/') and n.count('/')==2 and n.endswith('.app/Info.plist')]
 check(len(roots)==1,'Expected one app payload')
 root=roots[0];game=root+'BundledGames/tModLoader-1.3/'
 marker=root+'Assets/legacy-baseline.json'
 if marker in z.namelist():
  check(json.loads(z.read(marker))==m,'Embedded baseline manifest differs from the required baseline')
 else:
  check(hashlib.sha256(z.read(root+'RotatingArtLauncher.iOS.dll')).hexdigest()==m['launcher_sha256'],'Unmarked package does not contain the archived XR launcher')
 for name,key in [('FNA.dll','fna_sha256'),('TerrariaHooks.dll','hooks_sha256'),('MonoMod.RuntimeDetour.dll','detours_sha256')]:
  check(hashlib.sha256(z.read(game+name)).hexdigest()==m[key],name+' differs from the required baseline')
 game_hash=hashlib.sha256(z.read(game+'tModLoader.Legacy.exe')).hexdigest()
 check(game_hash in m['allowed_game_sha256'],'Game executable contains changes outside the approved baseline')
 if game_hash in m.get('hdr_game_sha256',[]):
  for name,digest in m['hdr_runtime_sha256'].items():
   check(hashlib.sha256(z.read(game+name)).hexdigest()==digest,'Missing or mismatched HDR runtime: '+name)
 if 'helper_sha256' in m:
  helper_hash=m['helper_sha256']
  if a.memory_helper:
   profile=json.loads((pathlib.Path(__file__).parent/'low-memory-helper.json').read_text())
   check(json.loads(z.read(root+'Assets/low-memory-helper.json'))==profile,'Memory profile marker differs from the reviewed profile')
   helper_hash=profile['helper_sha256']
  check(hashlib.sha256(z.read(game+'LegacyTextureStreaming.dll')).hexdigest()==helper_hash,'Streaming helper differs from the selected XR profile')
 for key,prefixes in [('graphics_index_sha256',('Images/','Fonts/')),('audio_index_sha256',('Sounds/','Wave Bank.xwb','Sound Bank.xsb'))]:
  rows=[]
  for i in z.infolist():
   if i.is_dir() or not i.filename.startswith(game+'Content/') or '/._' in i.filename:continue
   name=i.filename.removeprefix(game+'Content/')
   if name.startswith(prefixes):rows.append((name,i.file_size,i.CRC))
  check(hashlib.sha256(json.dumps(sorted(rows),separators=(',',':')).encode()).hexdigest()==m[key],key+' differs from the approved assets/audio')
 info=plistlib.loads(z.read(root+'Info.plist'))
 if game_hash in m.get('hdr_game_sha256',[]):
  check(info.get('CFBundleDisplayName')=='tModLoader Preview' and info.get('CFBundleIdentifier')=='com.ralaunch.tmltest','HDR preview is incorrectly labeled as Ather2D')
 check({'UIInterfaceOrientationPortrait','UIInterfaceOrientationLandscapeLeft','UIInterfaceOrientationLandscapeRight'}<=set(info['UISupportedInterfaceOrientations']),'Supported iPhone orientations were restricted')
 check(z.testzip() is None,'Archive integrity check failed')
 print('PASS pinned '+m['baseline']['version']+'/build-'+str(m['baseline']['build'])+' runtime, streaming helper, On hooks, IL fallback, unchanged graphics/audio and orientations')
 print('IPA:',a.ipa.stat().st_size,'bytes; package build',info['CFBundleVersion'])
