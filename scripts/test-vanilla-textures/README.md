# Legacy vanilla texture streaming checks

Run `dotnet run --project scripts/test-vanilla-textures -c Release` from the repository root.

Checks lazy pixel allocation, complete mip-payload consumption, disposal ownership,
texture metadata adoption, embedded font-page offsets, and fallback for other content.
The fixtures use no GPU and do not include game assets.

The Legacy preparation path applies the FNA reader patch automatically. For an
existing matched deferred-texture FNA library, use:

```sh
dotnet run --project scripts/prepare-tmodloader -c Release -- \
  --legacy-memory /absolute/path/to/FNA.dll /new/output/FNA.dll
```

Deploy the resulting FNA.dll together with the freshly built
LegacyTextureStreaming.dll. Both files are required. Back up existing runtime
files first and restart the app after updating them. This changes resource loading;
it does not modify worlds or saves.
