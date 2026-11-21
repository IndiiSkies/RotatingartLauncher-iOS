# Legacy mod assembly identity regression

Run from the repository root:

```sh
dotnet run --project scripts/test-legacy-mod-loading/TestLegacyModLoading.csproj -c Debug
dotnet run --project scripts/test-legacy-mod-loading/TestLegacyModLoading.csproj -c Release
```

The harness links the real `LegacyModAssemblyLoader.cs` source. Its fixtures are tiny synthetic contracts named Terraria, FNA and Newtonsoft.Json, not copies of those projects or their implementations. No game installation, mod download, Apple account or iOS toolchain is required.

It loads conflicting copies of the game/framework contracts into the default and game contexts, reproducing the original "no class extending Mod" discovery failure before the fix. It then checks mod entry-type discovery, shared game/FNA/JSON identity, normal framework types, fallback to the mod dependency resolver and isolation between repeated loads. The original three-argument loader API is retained so existing prepared Legacy executables can use an updated `LegacyTextureStreaming.dll` without being rewritten.

These are desktop .NET regression checks in Debug and Release configurations. They do not substitute for testing the actual iOS Release/interpreter build on a device.

`TestLegacyModLoading.iOS.csproj` runs the same checks with the iOS Mono interpreter. Build the desktop Release fixtures first, then build this project with `-c Release -r iossimulator-arm64` and install its generated app on an isolated simulator. It uses a separate test bundle identifier and never installs or modifies the desktop helper or the production iOS app.

For an existing prepared Legacy installation, rebuild `scripts/legacy-texture-streaming/LegacyTextureStreaming.csproj` in Release and replace its `LegacyTextureStreaming.dll` in the prepared game's directory. Fully close the iOS launcher before replacing the file and relaunch afterward. Rebuilding only the iOS IPA or using an older packaged desktop preparer does not update this game-side DLL automatically. Desktop helper binaries and release packages are intentionally unchanged by this patch.
