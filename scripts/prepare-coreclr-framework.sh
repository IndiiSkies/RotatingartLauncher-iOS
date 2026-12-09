#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
managed_dir=${1:?Pass the staged managed framework directory}
if [ "$(uname -m)" != arm64 ]; then
    echo "The pinned framework compiler currently requires an Apple Silicon Mac." >&2
    exit 1
fi
compiler_dir="$PWD/.artifacts/jit/crossgen2"
output_dir="$PWD/.artifacts/jit/coreclr-r2r"
mkdir -p "$compiler_dir" "$output_dir"
package="$compiler_dir/package.nupkg"
if [ ! -f "$package" ]; then
    curl --fail --location --retry 2 --output "$package" \
        https://api.nuget.org/v3-flatcontainer/microsoft.netcore.app.crossgen2.osx-arm64/10.0.14/microsoft.netcore.app.crossgen2.osx-arm64.10.0.14.nupkg
fi
python3 - "$package" <<'PY'
import hashlib, sys
from pathlib import Path
expected = '6dad4e2370ecce5a540d68b4a686bca14cb5a67be61b4db8c5b23700da11494a'
if hashlib.sha256(Path(sys.argv[1]).read_bytes()).hexdigest() != expected:
    raise SystemExit('The pinned Crossgen2 package checksum does not match.')
PY
unzip -qo "$package" -d "$compiler_dir/package"
chmod +x "$compiler_dir/package/tools/crossgen2"
"$compiler_dir/package/tools/crossgen2" "$managed_dir/System.Private.CoreLib.dll" \
    --targetos ios --targetarch arm64 --optimize --optimize-space \
    --custom-pe-section-alignment 16384 --parallelism 4 \
    --reference "$managed_dir/*.dll" --out "$output_dir/System.Private.CoreLib.dll"
cp "$output_dir/System.Private.CoreLib.dll" "$managed_dir/System.Private.CoreLib.dll"
