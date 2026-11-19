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
2. **Choose a supported tModLoader release:** Select modern **2026.03.3.0** or **1.3 Legacy v0.11.8.11**. The exact allowlisted official GitHub release is downloaded into a private job directory under `os.tmpdir()` (the operating system's temp folder, not a literal root `/temp`). Downloads are streamed, size-checked, checked against GitHub's SHA-256 digest when available, and archives are checked for unsafe paths before extraction. Terraria is copied from Steam to that temporary job using a clean-copy allowlist. Both profiles require the supported macOS Steam Terraria 1.4.5.6 resources; exact existing preparation hashes still apply. Other tModLoader releases are not offered because there are no compatible preparation profiles for them yet. Source Steam manifests must indicate a completed installation.
3. **Build without game content:** Snapshot the chosen source checkout, run the existing preparation tool on local copies, and compile an unsigned device app using `scripts/build-ios.sh`. The app is checked for known embedded game payload paths/names before packaging. No game files are merged into it. Prepared files are copied and verified into a separate `personal-content` folder outside Payload. This contains `Terraria` plus either `tModLoader` or `tModLoader-1.3`. No source directory is moved or removed by the copy operation; only the helper-owned temporary job is cleaned up at the end. A receipt records the game-free IPA hash and source Steam build IDs. The preparation tool still validates exact supported versions.
4. **Apple authentication and installation:** A Rust subprocess uses `isideload`, the signing library used by iLoader. It selects a USB-connected device, prompts for Apple credentials/2FA and team, signs the game-free app and installs it. Certificate revocation requires explicit selection. Unlock and trust the device and enable Developer Mode when iOS requests it. Signing limits and expiry depend on the Apple account.
5. **Separate USB content transfer:** Immediately after installation, the same selected device and actual signed bundle identifier are used to access the app's file-sharing Documents directory through House Arrest/AFC. Keep the app closed while transferring. Local files are checked for unsafe paths and symlinks, uploaded to a fresh `.ather-transfer-*` staging directory, and read back in bounded chunks for SHA-256 verification. Only fully verified game folders are renamed into `Documents/Games`. Existing game folders are skipped entirely; no player/world/mod folders are overwritten or deleted. The app reads its library when opened, without needing a bundled-game bootstrap.
6. **Retry after interruption:** Once app installation succeeds, the helper remembers the selected device UDID and signed bundle ID in memory. **Retry game transfer** reconnects only to that USB device, without signing again or requesting Apple credentials. An interrupted staging directory remains separate from Games and can be removed manually in Files. No recursive deletion is performed on the phone. If the helper is restarted, rebuild/install again to establish the target; completed game folders are preserved. The two game folders are published separately, not as an atomic pair: if publication of the second folder fails, the first remains available and retry skips it.

## Clean copy policy

Only `Content` and explicitly allowed vanilla runtime files (including Terraria.exe, FNA.dll and required companion assemblies) are copied from the original installation. Unrecognized root folders/files, personal settings, screenshots and caches are not swept into the copy. Prepared loader outputs retain their managed runtime files, profile marker, Content and Libraries.

At every depth the copy excludes Players, Worlds, Mods, ModConfigs, ResourcePacks, saves, logs, screenshots and backups, plus player/world/mod/map/backup file extensions. Originals, including excluded files, remain unchanged. Required content symlinks are rejected; copies never follow links outside the source tree. Verified publication copies to a unique destination-side staging directory, compares tree hashes, then renames only that newly created copy into place. Existing destinations are not replaced.

This is a runtime/content allowlist plus personal-data exclusions, not a Steam depot file-manifest audit. It cannot identify a user-modified texture that replaces an official file at the same Content path. For pristine asset bytes, verify Terraria's files through the official Steam client before setup.

## Credentials and authentication services

Apple credentials travel only through local process pipes, never shell arguments, environment variables or log files. The helper does not persist the password. isideload uses system keyring storage for its signing material. The UI explicitly requires acknowledgment of isideload's default **remote anisette provider** before starting Apple authentication. This is a third-party authentication dependency, not an Apple-hosted sign-in web page. Review/pin its configuration before a production release. Unknown signer diagnostics are suppressed rather than exposing account data. Build output is visible in memory, not written to a helper log file.

The signer is based on the MIT-licensed isideload minimal example and pinned to commit `326e56229d0727cb6e7b34c8cf03e37e2cd3e17d`. No iLoader GUI, name, logos or media are embedded. See THIRD_PARTY_NOTICES.md.

## Outputs and limitations

Each build is created under Electron's userData directory, in `personal-builds/personal-*`. **Show game-free IPA** reveals the unsigned app archive. Each job contains the source snapshot, separate clean personal-content folders, game-free IPA and receipt. Download archives and temporary prepared data are cleaned up with their owned temp job. Game content is not included in the desktop product or IPA. Personal-content folders still contain copyrighted game files and must remain local. Earlier merged IPAs made by previous helper versions are not automatically deleted or changed; remove them manually if no longer needed.

No device serial check, destructive invalidation or file encryption is added. USB target selection prevents accidentally sending a retry to another phone; it is not DRM. Separating content prevents sharing the IPA from also sharing Terraria, but does not stop a user copying their Documents files. Existing games are preserved even when a new build contains newer content. For intentional game updates, back up saves and manage the old game folders explicitly. Source and prepared local folders can be large; remove old job folders when no longer needed.

Cancel stops the build process group or signer/transfer process. Failed jobs are not offered for installation. A USB interruption leaves unpublished staging files; retry starts a new staging directory, so ensure adequate free space before retrying. No user data is deleted to recover space.

The current launcher preparation includes existing offline/mobile compatibility patches. This helper does not add new Steam authentication bypasses, but those existing patches require their own review; wrapping them in a desktop workflow is not legal clearance. Separate USB transfer avoids shipping game files with the desktop product or IPA but does not resolve GPL/FNA compatibility, Terraria license terms, Apple distribution requirements or commercial permissions. No payment gate or legal clearance is included.

Full Steam login/download, Xcode compilation against supported real game files, Apple authentication, signing and physical-device installation/content transfer require user accounts/hardware and must be validated end-to-end before distribution. Unit tests alone do not establish those results.
