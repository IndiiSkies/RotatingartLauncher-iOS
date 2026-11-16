#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
runtime=${1:-iossimulator-arm64}
case "$runtime" in
    iossimulator-arm64) sdk=iphonesimulator; architecture=arm64 ;;
    iossimulator-x64) sdk=iphonesimulator; architecture=x86_64 ;;
    ios-arm64) sdk=iphoneos; architecture=arm64 ;;
    *) echo "Expected ios-arm64, iossimulator-arm64, or iossimulator-x64" >&2; exit 2 ;;
esac
if (( $# > 0 )); then shift; fi
native_dir=".artifacts/$runtime"
cmake -S Native -B "$native_dir" -G Ninja -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_SYSTEM_NAME=iOS -DCMAKE_OSX_SYSROOT="$sdk" \
    -DCMAKE_OSX_ARCHITECTURES="$architecture" -DCMAKE_OSX_DEPLOYMENT_TARGET=16.0
cmake --build "$native_dir" --target SDL3-static FAudio-static FNA3D mojoshader theorafile
if [[ -n "${RAL_TERRARIA_EXE:-}" ]]; then
    terraria_aot_dir=$(mktemp -d "${TMPDIR:-/tmp}/ral-terraria-aot.XXXXXX")
    trap 'rm -r -- "$terraria_aot_dir"' EXIT
    dotnet run --project scripts/prepare-terraria-aot/PrepareTerrariaAot.csproj -c Release -- \
        "$RAL_TERRARIA_EXE" "$terraria_aot_dir"
    set -- --artifacts-path "$PWD/.artifacts/terraria-aot-build" \
        "-p:TerrariaAotDirectory=$terraria_aot_dir" "$@"
fi
dotnet build RotatingArtLauncher.iOS.csproj -c Release -r "$runtime" "$@"
