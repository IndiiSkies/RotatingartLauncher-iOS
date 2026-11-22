#!/usr/bin/env python3
"""Fetch official Calamity menu images for a personal Legacy debug installation.
Images are external game content: do not bundle them in the launcher or helper.
"""
import argparse, hashlib, json, pathlib, urllib.request
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('output',type=pathlib.Path,help='new MenuAssets/Calamity directory')
a=p.parse_args()
commit='1a8cebd27ec5615316b78f71973446b5528d2b78'
base='https://raw.githubusercontent.com/CalamityTeam/CalamityModPublic/'+commit+'/MainMenu/'
a.output.mkdir(parents=True,exist_ok=False)
manifest={'source':'https://github.com/CalamityTeam/CalamityModPublic','commit':commit,'files':{}}
for name in ['Logo.png','ClassicMenuBackground.png']:
 with urllib.request.urlopen(base+name,timeout=30) as response: data=response.read()
 if not data.startswith(b'\x89PNG\r\n\x1a\n'):raise ValueError('Expected PNG: '+name)
 (a.output/name).write_bytes(data)
 manifest['files'][name]={'url':base+name,'sha256':hashlib.sha256(data).hexdigest()}
(a.output/'source.json').write_text(json.dumps(manifest,indent=2)+'\n')
(a.output/'enabled').write_text('Calamity personal debug menu\n')
print('Downloaded external artwork to '+str(a.output))
