# Ather Desktop Helper

Electron desktop companion for the current iOS launcher source tree. **macOS only for compilation**: Windows Steam files do not match this repository's preparation tool, and compiling the iOS app requires Xcode. This is a local build-install-transfer workflow. The IPA contains no game payload; games travel separately over USB. No payment implementation is included.

## Run

Install Node.js, Rust, Xcode with its selected command-line tools, .NET 10 SDK with the iOS workload, CMake and Ninja. Install the official macOS Steam client and sign in with the user's own account.

```sh
cd helper
npm ci
npm run bridge
npm start
```

`npm test` exercises Steam library parsing, partial-download rejection, game-free archive separation and source preservation; `cargo test --manifest-path sideload/Cargo.toml` tests transfer interruption and existing-game preservation. `npm run test:ui` launches a real Electron renderer and verifies preload access and action gating without logging into accounts. `npm run dist` builds the native signer and an unpacked Electron Mac app; automatic desktop certificate discovery is disabled. Release signing/notarization of the desktop app is a separate deployment step. The packaged helper detects a surrounding launcher checkout when launched from helper/dist, or restores the last valid selected source folder. Otherwise the Build action opens a folder picker. Choose the project root containing RotatingArtLauncher.iOS.csproj and scripts/build-ios.sh; the selection is validated and remembered. Source is never assumed to live inside the helper app bundle. The desktop app does not bundle the checkout or any game content.

## Actual flow

