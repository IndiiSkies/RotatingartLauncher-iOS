# Legacy terrain buffer uploads

Prepare an existing runtime without changing mods:

```sh
dotnet run --project scripts/prepare-tmodloader -c Release -- --legacy-tile-buffers /path/tModLoader.Legacy.exe /path/FNA.dll /new/path/tModLoader.Legacy.exe
dotnet run --project scripts/test-legacy-tile-buffers -c Release -- /new/path/tModLoader.Legacy.exe
```

Checks both tile vertex upload paths and sorted index upload use the dynamic
buffer API with Discard. A deferred upload/draw model checks that a partial
final batch preserves the earlier batch's data. These checks do not replace
visual validation on the device.

SDL GPU queues upload and render commands separately. Legacy's base buffer
SetData overload uses None: a partial update can overwrite data referenced by
queued draws. The dynamic overload with Discard requests separate backing
storage when the previous buffer is still in use. Normal preparation applies
this patch too. Existing On hooks and mod archives are unchanged.
