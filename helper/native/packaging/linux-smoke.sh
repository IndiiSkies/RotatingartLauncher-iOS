#!/bin/sh
set -eu
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq
apt-get install -y -qq --no-install-recommends xvfb xauth libgl1-mesa-dri p7zip-full > /tmp/test-packages.log 2>&1
export LIBGL_ALWAYS_SOFTWARE=1
export XDG_RUNTIME_DIR=/tmp/ather-runtime
mkdir -p "$XDG_RUNTIME_DIR"
chmod 700 "$XDG_RUNTIME_DIR"
mkdir -p /tmp/ather-extracted
7z x -y -o/tmp/ather-extracted /out/Ather2D-0.2.0-x86_64.AppImage > /tmp/extract.log
# This host’s binfmt emulation rejects the AppImage runtime; test the extracted
# AppDir with its bundled library RPATH under the x64 desktop environment.
set +e
xvfb-run -a timeout 8s /tmp/ather-extracted/usr/bin/ather2d > /tmp/native-ui.log 2>&1
result=$?
set -e
if [ "$result" -ne 124 ]; then cat /tmp/native-ui.log; exit 1; fi
set +e
/tmp/ather-extracted/usr/bin/resources/runtime/preparer/PrepareTModLoader > /tmp/preparer.log 2>&1
set -e
if ! grep -qi usage /tmp/preparer.log; then cat /tmp/preparer.log; exit 1; fi
printf 'PASS: Linux GUI remained running under Xvfb/software OpenGL; native preparation host printed usage.\n'
