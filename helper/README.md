# Ather2D desktop helper

The current release is the native Rust application in [native/README.md](native/README.md). The Electron implementation below is retained as historical source and is not used by the 0.2.0 release.

# Ather2D Desktop Companion

For public macOS releases, first build the app, install a Developer ID Application identity in Keychain, and run `node src/sign-macos.cjs` from `helper`. If multiple identities are installed, select one using `ATHER_SIGN_IDENTITY` in the build environment. This signs native resources with Hardened Runtime, updates the signed preparation executable's integrity hash, and seals the Electron app. It produces `dist/mac-signed/Ather2D.app` without changing the original build. Signing requires no certificate identities, private keys or Team IDs in project source.

Notarize the signed app using `xcrun notarytool` with credentials stored locally in Keychain, then staple the accepted ticket with `xcrun stapler staple`. Create a DMG from the stapled app and corresponding source, sign the DMG with the same Developer ID Application identity, notarize it, and staple its ticket. Verify the app with `codesign --verify --deep --strict` and Gatekeeper before replacing the public macOS package. An Apple Development signature or a signed-but-unnotarized DMG is not a completed Gatekeeper release. Never add signing credentials to a source archive.

Electron companion for macOS, Windows and Linux. Platform releases include a **game-free iOS IPA**, a self-contained game preparation tool, and the native Apple signing/USB bridge. End users do not need Xcode, Rust, Node.js or .NET. The iOS app is built once on a Mac by the maintainer; game preparation, Apple authentication, signing and transfer happen locally on the user's desktop.

Both supported profiles remain available: tModLoader **2026.03.3.0** and **1.3 Legacy v0.11.8.11**. No payment system is included.

## User setup

- **macOS:** open the Mac helper. USB support is included in macOS. Source compilation is optional and requires Xcode, the .NET 10 SDK/iOS workload, CMake and Ninja.
- **Windows:** install Apple's device drivers (iTunes/Apple Mobile Device Support), then run the helper installer. Unlock the phone, connect it over USB, and accept Trust This Computer. The Windows package contains Windows executables, not Mac binaries.
- **Linux:** use the AppImage or Debian package. Install/start `usbmuxd` and your distribution's iPhone USB/udev support; enable a working desktop keyring/Secret Service for signing credentials. Unlock/trust the phone. AppImages may require FUSE, or can be run with `--appimage-extract-and-run`. Native Linux runtime/GUI system dependencies still apply.

The native builds target the architecture of their build runner. The supplied workflow creates Windows/Linux x64 packages and a Mac package for its runner architecture. This does not imply support for obsolete operating systems or every CPU architecture.

## Steam and compatible game files

1. Sign into the **official Steam desktop client** with the account that owns Terraria. The helper never collects Steam credentials, supplies anonymous access, or implements a Steam network client.
2. The current mobile compatibility code consumes the **macOS Terraria depot on every desktop OS**. A normal Windows Terraria installation uses different framework binaries and cannot simply replace these files.
3. On Windows/Linux, click **Get compatible files in Steam**. The helper copies `download_depot 105600 105603` to the clipboard and opens Steam's console. Paste the command and press Enter. Steam performs authentication, ownership enforcement and downloading. Wait for Steam's **Depot download complete** message before checking files. There is no automated console injection.
4. **Check installed files** looks in Steam libraries and `steamapps/content/app_105600/depot_105603`. Alternatively choose the downloaded depot folder or its `Terraria.app/Contents/Resources` directory. Custom Steam roots can be selected. Linux discovery includes normal and Flatpak Steam paths; Windows checks the standard Program Files locations.
5. A normal complete macOS installation can be used directly. Steam installations/download directories are never moved, modified or deleted by the helper.

The console download location is controlled by Steam. The helper copies the required resources into its own private system-temp job rather than changing Steam's library configuration. A detected depot directory alone is not proof of a completed download: wait for Steam's completion message. Steam may refuse unavailable content; the helper does not override that refusal.

