#!/usr/bin/env python3
"""Build the native Mac binary without embedding the maintainer's local paths."""
from pathlib import Path
import os,subprocess
ROOT=Path(__file__).resolve().parents[3]
env=os.environ.copy();env['CARGO_ENCODED_RUSTFLAGS']='\x1f'.join(['--remap-path-prefix='+str(Path.home())+'=/build/user','--remap-path-prefix='+str(ROOT)+'=/build/ather2d'])
subprocess.run(['cargo','build','--release','--locked','--manifest-path',str(ROOT/'helper/native/Cargo.toml')],check=True,env=env)
binary=ROOT/'helper/native/target/release/ather2d'
assert str(Path.home()).encode() not in binary.read_bytes(),'Local home path embedded in release binary'
print('Native Mac binary built; local filesystem paths remapped.')
