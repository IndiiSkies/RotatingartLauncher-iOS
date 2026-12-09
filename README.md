# Ather2D for iOS

Current development is the private **tModLoader Preview 0.1.27 (build 48)**,
bundle ID `com.ralaunch.tmltest`. The HDR and terrain-rendering work has **not**
been merged into Ather2D. The frozen packaged Ather2D iOS release remains
**0.1.6 (build 7)**, bundle ID `com.ralaunch.ios`; its desktop companion is 0.2.0.
See [channel records](scripts/launcher-channels.json). Do not replace public
companion launcher IPAs with Preview builds.

## Native desktop companion

The 0.2.0 desktop helper is implemented in Rust for Windows x64, macOS Apple Silicon and Linux x64. See [helper/native/README.md](helper/native/README.md) for builds, signing, account-bound Gumroad OAuth and USB setup. Release archives include only the Rust desktop helper source.

## Public release packaging

Distribute only the game-free launcher and desktop companion. The desktop helper downloads the user's selected tModLoader release directly from the official `tModLoader/tModLoader` GitHub Releases API during setup, prepares local copies, and transfers game files separately over USB. It does not embed the release archive, Terraria files, or prepared game folders in the IPA. Downloading is performed by the desktop helper, not automatically by the iPhone app.

The optional Terraria AOT instructions below are for personal builds only. Those outputs contain game code and must not be used as public release assets. Do not include `.artifacts`, `bin`, `obj`, personal-content folders, signing credentials, or downloaded releases in a source distribution. Run `python3 helper/native/packaging/package.py` after building and signing the native desktop distributions to audit the embedded IPAs and create platform ZIPs containing the binary and clean corresponding project source. The source distribution excludes generated runtime assets; its build instructions explain how to regenerate them.

