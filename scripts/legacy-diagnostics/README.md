# XR rendering diagnostics

Temporary read-only probes for the archived XR build. Keep FNA.dll,
LegacyTextureStreaming.dll, On hooks, IL fallback and graphics settings unchanged.

```sh
dotnet run --project scripts/prepare-tmodloader -c Release -- --legacy-probe /path/tModLoader.Legacy.exe /new/path/tModLoader.Legacy.exe
```

Install the patched game and `LegacyDiagnostics.dll` together while the app is
stopped. The probes record frame/backbuffer/target dimensions, camera/lighting
state, deferred-texture state, caught drawing exceptions and generation-pass
memory. They do not alter target sizes, lighting, texture loading or exception
handling. Original engine files must be retained for removing the probes.

```sh
dotnet build scripts/test-legacy-probe/fixture -c Release
dotnet run --project scripts/prepare-tmodloader -c Release -- --legacy-probe scripts/test-legacy-probe/fixture/bin/Release/net10.0/Fixture.dll /new/path/Fixture.dll
dotnet run --project scripts/test-legacy-probe -c Release -- /new/path/Fixture.dll
```

The execution fixture checks plain/nested catches, finally blocks, the original
draw logger and generation pass. Diagnostic logs start with `RALDIAG`.

The separate `--legacy-zip-read <old.dll> <new.dll>` compatibility patch repairs
DotNetZip's obsolete SecurityPermission reference in ReadWithRetry. The iOS
read path uses Stream.Read and propagates real IO errors. Verify its actual ZIP
format with `dotnet run --project scripts/test-legacy-zip -c Release -- <new.dll>`.
This tests serial/parallel archives, companion files and real read failures.
