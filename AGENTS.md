# Project baseline

Follow [.cursor/rules/legacy-runtime-baseline.mdc](.cursor/rules/legacy-runtime-baseline.mdc).
The user's current choice is the XR v0.1.27/build-43 runtime from
`dist/debug-300-before-xr-rollback.ipa`, superseding the build-40 choice.
Use `scripts/legacy-baseline.json` for pinned binaries, streaming settings and
<=300,000,000-byte private IPA constraints. Do not switch to build 40, eager
vanilla/font loading or a font-only experiment without an explicit request.
