# Bounded texture upload staging (optional Preview profile)

This profile keeps the XR engine, FNA, full vanilla/font streaming, terrain/HDR
fixes, hooks, pixels and audio unchanged. It replaces only LegacyTextureStreaming.dll.
It does not enable texture eviction, alter mod behavior, or AOT-compile mods.

Texture upload scratch arrays now use a private configurable ArrayPool, with at
most one retained array per power-of-two bucket up to 512 KiB (under 1 MiB total).
Unlike the shared pool, it has no per-worker thread-local caches. Vanilla/font
skip scratch uses the same pool. Small asynchronous uploads have four queue slots
instead of sixteen: up to 512 KiB of pixel payload in this fast path instead of
2 MiB. Large uploads retain the existing 512 KiB per-upload chunk limit.

These are retention and per-path limits, not a global app memory limit. Concurrent
large uploads can each hold a chunk, and SDL/Metal may have their own staging.
Resident textures, world data and mod allocations are unaffected. Device savings
and loading-time effects have not been measured; fewer queued uploads may slow
loading. GC can retain freed heap pages even when the pool no longer holds arrays.

## Build and package

Build with `dotnet build scripts/legacy-texture-streaming -c Release`.
The reviewed binary hash is recorded separately in `scripts/low-memory-helper.json`;
a changed binary requires reviewing and updating that profile. Do not change the
archived XR helper hash in legacy-baseline.json.

Add this option to the normal Preview baseline packaging command:

```
--memory-helper scripts/legacy-texture-streaming/bin/Release/net10.0/LegacyTextureStreaming.dll
```

Use a distinct private output filename. Existing signing, HDR runtime, baseline
and 300,000,000-byte checks still apply. Packaging writes an extra profile marker
and invokes the verifier with `--memory-helper`. Verify a resulting IPA with:

```
python3 scripts/verify-legacy-baseline.py /path/to/private-candidate.ipa --memory-helper
```

Without that flag the verifier continues to require the archived XR helper.
Neither the frozen build-43 archive nor existing release IPAs are modified.

## Validation

- `dotnet run --project scripts/test-legacy-textures -c Release`
- `dotnet run --project scripts/test-vanilla-textures -c Release`
- `python3 scripts/test-low-memory-package/test_profile.py`

For device comparison use the same world, modpack and graphics settings with
`--ral-memory-trace`. Compare peak footprint/headroom during mod setup, world entry
and exploration, loading duration and steady gameplay. Managed heap alone does
not include native/GPU residency. No extra supported-mod capacity is claimed yet.
