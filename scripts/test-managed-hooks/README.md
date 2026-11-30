# Prepared managed HookGen regression

Run from the repository root:

```
dotnet build scripts/test-managed-hooks/fixture
dotnet run --project scripts/test-managed-hooks -- scripts/test-managed-hooks/fixture/bin/Debug/net10.0/Fixture.dll
```

The fixture uses the actual Cecil wrapper generator and loads its output into a separate assembly context. It checks no-hook calls allocate no slots, lazy registration before a target has been hooked, typed original chaining, ref argument propagation, duplicate removal, clearing active hooks and re-registration. Unsupported add accessors must throw with the target name; their remove accessors must remain safe during teardown. No game files or mods are required.

Legacy preparation now prepares the entire supported `On.*` surface by default. `--on-hooks` remains an optional restricted profile. To extend an already prepared game/Hooks pair, pass `*` as the manifest argument to `--legacy-extend-hooks`. The output contains `managed-hooks.txt` and `unsupported-hooks.txt`. Constructors, generic targets, value-type receivers, targets without managed bodies and unresolved targets are explicitly guarded. Arbitrary ILHook, native detours and direct RuntimeDetour constructors are not implemented by this profile.

Legacy `IL.*` event subscriptions now warn and do nothing, including generic Modify/Unmodify calls; unsubscribing is harmless. The original methods remain unchanged. Direct ILHook/native-detour constructors still have no supported implementation. No mod archive rewriting is needed for this fallback.
