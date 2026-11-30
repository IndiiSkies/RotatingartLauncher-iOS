# Legacy IL subscription fallback

Prepare an existing Legacy detour library without modifying any mod archive:

```sh
dotnet run --project scripts/prepare-tmodloader -c Release -- \
  --legacy-skip-il /path/to/MonoMod.RuntimeDetour.dll /new/folder/MonoMod.RuntimeDetour.dll
```

Keep matching MonoMod.Utils.dll and Mono.Cecil.dll next to the output, then run:

```sh
dotnet run --project scripts/test-il-hook-fallback -c Release -- /new/folder/MonoMod.RuntimeDetour.dll
```

Checks both generic and non-generic Modify/Unmodify overloads, unmatched and
repeated removal, that manipulators never execute, and that the original method
remains unchanged. Supported managed On hooks are covered separately by
scripts/test-managed-hooks.

This fallback skips HookGen IL event subscriptions. It does not implement their
IL changes or direct native detours. Mods depending on skipped edits may behave
differently. The standard Legacy preparation path applies this policy too.
Use --detours with scripts/repair-debug-runtime.py to include the updated library
when repackaging a private IPA.