An experimental iOS port of [Rotating Art Launcher 2.1.1](https://github.com/FireworkSky/RotatingartLauncher). It targets ARM64 iPhones and iPads running iOS 16 or later. It imports game folders through Files and runs compatible managed SDL3/FNA executables with the .NET 10 Mono interpreter. The native SDL3, FNA3D, FAudio and Theorafile libraries are linked into the app at build time. The port runs without JIT or a jailbreak.

## Install and import

The device IPA requires a valid iOS development signature and a provisioning profile for the target device. Sign it with your sideloading tool, or build a signed copy with the commands below.

In the launcher, tap **+**, browse into a game folder and tap the checkmark. The folder should contain the managed `.exe` or `.dll`, its managed dependencies and its content. For a macOS game bundle, those files are often in `Contents/Resources`. You can also copy the folder into **On My iPhone → Rotating Art Launcher → Games** in Files and refresh the library. Tap the game's entry and select **Play**.

A folder import creates a sandbox copy. Use the Files app to manage imported folders and keep saves you want to retain. The desktop games run in the launcher's process, so a game that crashes or terminates the process can close the launcher.

## Controls and display

Select a game in the library and tap **Controls** before playing. The launcher saves the profile with that game folder. Touch bindings and controller shortcuts accept SDL key names such as `Space`, `Left`, and `Right Shift`, or `Mouse Left`, `Mouse Middle`, and `Mouse Right`.

- In Terraria and tModLoader, drag the left stick to move and the right stick to aim. Both sticks return to center on release. Tap **Aim + use** to toggle using the selected item when you aim. **Use**, **Interact**, **Jump**, **Inventory**, **Heal**, and **Map** can be rebound. Tap **Pause** to open the in-game options. Tap NPC dialogue choices, hotbar slots, and menus directly. The world fills the display, and the touch controls fit inside the safe area. Re-run tModLoader preparation to add safe-area positioning to the in-game HUD of an existing installation.
- Beside the keyboard are **Smart cursor**, **Toggle minimap**, and **Custom controls** icons. Smart cursor sends Left Ctrl and minimap sends Tab by default; change these in Controls if your game uses other keys.
- Tap the cog to edit touch controls. Hold an empty area to add a button, enter its key or hotkey, and optionally name it. The normal letter-and-number keyboard stays available, with optional **Ather2D Hotkey** special keys above it; a single key such as `R` or `1` needs no modifiers. Drag controls to move them, tap a control to rebind it, or use its × to remove it. The restore icon brings removed controls back. The top-right × saves the layout per game and displays **Custom keybinds saved**. Positions adapt to the screen's safe area and orientation.
- In the inventory, tap an item for left-click or hold it still for half a second for right-click (for example, to open a starter bag). Move your finger to drag instead.
- **Tap and drag** aims at the touch position and holds the left mouse button. **Aim only** lets you aim without clicking. **Trackpad** moves the pointer relative to your finger.
- A physical keyboard, mouse, and supported controller use SDL input. Controller shortcuts can also emit keys or mouse buttons, and the right analog stick can optionally aim the mouse. Turn **On-screen controls** off to hide the overlay.
- Using a physical keyboard, mouse, or trackpad hides the touch controls. Touch the game screen to show them again. An active touch gesture keeps the controls visible until that gesture ends.
- Terraria and tModLoader request the iOS keyboard when a game text field is active. Tap the keyboard icon at the bottom left to open it manually. Tap the icon above the keyboard to dismiss it.

The supported Terraria build requests landscape and resizes its backbuffer to the selected drawable size after loading. In **Controls → Render scale**, **Automatic** uses native resolution with Metal on the simulator, 50% with OpenGL ES on the simulator, and 75% on physical devices. Percentage presets use the screen’s native pixel density in both JIT and JITless. The **Native** preset uses that full density; use **Custom…** for a fixed absolute scale. tModLoader’s **Performance mode** defaults to On and uses 50% under **Automatic**, skips frames when needed, and reduces water and background effects. Explicit render-scale selections take priority. Touch and pointer coordinates follow the window at every scale.

Choose **Render scale → Custom…** for an exact scale from **0.5× to 3× pixels per UIKit point**, applied next game launch. For example, 1× renders an 844 × 390-point window at 844 × 390 pixels; 3× renders it at 2532 × 1170. Custom scale overrides the screen's starting scale and performance-mode automatic selection. Higher scales increase graphics memory use. On a 3× screen, 50% means 1.5× and 75% means 2.25× in both runtime modes; Custom 0.5× always means 0.5 pixels per point.

**Graphics backend → Automatic** selects Metal for the supported Terraria build when the GPU meets the required Metal family check. The launcher enables SDL's Metal backend on Apple2-capable iOS simulators for Terraria. **OpenGL ES** remains available as a manual compatibility option.

## Build

Use Xcode 26 with the iOS SDK, the .NET 10 SDK, CMake and Ninja. Select Xcode with `xcode-select` if your Mac has several Xcode installations.

Every branch push can build bundled and game-free Preview IPAs and publish a GitHub prerelease through [the Preview IPA workflow](docs/preview-ipa-workflow.md). Set up its pinned bundled-game input once before the first run.

```sh
dotnet workload install ios
./scripts/build-ios.sh iossimulator-arm64
./scripts/build-ios.sh ios-arm64 -p:EnableCodeSigning=false -p:BuildIpa=true
```

On an Intel Mac, pass `iossimulator-x64` for the simulator. The script downloads the native sources from pinned revisions and builds them for the selected SDK. SDK outputs are under `bin/Release/net10.0-ios/<runtime>/`.

### Optional local Terraria AOT build

Set `RAL_TERRARIA_EXE` to an absolute path to the supported macOS Steam Terraria 1.4.5.6 executable. Keep its matching `FNA.dll` beside it.

```bash
RAL_TERRARIA_EXE="/absolute/path/to/Terraria.exe" ./scripts/build-ios.sh iossimulator-arm64
```

The build stages and patches a copy of the executable, then compiles Terraria and its matching FNA drawing library with Mono AOT. The interpreter stays enabled for imported games. The app still needs the original game folder imported for its content and selects the bundled Terraria assembly only for the supported executable hash. Build outputs are under `.artifacts/terraria-aot-build/` and contain files from your local Terraria installation.

For an unsigned device build, pass `ios-arm64 -p:EnableCodeSigning=false -p:BuildIpa=true`. Build without `RAL_TERRARIA_EXE` to use the ordinary interpreter build.

For a signed ARM64 build, select a bundle identifier covered by your provisioning profile.

```sh
./scripts/build-ios.sh ios-arm64 -p:BuildIpa=true \
  -p:ApplicationId=com.example.ralaunch \
  -p:CodesignKey="Apple Development: Your Name" \
  -p:CodesignProvision="Your development profile"
```

## Experimental tModLoader

The iOS interpreter build supports a local port of Steam tModLoader **2026.03.3.0**.
The preparation tool requires the original macOS Steam Terraria **1.4.5.6** resources
and writes a new folder. Use the interpreter build for this preview. Regenerate an
older prepared folder for the gameplay rendering fix in the controls build.

```bash
steam="$HOME/Library/Application Support/Steam/steamapps/common"
dotnet run --project scripts/prepare-tmodloader -c Release -- \
  "$steam/tModLoader" \
  "$steam/Terraria/Terraria.app/Contents/Resources" \
  "$HOME/Downloads/tModLoader-iOS"
```

1. Copy the original Terraria `Contents/Resources` folder and name the copy `Terraria`.
2. Import that folder and the prepared tModLoader folder into the same launcher library.
3. In **Files → Browse → On My iPhone → tModLoader Preview → tModLoader**, access
   the live desktop-style data directory. It includes `Mods`, `ModConfigs`,
   `Players`, `Worlds`, `ResourcePacks`, and files tModLoader generates as it runs.
   The launcher creates these folders when it discovers a prepared installation.
   The imported game binaries and assets are under `Games/tModLoader`.
4. Copy local `.tmod` files into `tModLoader/Mods` in Files, or select
   **Import Mods** from the tModLoader entry in the launcher. Enable imported mods
   in **Workshop → Manage Mods**. Quit gameplay before copying in world or player files.

The port runs offline with the launcher's SDL3 and Metal stack. Steam Workshop downloads
and desktop native detours are unavailable. Mods that call tModLoader's runtime-hook
API during loading receive a platform error. On the iPhone 16 Pro simulator,
a local test mod completed loading and a second test mod that requested a runtime
detour was disabled. Continuing after the error loaded the compatible mod and
opened the main menu. Cold startup took about a minute. Physical-device gameplay
and world generation remain unverified.

## tModLoader 1.3 Legacy

The legacy port targets Terraria 1.3.5.3 and [tModLoader v0.11.8.11](https://github.com/tModLoader/tModLoader/releases/tag/v0.11.8.11). Extract the official macOS release and prepare it using the supported local Steam Terraria resources.

```sh
steam="$HOME/Library/Application Support/Steam/steamapps/common"
legacy="/path/to/legacy/app/Contents/MacOS"
dotnet run --project scripts/prepare-tmodloader -c Release -- --legacy \
  "$legacy" "$steam/Terraria/Terraria.app/Contents/Resources" \
  "$HOME/Downloads/tModLoader-1.3"
```

Import the prepared folder in the launcher. Use **Files → On My iPhone → tModLoader Preview → tModLoader-1.3** for legacy saves, settings, and mods. Place legacy `.tmod` files in `Mods` or use **Import Mods** in the launcher. Enable them in the game's **Mods** menu.

For an existing iOS Legacy installation, close the launcher and copy `FNA.dll`, `LegacyTextureStreaming.dll`, and `tModLoader.Legacy.exe` from the same prepared output into the existing Legacy folder under **Games**. Copy both DLLs before replacing the executable. Player, world, and mod data live in the separate `tModLoader-1.3` folder beside **Games**.

For Fargo’s Mutant Mod v2.4.2, prepare the original Legacy archive with `dotnet run --project scripts/prepare-tmodloader -c Release -- --fargo-legacy <original Fargowiltas.tmod> <new Fargowiltas.tmod>`. Use the patched archive with the current Legacy loader. The loader runs Fargo’s content-loading steps directly.

### Managed Legacy hooks

Append `--on-hooks scripts/legacy-mods/managed-hooks.txt` to the Legacy preparation command for the tested Legacy mod pack hook set. To provide a custom hook set, pass its manifest to `--on-hooks`. Put one event per line in the manifest, for example `On.Terraria.Item::AffixName`. For overloaded methods, use the event name from `TerrariaHooks.dll`, including its overload suffix. Lines beginning with `#` are comments.

The game executes these hooks as managed delegates and supplies the original method through the usual `orig` parameter. Copy the prepared `TerrariaHooks.dll` together with `LegacyTextureStreaming.dll` and `tModLoader.Legacy.exe` when updating an existing folder. Unsupported HookGen `IL.*` subscriptions use the XR warning-only fallback: generic and non-generic registration log a diagnostic and return without executing the manipulator; removal is harmless. The original method is unchanged, and the subscription generates no popup or termination. Direct `ILHook` construction and native MonoMod detours remain unsupported.

The two local diagnostic mods are available in `dist/tModLoader-1.3-Mods`. **RAL Smoke Test** logs its load and setup callbacks. **RAL Runtime Hook Test** deliberately requests a runtime detour to exercise the loader's error handling. To rebuild them with Mono's C# compiler and Python 3, run:

```sh
python3 scripts/legacy-mods/build.py "$legacy/tModLoader.exe" dist/tModLoader-1.3-Mods
```

On the iPhone 16 Pro simulator, the port reached the main menu over Metal with the smoke test enabled. The hook test was automatically disabled. World generation and physical-device gameplay remain unverified.

## Compatibility

- An imported FNA test game was verified on the iPhone 16 Pro simulator. It rendered with OpenGL ES 3 and returned to the launcher on exit. The ARM64 device IPA was built and inspected. Physical-device execution remains unverified.
- The macOS Steam build of Terraria 1.4.5.6 (Steam build 22266454) has an experimental offline path. Import the `Contents/Resources` folder with the original `Terraria.exe`, `FNA.dll`, and `Content` together. The launcher verifies the exact executable hash and applies compatibility changes in memory. Steam services, desktop RGB peripherals, and the desktop screenshot encoder are unavailable in this mode.
- The tested Terraria build passed Steam initialization, started graphics and audio, saved settings and submitted frames on the iPhone 16 Pro simulator. The main menu was visible in the simulator. Physical-device gameplay remains unverified. Other vanilla Terraria builds, Celeste, Stardew Valley and SMAPI remain unverified.
- Desktop native libraries, the Android MonoMod patches, GOG downloads, EasyTier networking and the Android touch layout editor remain outside this port. SDL provides the runtime input path.
- The loader targets pure managed executables using the app’s linked native libraries. Platform-specific services, other native dependencies, or runtime detours can require game-specific changes.

The interpreter and static native linking approach follows the [Microsoft iOS interpreter documentation](https://learn.microsoft.com/en-us/dotnet/maui/macios/interpreter) and the [FNA guide for Apple platforms](https://github.com/FNA-XNA/docs/blob/main/docs/appendix/Appendix-C%3A-FNA-on-Apple-Platforms.md). The build adds an SDL base path override so FNA can locate content in the imported game folder. FNA3D uses SDL3 window properties to bind the iOS OpenGL drawable.

## License

The port retains the upstream GPLv3 [license](LICENSE), icon and game labels. The native libraries retain their own [license notices](Assets/Notices). Supply your own game files.

## Continuing private iPhone baseline

The user superseded the build-40 selection and restored the XR v0.1.27/build-43
runtime from `dist/debug-300-before-xr-rollback.ipa`. Keep that archive immutable.
Use its complete image/font streaming, automatic performance/compression settings,
editable controls and warning-only unsupported IL fallback. Do not substitute
font-only or eager vanilla loading. [Project guidance](AGENTS.md) and the
[baseline manifest](scripts/legacy-baseline.json) define the required binaries.
Private IPAs must pass `python3 scripts/verify-legacy-baseline.py <ipa>` and stay
at or below 300,000,000 bytes. Graphics and compressed audio remain unchanged.

## Experimental CoreCLR JIT backend

For the macOS development companion, see
[Preview Dev JIT](dev-jit-companion/README.md). It provides a device picker,
automatic debugger attachment and JIT status without using Terminal. It is
separate from the released desktop companion and the planned AltServer release
activation path.

The launcher UI and existing JITless game path retain the installed .NET 10 Mono
runtime. An opt-in, separate CoreCLR game backend is being developed against
upstream .NET 10.0.14. It uses distinct RX and writable Mach mappings; a C-only
hosting boundary prevents managed objects from crossing between garbage
collectors. No tmlpocket2 code is imported. The pinned game binaries and streaming
behavior remain unchanged.

Build the runtime with `bash scripts/build-coreclr-ios-jit.sh`, then stage the
backend with `bash scripts/stage-coreclr-experiment.sh`. Pass an absolute
`RALCoreClrExperimentDirectory` pointing to `.artifacts/coreclr-experiment`
and a separate `--artifacts-path` when building the iOS launcher. The experiment
requires signing nested native libraries as well as the app.

Use **Release configuration** for the private launcher, including development
JIT builds, to preserve the optimized Mono/JITless configuration:

```sh
dotnet build RotatingArtLauncher.iOS.csproj -c Release -r ios-arm64 \
  --artifacts-path .artifacts/coreclr-release \
  -p:RALCoreClrExperimentDirectory="$PWD/.artifacts/coreclr-experiment" \
  -p:EnableCodeSigning=false
```

Sign the resulting app with the development provisioning profile before using
the companion. Native debugger attachment for CoreCLR does not require enabling
Mono's managed debugger or using a Debug launcher build.

Staging precompiles the matching iOS CoreLib with checksum-pinned Crossgen2
10.0.14 on Apple Silicon. Its executable sections use 16 KB alignment and are
authorized after relocation; the game, mods and emitted methods retain JIT.
The runtime reuses a 64 MiB executable address pool authorized once at startup,
so ordinary method compilation does not pause the process for each allocation.
The authorization adds a noticeable cold-start cost. Use USB for the debugger:
Wi-Fi round trips can make cold startup take many minutes.

CoreCLR's managed heap has a hard limit derived from the current iOS process
memory budget, leaving space for Metal, Mono/UIKit, native JIT allocations and
code mappings. Each method is compiled once with full optimization; tiered
compilation, PGO and on-stack replacement are disabled. This avoids retaining
slow quick-JIT code or compiling a second code version in the background, at
the cost of more compilation work on first use. The host writes bounded per-session
telemetry to `Logs/ral-coreclr-memory.log` beside the game's client log.
After a JIT game has started, restart Preview before playing again or switching
runtimes. Switching to JIT after a JITless game also requires a fresh process;
otherwise retained game assemblies and event handlers can multiply memory use
and bind mods to stale state. Repeated JITless play retains its baseline behavior.

For the device self-test, launch the experimental app suspended with
`--ral-coreclr-self-test`, create an LLDB target using its local executable,
import `scripts/coreclr_ios_jit.py`, attach, then continue. Keep LLDB attached.
The backend fails closed if its RX allocations are not acknowledged by the
helper. The self-test must return 42 from freshly emitted, compiled managed code.
A debugger flag or successful interpreter execution alone does not establish JIT.

The iPhone 13 capability test passes compiled dynamic code, named cultures,
direct and reflected exception handling, and a forced compacting collection.
The iOS runtime patch also strips PAC from unwound instruction pointers using
the hardware's address layout. The desktop mask leaves PAC bits on this device.
These checks validate the runtime, not game compatibility or rendering.

The CoreCLR host also corrects three invalid IL sequences in the pinned prepared
Legacy image in memory: the archive-cache stack merge, the sound hook's missing
`SlotId` boxing and the Marble world-generation hook's missing `Slab` boxing.
The hooks and their original fallbacks remain active.
The image on disk, streaming implementation and Mono/JITless path are unchanged.
The device self-test compiles all three corrected methods against the real imported
game without opening archives or modifying saves.
Other Legacy hooks and individual mods still require device compatibility checks.

The experimental Controls screen offers `Runtime: JITless` (default) or `JIT`
for Legacy. The launcher also has **JIT** and **JITless** buttons at the top,
which update those same settings for the imported Legacy games. A separate pill
reports whether the Mac helper can currently authorize executable memory;
selecting JIT alone does not enable it. For an unattended development launch, use the same suspended launch
and debugger procedure with `--ral-coreclr-game-test`; this selects Legacy for
that process without changing its saved runtime preference. Pass
`process handle -p true -s false -n false SIGSEGV SIGBUS SIGPIPE SIGUSR1 SIGUSR2 SIGKILL` before continuing.
The helper must remain attached while the game allocates executable pages.
`python3 scripts/run-coreclr-ios-jit.py --device <CoreDevice-ID> --app <signed.app>`
automates suspended launch and attachment for an already installed matching app.
Wait for the attachment stop at dyld, then enter `continue`. CoreDevice attachment
is asynchronous; automatically continuing from startup commands can race it.
Add `--mode self-test` or `--mode game-test` for the development checks above.

On the iPhone 13, the experimental backend loads the Legacy mod pack and enters
a world. After the in-memory IL corrections, the user verified movement, hotbar
selection, all six action buttons and the pause menu. The JITless backend remains
the default. Cold startup still includes debugger authorization (about 22 seconds
over the tested USB connection), and the helper must remain attached. Broader
gameplay and mod compatibility testing remains open. This is not a JIT release.
