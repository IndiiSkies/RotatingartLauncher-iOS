# Optional Calamity menu in the personal Legacy debug profile

Legacy Calamity 1.5.1.6 has no modern ModMenu implementation. Music 1.5.1.1 selects its title track through a desktop IL hook. The optional Legacy menu compatibility patch substitutes that selection with a prepared managed call, and draws an external background and logo before vanilla draws its menu controls. It only selects the title track while in the main menu, with both Calamity and its music mod loaded. Selection waits until both the music and fade arrays contain the slot and the track object is populated. Registration happens earlier during mod loading; selecting then can trigger UpdateAudio array errors and tModLoader's automatic mute. It does not invoke runtime detours or modify the mod archives. The original desktop ReplaceTitleMusic IL-hook setting can remain off on iOS.

PrepareTModLoader applies the support to newly prepared Legacy executables. To patch an existing prepared debug installation, run:

```
dotnet run --project scripts/prepare-tmodloader -c Release -- --legacy-menu <prepared-exe> <new-exe>
```

Keep FNA.dll alongside the input for Cecil's type resolution. Back up the existing executable and LegacyTextureStreaming.dll, then replace them with the new executable and newly built LegacyTextureStreaming.dll while the game is stopped.

Fetch optional artwork into the prepared game's MenuAssets/Calamity directory:

```
python3 scripts/legacy-mods/fetch-calamity-menu.py <prepared-game>/MenuAssets/Calamity
```

The fetcher retrieves Logo.png and ClassicMenuBackground.png from a pinned commit of CalamityTeam/CalamityModPublic and records their source URLs and hashes. These are Calamity's assets, not launcher assets. They stay in the user's private game directory; do not include them in launcher/helper distribution archives or IPAs. No game files or artwork are included in this source change.

Remove the external `enabled` marker to restore vanilla presentation, or unload Calamity. Music and artwork also fall back to vanilla if the optional files/mods cannot be used. Gameplay music is not replaced. This supplies a static classic menu background and logo, not the modern 1.4 menu API or its animated effects.

Verification:

```
dotnet run --project scripts/test-legacy-menu -c Release
```

The fixture checks delayed music-array resize, delayed fade-array resize, delayed track population, title selection, gameplay isolation, external artwork drawing and restoration when Calamity unloads. Device verification must additionally check the actual FNA draw/audio paths.