1. **Steam:** Open the genuine Steam client, sign in there, then acknowledge sign-in in the helper. The helper requests installation of Terraria (105600) using a fixed Steam URI. Steam handles login, licenses and download access. The acknowledgment is not a session-verification mechanism. The helper never reads Steam passwords or session tokens and does not download game depots itself. Steam installs Terraria into its own library; the helper does not redirect that download, change Steam's library configuration, move its files, or alter the installation.
2. **Choose a supported tModLoader release:** Select modern **2026.03.3.0** or **1.3 Legacy v0.11.8.11**. The exact allowlisted official GitHub release is downloaded into a private job directory under `os.tmpdir()` (the operating system's temp folder, not a literal root `/temp`). Downloads are streamed, size-checked, checked against GitHub's SHA-256 digest when available, and archives are checked for unsafe paths before extraction. Terraria is copied from Steam to that temporary job using a clean-copy allowlist. Modern requires the pinned macOS Steam Terraria 1.4.5.6 executable. Legacy does not execute or patch vanilla Terraria.exe: it validates the supported FNA.dll SHA-256 and requires Terraria Content, then overlays the pinned Legacy release assets. A newer vanilla executable alone therefore does not block Legacy; changed FNA versions still fail closed. Other tModLoader releases are not offered because there are no compatible preparation profiles for them yet. Source Steam manifests must indicate a completed installation.
3. **Build without game content:** Snapshot the chosen source checkout, run the existing preparation tool on local copies, and compile an unsigned device app using `scripts/build-ios.sh`. The app is checked for known embedded game payload paths/names before packaging. No game files are merged into it. Prepared files are copied and verified into a separate `personal-content` folder outside Payload. Modern contains `Terraria` plus `tModLoader`; Legacy contains only the self-contained `tModLoader-1.3` folder, without an unrelated vanilla executable. No source directory is moved or removed by the copy operation; only the helper-owned temporary job is cleaned up at the end. A receipt records the game-free IPA hash and source Steam build IDs. The preparation tool still validates exact supported versions.
4. **Apple authentication and installation:** A Rust subprocess uses `isideload`, the signing library used by iLoader. It selects a USB-connected device, prompts for Apple credentials/2FA and team, signs the game-free app and installs it. Certificate revocation requires explicit selection. Unlock and trust the device and enable Developer Mode when iOS requests it. Signing limits and expiry depend on the Apple account.
5. **Separate USB content transfer:** Immediately after installation, the same selected device and actual signed bundle identifier are used to access the app's file-sharing Documents directory through House Arrest/AFC. Keep the app closed while transferring. Local files are checked for unsafe paths and symlinks, uploaded to a fresh `.ather-transfer-*` staging directory, and read back in bounded chunks for SHA-256 verification. Only fully verified game folders are renamed into `Documents/Games`. Existing game folders are skipped entirely; no player/world/mod folders are overwritten or deleted. The app reads its library when opened, without needing a bundled-game bootstrap.
6. **Automatic cleanup:** Successful compilation immediately removes the copied source tree, native/.NET build outputs and unpacked Payload. The IPA and clean content remain only while waiting for step 3. Completing, failing or cancelling signing/transfer removes that entire local job, including the signer's isolated temporary files. A failed installation now requires rebuilding instead of retaining retry files. **Discard build files**, selecting another version/source, starting a new build or closing the helper also deletes the pending job. Quit waits for active work to stop before cleanup. Only one helper instance may run at a time.

On launch, recognized generated jobs left by crashes or older helper versions are removed, along with their registered download temp directories. Force-killing the process or losing power cannot run cleanup at that instant; cleanup occurs on the next launch. Cleanup refuses linked build roots/jobs and never targets source checkouts, Steam installations, game saves, unrelated temp folders, system dependency caches or stored signing certificates. Desktop cleanup does not delete games already installed on the phone.

## Clean copy policy

For staging inputs, only `Content` and explicitly allowed vanilla runtime files (including Terraria.exe, FNA.dll and required companion assemblies) are copied from the original installation. Unrecognized root folders/files, personal settings, screenshots and caches are not swept into the copy. Prepared loader outputs retain their managed runtime files, profile marker, Content and Libraries.

At every depth the copy excludes Players, Worlds, Mods, ModConfigs, ResourcePacks, saves, logs, screenshots and backups, plus player/world/mod/map/backup file extensions. Originals, including excluded files, remain unchanged. Required content symlinks are rejected; copies never follow links outside the source tree. Verified publication copies to a unique destination-side staging directory, compares tree hashes, then renames only that newly created copy into place. Existing destinations are not replaced.

This is a runtime/content allowlist plus personal-data exclusions, not a Steam depot file-manifest audit. It cannot identify a user-modified texture that replaces an official file at the same Content path. For pristine asset bytes, verify Terraria's files through the official Steam client before setup.

## Credentials and authentication services

Apple credentials travel only through local process pipes, never shell arguments, environment variables or log files. The helper does not persist the password. isideload uses system keyring storage for its signing material. The UI explicitly requires acknowledgment of isideload's default **remote anisette provider** before starting Apple authentication. This is a third-party authentication dependency, not an Apple-hosted sign-in web page. Review/pin its configuration before a production release. Unknown signer diagnostics are suppressed rather than exposing account data. Build output is visible in memory, not written to a helper log file.

The signer is based on the MIT-licensed isideload minimal example and pinned to commit `326e56229d0727cb6e7b34c8cf03e37e2cd3e17d`. No iLoader GUI, name, logos or media are embedded. See THIRD_PARTY_NOTICES.md.

## Outputs and limitations

Pending output lives under Electron's userData directory in `personal-builds/personal-*`. **Show game-free IPA** reveals the archive until installation finishes. Builds and content do not persist after closing the helper, and are no longer restored across restarts. **Discard build files** removes the pending output without installing it. Preferences such as the selected source checkout remain.

Only helper-created files are deleted. Original Steam files, personal saves, mods and resource packs remain unchanged. Cleanup failures are reported rather than silently ignored; if disk permissions or locks prevent removal, the next launch retries recognized jobs. Interrupted USB staging on the phone remains separate from playable game folders and can be removed through Files; this desktop cleanup policy does not sweep device storage.

No device serial lock, destructive game invalidation or encryption is added. Separating content prevents sharing the IPA from also sharing Terraria, but does not stop a user copying their Documents files. Existing phone game folders are preserved even when a new build contains newer content. For intentional game updates, back up saves and manage old game folders explicitly.

The current launcher preparation includes existing offline/mobile compatibility patches. This helper does not add new Steam authentication bypasses, but those existing patches require their own review; wrapping them in a desktop workflow is not legal clearance. Separate USB transfer avoids shipping game files with the desktop product or IPA but does not resolve GPL/FNA compatibility, Terraria license terms, Apple distribution requirements or commercial permissions. No payment gate or legal clearance is included.

Full Steam login/download, Xcode compilation against supported real game files, Apple authentication, signing and physical-device installation/content transfer require user accounts/hardware and must be validated end-to-end before distribution. Unit tests alone do not establish those results.