Modern still requires the exact pinned macOS Terraria executable hash. Legacy validates its pinned loader executable plus the required FNA.dll hash and Content, not the unrelated vanilla executable; a newer vanilla executable by itself does not block Legacy. Legacy's own content overlays the copied vanilla assets and its output is self-contained. Unsupported versions fail closed.

## Prepare, sign and transfer

Select a profile and choose **Prepare launcher + game files**. The exact official tModLoader GitHub release is downloaded to `os.tmpdir()` and validated before extraction. ZIP handling is implemented in JavaScript on all desktops; Python, ditto and PlistBuddy are not needed for the normal packaged workflow. Unsafe paths, symlinks, Windows device names, oversized archives and duplicate case-insensitive paths are rejected.

The helper verifies its bundled IPA/preparation checksums and platform runtime ID. It runs the self-contained native preparation executable against local copies, then copies only clean output into an owned job. The IPA contains no game payload. On Mac, the optional **Compile from local source** checkbox instead builds the IPA with Xcode; choose the checkout containing `RotatingArtLauncher.iOS.csproj` and `scripts/build-ios.sh`.

In step 3, acknowledge the authentication provider and start installation. The native signer uses `isideload`, the library used by iLoader, to authenticate with Apple, handle two-factor verification, select a team, sign and install on the selected USB device. Certificate revocation requires an explicit selection. Apple account limits, signature expiration and Developer Mode requirements still apply.

Game files are then uploaded separately to that same app/device through House Arrest/AFC. Files are staged outside Games and read back in chunks for SHA-256 verification. Only completely verified folders are renamed into Documents/Games. Modern installs Terraria + tModLoader; Legacy installs only tModLoader-1.3. Existing game folders are skipped, and saves/mods/worlds are not overwritten. Keep the launcher closed until transfer finishes. The two game folders are published separately, not as one atomic pair.

## Clean copies and cleanup

Only Content and explicitly allowed vanilla runtime files are copied from an installation. Unknown root folders/files, personal settings, Players, Worlds, Mods, ModConfigs, ResourcePacks, saves, logs, screenshots and backups are excluded. Player/world/mod/map/backup file extensions are excluded at every depth. Prepared loader outputs retain managed runtime files, their profile marker, Content and Libraries. Required-content symlinks are rejected. All original files, including excluded files, remain unchanged.

This is an allowlist/exclusion policy, not a Steam depot file-manifest audit. It cannot distinguish a user-modified texture stored at the same path as an official texture. Use Steam's file verification if pristine asset bytes are required.

Source snapshots, compiler output, download archives and unpacked Payload directories are removed after preparation. The personal IPA/content job remains only while waiting for installation. Success, failure, cancellation, discard, a new selection/build, or quitting removes the pending local job and isolated signer temp files. Failures require rebuilding. Recognized older/crashed jobs are cleaned on launch. Force-kill/power loss cleanup happens on the next launch. Shipped reusable runtime files, source checkouts, original Steam files, dependency caches, certificates and installed phone games are not deleted. Interrupted USB staging on the phone can be removed manually through Files; desktop cleanup does not sweep device storage.

## Credentials

Apple passwords travel over local pipes, never shell arguments, environment variables or log files. Passwords are not persisted by the helper. Signing material uses the OS keyring. The UI discloses `isideload`'s default **remote anisette provider** and requires acknowledgment before authentication. This is not an Apple-hosted sign-in web page. No Apple credentials or personal game files are sent to a build server. Unknown native diagnostics are suppressed to avoid exposing account data.

The signing library is pinned to `326e56229d0727cb6e7b34c8cf03e37e2cd3e17d`. No iLoader GUI or branding is embedded. See THIRD_PARTY_NOTICES.md.

## Development and packaging

For development install Node.js, Rust and .NET 10 SDK, then:

```sh
cd helper
npm ci
npm run bridge
npm start
```

The normal app requires runtime assets in `helper/runtime`. Generate these **on macOS** with Xcode, the iOS workload, CMake and Ninja:

```sh
npm run release:assets
```

This builds a game-free IPA and a portable .NET preparation tool. It does not use Steam or include any Terraria/tModLoader game binaries. Copy/download this runtime artifact to each desktop build machine, then run:

