#!/usr/bin/env python3
"""Audit and package native releases together with their corresponding source."""
from pathlib import Path
import hashlib,importlib.util,json,os,shutil,subprocess,tempfile,zipfile
ROOT=Path(__file__).resolve().parents[3];N=ROOT/'helper/native';DIST=N/'dist'
spec=importlib.util.spec_from_file_location('shipping',ROOT/'scripts/shipping-audit.py');shipping=importlib.util.module_from_spec(spec);spec.loader.exec_module(shipping)
shipping.EXCLUDED.update({'build','.netlify'});shipping.EXCLUDED.discard('self-host');shipping.EXTENSIONS.update({'.ico','.runtime','.php','.sql'})
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def add(z,p,name):shipping.add_file(z,p,name)
def main():
 windows=json.loads((DIST/'Windows-SIGNING.json').read_text())
 for path in [DIST/'Ather2D-windows-x64.exe',N/'build/resources/win-x64/ather-sideload.exe',N/'build/resources/win-x64/runtime/preparer/PrepareTModLoader.exe']:
  assert windows[path.name]['sha256']==digest(path)
  assert 'Signature verification: ok' in windows[path.name]['verification']
 mac=json.loads((DIST/'macOS-NOTARIZATION.json').read_text())
 assert mac['app']['status']=='Accepted' and mac['dmg']['status']=='Accepted'
 assert mac['sha256']==digest(DIST/'Ather2D-0.2.0-macOS-arm64.dmg')
 subprocess.run(['gpg','--verify',str(DIST/'Ather2D-0.2.0-x86_64.AppImage.asc'),str(DIST/'Ather2D-0.2.0-x86_64.AppImage')],check=True,capture_output=True)
 files=[]
 for file in shipping.source_files():
  rel=file.relative_to(ROOT)
  if rel.parts[0]=='helper':
   keep=len(rel.parts)>2 and (rel.parts[1] in {'native','sideload','assets'} or (rel.parts[1]=='licenses' and file.name.startswith(('dotnet-','Mono.Cecil-','log4net-'))))
   if not keep:continue
  if rel.as_posix()=='scripts/package-release.py':continue
  files.append(file)
 hashes=shipping.audit_source(files)
 for rid in ['osx-arm64','win-x64','linux-x64']:
  runtime=N/'build/resources'/rid/'runtime';shipping.audit_ipa(runtime/'launcher.ipa',runtime/'launcher-manifest.json',rid)
 for platform in ['Windows','Linux','macOS']:
  title='Ather2D - '+platform;output=DIST/(title+'.zip');partial=output.with_suffix('.zip.partial')
  with zipfile.ZipFile(partial,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=6) as z:
   if platform=='Windows':
    add(z,DIST/'Ather2D-windows-x64.exe',title+'/Ather2D.exe')
    resource=N/'build/resources/win-x64'
    for p in sorted(resource.rglob('*')):
     if p.is_file():add(z,p,title+'/resources/'+p.relative_to(resource).as_posix())
    for p in (ROOT/'helper/licenses').iterdir():
     if p.is_file():add(z,p,title+'/resources/licenses/'+p.name)
    add(z,ROOT/'LICENSE',title+'/resources/LICENSE');add(z,N/'THIRD_PARTY_RUST_LICENSES.txt',title+'/resources/THIRD_PARTY_RUST_LICENSES.txt')
   else:
    binary=DIST/('Ather2D-0.2.0-x86_64.AppImage' if platform=='Linux' else 'Ather2D-0.2.0-macOS-arm64.dmg');add(z,binary,title+'/'+binary.name)
    if platform=='Linux':
     for name in [binary.name+'.asc','Ather2D-signing-public-key.asc','VERIFY-SIGNATURE.txt']:add(z,DIST/name,title+'/'+name)
    else:add(z,DIST/'macOS-NOTARIZATION.json',title+'/macOS-NOTARIZATION.json')
   for p in files:
    relative=p.relative_to(ROOT).as_posix();assert digest(p)==hashes[relative];add(z,p,title+'/Source/'+relative)
   z.writestr(title+'/Source/helper/README.md', 'The production helper is implemented in Rust. See native/README.md for build and release instructions.\n')
   z.writestr(title+'/START-HERE.txt',f'''Ather2D 0.2.0 native Rust desktop companion — {platform}

'''+('Extract the entire folder, including resources/, then run Ather2D.exe. Keep resources/ beside the executable. Apple device drivers are required. The EXE, USB bridge and preparation host are Azure Authenticode signed.\n' if platform=='Windows' else 'Open the Developer ID signed, notarized and stapled DMG. macOS Apple Silicon is supported.\n' if platform=='macOS' else 'Verify the detached GPG signature before running the AppImage. Linux x64/glibc 2.36+ and an OpenGL desktop are required. Install/start usbmuxd and iPhone udev support.\n')+'''
Sign into Gumroad in the browser to verify an account-bound Ather2D purchase. Manual license-key entry is disabled. One active desktop session per account; sign-in expires after one hour. Guest purchases must be linked to a Gumroad account/library.

Both tModLoader versions are supported. Game files are downloaded/copied locally; no Terraria or tModLoader payload is bundled in the game-free IPA. Original files, mods and saves stay unchanged.

Corresponding source is in Source/. See Source/helper/native/README.md for build instructions, runtime requirements and limitations, and Source/LICENSE for GPLv3. The native desktop helper does not send analytics. Physical USB installation has not been verified on every operating system.
''')
   z.writestr(title+'/SHIPPING-AUDIT.json',json.dumps({'version':'0.2.0','platform':platform,'source_sha256':hashes,'game_free_ipa':True,'manual_license_key_entry':False,'authentication':'Gumroad OAuth account purchaser-ID match via Netlify','source_credentials_included':False},indent=2))
  with zipfile.ZipFile(partial) as z:assert z.testzip() is None
  os.replace(partial,output);print('Created and verified '+output.name,flush=True)
 (DIST/'PACKAGE-SHA256SUMS.txt').write_text(''.join(digest(DIST/f'Ather2D - {p}.zip')+f'  Ather2D - {p}.zip\n' for p in ['Windows','Linux','macOS']))
if __name__=='__main__':main()
