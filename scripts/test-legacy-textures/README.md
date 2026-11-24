# Legacy deferred-texture runtime regression

Run the CPU-only fixture and check each prepared FNA library before packaging:

```
dotnet run --project scripts/test-legacy-textures -c Release -- /path/to/prepared/FNA.dll
```

It checks the deferred constructor and handle-adoption API, preserves caller ownership on successful registration, and verifies that unsupported APIs or malformed headers close the initial archive entry on failure. Missing FNA extensions previously caused a NullReferenceException in Register followed by “Previous entry read stream not closed” during mod unload.

The executable, FNA.dll, LegacyTextureStreaming.dll and TerrariaHooks.dll must come from a compatible prepared profile. In particular, don't overlay a recent deferred-texture executable/helper on an older bundled FNA. A legacy tModLoader version number alone does not establish compatibility.

The downsampling packager now checks this contract before converting an IPA. Use scripts/repair-debug-runtime.py to repair an existing private debug IPA with a matching prepared FNA/helper pair; it validates the API contract, re-signs the app, verifies the signature, and checks the final archive. No game or mod data is part of these tests.
