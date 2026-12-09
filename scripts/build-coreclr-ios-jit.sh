#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
source_dir=$(bash scripts/prepare-dotnet-runtime.sh)
python3 scripts/patch-coreclr-ios-jit.py "$source_dir"
cd "$source_dir"
# Extra arguments go through the runtime's top-level build.sh to MSBuild.
# Use -maxcpucount:N; -numproc is only accepted by lower-level native scripts.
./build.sh -subset clr.runtime+clr.corelib -os ios -arch arm64 -configuration Release \
    -p:NuGetAudit=false -cmakeargs -DFEATURE_INTERPRETER=0 "$@"
./build.sh -subset libs+libs.native -os ios -arch arm64 -configuration Release \
    -p:RuntimeFlavor=CoreCLR -p:NuGetAudit=false -cmakeargs -DSTATIC_LIBS_ONLY=0 "$@"