```sh
npm run dist
```

Packaging publishes the preparation tool as a self-contained executable for the current OS/architecture, updates its checksums/runtime ID, builds the native Rust bridge, and creates a Mac app, Windows NSIS installer, or Linux AppImage/deb. Native executables must target the packaged OS. The native-host workflow builds them on each OS; the supplied Linux x64 build container also supports compiling Windows GNU and Linux tools together. Missing runtime assets stop packaging instead of producing an incomplete application. Public-release code signing/notarization is separate; Mac automatic certificate discovery is disabled.

`.github/workflows/helper.yml` builds the shared runtime on a macOS runner, then builds/tests/packages on macOS, Windows and Linux runners. It uploads artifacts; it does not publish releases or use user accounts. Trigger it through GitHub Actions once this repository is hosted there. The optional cross-build container compiles the correct target binaries instead of relabeling the Mac signer.

## Verification and remaining limits

`npm test` covers archive safety, platform paths/plans, clean copies, source selection and cleanup. `cargo test --locked --manifest-path sideload/Cargo.toml` covers USB transfer staging/path logic, interruption and existing-game preservation without accounts/hardware. `npm run test:ui` exercises a real Electron renderer. Linux CI uses Xvfb.

Local validation has built the real iOS IPA and published preparation tool, exercised the portable/bundled workflow with real Legacy/Steam resources, and built the Mac helper. Windows/Linux command plans are covered by host-independent tests; native installer and physical USB validation require those hosts. Their CI workflow is provided but has not been executed from this local repository.

Existing mobile/offline game patches, dependency licensing, game/Steam terms, Apple distribution and commercial permissions remain separate review questions. This helper is not a legal-clearance mechanism.

## Ather2D branding, information and purchase verification

The desktop and iOS display name is Ather2D. Existing bundle/application identifiers stay unchanged so upgrades can retain game data. The parchment lantern artwork supplies the iOS asset catalog and desktop icons. The floating info button opens `https://ather2d.com/info` in an isolated web view, with `#ThirdPartyLicenses`, `#Terms` and `#Privacy` sections. Desktop remote pages have no preload/Node access, downloads, permissions or external navigation. The local setup UI remains isolated from the remote page.

The desktop companion verifies Gumroad product `1jyQDRFLHo-Jzg1WAPyTQg==` using `POST https://api.gumroad.com/v2/licenses/verify` with `increment_uses_count=false`. No seller access token is required. It validates the product and purchase state, including refund/chargeback/dispute and subscription end dates. Only a successful check enables preparation/install in the main process. Verification expires after one hour or restart. Keys and returned purchase details are not saved; failures do not unlock access. There is no offline grace period or seat enforcement. This is client-side gating in GPLv3 source, not tamper-proof DRM; customers retain their open-source license rights. The iPhone runtime remains game-free and has no purchase gate. A real buyer key is required to validate the live success path; the screenshot's sample key is not used.

Google Analytics is opt-in and initially off in both apps and on the website. Desktop events are app_open, prepare_complete and install_complete; iOS events are app_open and game_launch. No game names, paths, accounts, license keys, saves or signer logs are sent. Measurement occurs in a separate ephemeral web session at `/app-analytics`; no GA API secret is embedded in either app. The website uses Google's tag only after consent. App and website consent are separate. Configure the public GA4 measurement ID in the website's `GA_MEASUREMENT_ID` environment variable or its public `MEASUREMENT_ID` constant; the supplied GTM container is the default path when no direct ID is supplied. Disable Enhanced Measurement and advertising features for this stream in GA's console to keep collection aligned with this event allowlist.

The website source lives in `../website`; publishing its private review version does not make `ather2d.com` public or configure its DNS. Both apps intentionally target the requested domain. The domain, public access and GA4 ID must be configured before those hosted features can work for customers.

The supplied Tag Manager container `GTM-NHSCDH6G` is integrated as the default website/app measurement path. Google Analytics reporting still requires configuring a GA4 tag in that container; see `../website/README.md`. A direct GA4 ID is optional when the container is configured.
