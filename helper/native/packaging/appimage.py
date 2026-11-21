#!/usr/bin/env python3
"""Build a type-2 x64 AppImage from the native Rust helper and platform resources."""
from pathlib import Path
import hashlib,json,os,re,shutil,subprocess,tempfile
ROOT=Path(__file__).resolve().parents[3];N=ROOT/'helper/native';D=N/'dist'
def main():
 with tempfile.TemporaryDirectory(prefix='ather-native-appimage-') as tmp:
  app=Path(tmp)/'Ather2D.AppDir';binary=app/'usr/bin';binary.mkdir(parents=True)
  shutil.copy2(D/'ather2d-linux-x64',binary/'ather2d');(binary/'ather2d').chmod(0o755)
  shutil.copytree(N/'build/resources/linux-x64',binary/'resources')
  shutil.copytree(ROOT/'helper/licenses',binary/'resources/licenses')
  shutil.copy2(ROOT/'LICENSE',binary/'resources/LICENSE');shutil.copy2(N/'THIRD_PARTY_RUST_LICENSES.txt',binary/'resources/THIRD_PARTY_RUST_LICENSES.txt')
  shutil.copy2(ROOT/'helper/assets/icon.png',app/'ather2d.png')
  (app/'ather2d.desktop').write_text('[Desktop Entry]\nType=Application\nName=Ather2D\nExec=ather2d\nIcon=ather2d\nCategories=Utility;\nTerminal=false\n')
  (app/'AppRun').write_text('#!/bin/sh\nset -eu\nAPPDIR="${APPDIR:-$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)}"\nexec "$APPDIR/usr/bin/ather2d" "$@"\n');(app/'AppRun').chmod(0o755)
  (app/'.DirIcon').symlink_to('ather2d.png')
  # This small build asset is shipped with corresponding source packages so
  # packaging does not depend on a previous Ather2D release.
  runtime=N/'packaging/appimage-x86_64.runtime';old=runtime.read_bytes();metadata=json.loads((N/'packaging/appimage-runtime.json').read_text());assert hashlib.sha256(old).hexdigest()==metadata['sha256'] and old[8:11]==b'AI\x02'
  shutil.copy2(N/'packaging/APPIMAGE-RUNTIME-LICENSE.txt',binary/'resources/APPIMAGE-RUNTIME-LICENSE.txt')
  squash=Path(tmp)/'app.squashfs'
  build_script = r"""
set -eu
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq
apt-get install -y -qq --no-install-recommends patchelf libxkbcommon-x11-0 libxcursor1 libxi6 libxrandr2 libxinerama1 > /tmp/bundle-packages.log 2>&1
mkdir -p /package/Ather2D.AppDir/usr/lib /package/Ather2D.AppDir/usr/share/doc /package/Ather2D.AppDir/usr/share/common-licenses
for lib in libX11.so.6 libXcursor.so.1 libXi.so.6 libXrandr.so.2 libXinerama.so.1 libXfixes.so.3 libXrender.so.1 libXext.so.6 libxcb.so.1 libxcb-xkb.so.1 libXau.so.6 libXdmcp.so.6 libbsd.so.0 libmd.so.0 libxkbcommon.so.0 libxkbcommon-x11.so.0 libwayland-client.so.0 libwayland-cursor.so.0 libwayland-egl.so.1 libffi.so.8; do
  cp -L /usr/lib/x86_64-linux-gnu/$lib /package/Ather2D.AppDir/usr/lib/$lib
done
for pkg in libx11-6 libxcursor1 libxi6 libxrandr2 libxinerama1 libxfixes3 libxrender1 libxext6 libxcb1 libxcb-xkb1 libxau6 libxdmcp6 libbsd0 libmd0 libxkbcommon0 libxkbcommon-x11-0 libwayland-client0 libwayland-cursor0 libwayland-egl1 libffi8; do
  mkdir -p /package/Ather2D.AppDir/usr/share/doc/$pkg
  cp -L /usr/share/doc/$pkg/copyright /package/Ather2D.AppDir/usr/share/doc/$pkg/copyright
done
cp -L /usr/share/common-licenses/* /package/Ather2D.AppDir/usr/share/common-licenses/
# RPATH applies to this executable and its loaded libraries, without leaking
# LD_LIBRARY_PATH into the external browser or official Steam client.
patchelf --force-rpath --set-rpath '$ORIGIN/../lib' /package/Ather2D.AppDir/usr/bin/ather2d
mksquashfs /package/Ather2D.AppDir /package/app.squashfs -root-owned -noappend -comp gzip -no-progress
"""
  subprocess.run(['docker','run','--rm','--platform','linux/amd64','--mount',f'type=bind,source={tmp},target=/package','ather2d-rust-builder','sh','-c',build_script],check=True)
  output=D/'Ather2D-0.2.0-x86_64.AppImage';output.write_bytes(old+squash.read_bytes());output.chmod(0o755)
  print('Created native Rust AppImage:',output)
if __name__=='__main__':main()
