# Project baseline

This checkout currently produces **tModLoader Preview**, private/non-release,
v0.1.27/build 48 (`com.ralaunch.tmltest`). Its HDR/terrain fixes are NOT merged
into Ather2D. Follow [.cursor/rules/launcher-channels.mdc](.cursor/rules/launcher-channels.mdc)
and [scripts/launcher-channels.json](scripts/launcher-channels.json).
The last packaged Ather2D iOS release is v0.1.6/build 7 (`com.ralaunch.ios`);
the desktop companion version is separately v0.2.0. Preserve its existing IPAs.

Follow [.cursor/rules/legacy-runtime-baseline.mdc](.cursor/rules/legacy-runtime-baseline.mdc).
The user's current choice is the XR v0.1.27/build-43 runtime from
`dist/debug-300-before-xr-rollback.ipa`, superseding the build-40 choice.
Use `scripts/legacy-baseline.json` for pinned binaries, streaming settings and
<=300,000,000-byte private IPA constraints. Do not switch to build 40, eager
vanilla/font loading or a font-only experiment without an explicit request.
