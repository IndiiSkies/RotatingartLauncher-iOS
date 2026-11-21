#!/bin/sh
set -eu
cd /work/helper/native
cargo build --release --locked --target x86_64-unknown-linux-gnu
cp /target/x86_64-unknown-linux-gnu/release/ather2d /out/ather2d-linux-x64
cargo build --release --locked --target x86_64-pc-windows-gnu
cp /target/x86_64-pc-windows-gnu/release/ather2d.exe /out/Ather2D-windows-x64.exe

# Recheck the final shared source after both targets have built.
cargo build --release --locked --target x86_64-unknown-linux-gnu
cp /target/x86_64-unknown-linux-gnu/release/ather2d /out/ather2d-linux-x64
