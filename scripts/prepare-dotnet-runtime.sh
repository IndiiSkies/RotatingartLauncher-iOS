#!/usr/bin/env bash
# Print only the verified source directory on stdout.
set -euo pipefail
cd "$(dirname "$0")/.."
revision=6aa72daa24f66c01c3d7b6a32519e9d21396deec
archive_sha=d4bce924ecdf2208618f94ef962827a00d01f34f55150ee50542b3e25c443e67
work="$PWD/.artifacts/jit"
archive="$work/runtime-10.0.14.tar.gz"
source_dir="$work/runtime-$revision"
mkdir -p "$work"
if [[ ! -f "$archive" ]]; then
    curl --fail --location --show-error "https://github.com/dotnet/runtime/archive/$revision.tar.gz" -o "$archive.partial"
    mv "$archive.partial" "$archive"
fi
echo "$archive_sha  $archive" | shasum -a 256 --check >&2
# Production generators link shared source files from tests directories.
# Use a new marker so existing, previously pruned extractions are repaired too.
if [[ ! -f "$source_dir/.ral-extracted-complete" ]]; then
    tar -xzf "$archive" -C "$work"
    touch "$source_dir/.ral-extracted-complete"
fi
printf '%s\n' "$source_dir"
