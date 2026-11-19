# Ather Desktop Helper

Electron desktop companion for the current iOS launcher source tree. **macOS only for compilation**: Windows Steam files do not match this repository's preparation tool, and compiling the iOS app requires Xcode. This is a local build-and-install workflow, not a game distribution service or payment implementation.

## Run

Install Node.js, Rust, Xcode with its selected command-line tools, .NET 10 SDK with the iOS workload, CMake and Ninja. Install the official macOS Steam client and sign in with the user's own account.

```sh
cd helper
npm ci
npm run bridge
npm start
```

`npm test` exercises Steam library parsing, partial-download rejection, archive staging and source preservation. `npm run test:ui` launches a real Electron renderer and verifies preload access and action gating without logging into accounts. `npm run dist` builds the native signer and an unpacked Electron Mac app; automatic desktop certificate discovery is disabled. Release signing/notarization of the desktop app is a separate deployment step. The packaged helper asks for a separate launcher source checkout; it does not bundle this working tree or any game content.

## Actual flow

1. **Steam:** Open the genuine Steam client, sign in there, then acknowledge sign-in in the helper. The helper requests installation of Terraria (105600) and tModLoader (1281930) using fixed Steam URIs. Steam handles login, licenses and download access. The acknowledgment is not a session-verification mechanism. The helper never reads passwords, session tokens, or downloads game depots itself. It cannot independently attest that Steam is still signed in; any download is performed by Steam, which enforces its authentication requirements. Existing installed files can be used offline.
2. **Validate:** Read Steam's library manifests and require `StateFlags=4`. Select the Steam installation root if it is not at the default path. Source preparation then validates exact binary hashes. This repository currently accepts Terraria 1.4.5.6 and tModLoader 2026.03.3.0 macOS files. Current Steam releases may differ: unsupported versions stop, and this helper does not downgrade or bypass availability restrictions.
3. **Build and merge:** Snapshot the chosen source checkout into an isolated job directory, run the existing preparation tool on local copies, and compile an unsigned device app using `scripts/build-ios.sh`. Copy vanilla and prepared game files into `Payload/<app>.app/BundledGames/{Terraria,tModLoader}`. This is the path the existing `GameLibrary.InstallBundledGames` first-run bootstrap copies into Documents/Games. Strip the now-invalid outer signature and archive the final Payload as an unsigned IPA. Signing happens only after merging. Never modify or publish the user's Steam installation.
4. **Apple authentication and USB install:** A small Rust subprocess uses `isideload`, the signing library used by iLoader. It selects a connected device, prompts for Apple credentials/2FA and signing team, creates/uses provisioning material, signs the final IPA, and installs it. Certificate revocation requires a separate explicit selection. Unlock and trust the device and enable Developer Mode when iOS requests it. Signing limits and expiry depend on the Apple account.

## Credentials and authentication services

Apple credentials travel only through local process pipes, never shell arguments, environment variables or log files. The helper does not persist the password. isideload uses system keyring storage for its signing material. The UI explicitly requires acknowledgment of isideload's default **remote anisette provider** before starting Apple authentication. This is a third-party authentication dependency, not an Apple-hosted sign-in web page. Review/pin its configuration before a production release. Unknown signer diagnostics are suppressed rather than exposing account data. Build output is visible in memory, not written to a helper log file.

The signer is based on the MIT-licensed isideload minimal example and pinned to commit `326e56229d0727cb6e7b34c8cf03e37e2cd3e17d`. No iLoader GUI, name, logos or media are embedded. See THIRD_PARTY_NOTICES.md.

## Outputs and limitations

Each build is created under Electron's userData directory, in `personal-builds/personal-*`. The UI's **Show personal IPA** button reveals it. Each job contains source snapshot, prepared files, unsigned merged IPA and a receipt with Steam build IDs and the IPA SHA-256. Builds can be large: both bundled and installed-on-first-launch copies consume space. Keep adequate disk/device free space. Remove old job folders when no longer needed.

Cancelling stops the current direct build process or signer; external build subprocesses can take time to stop. Failed jobs are marked and never offered for installation. Updating the same application preserves existing Documents/Games; its bootstrap intentionally does not overwrite already imported game folders. For updated game assets, manage existing game folders in Files or use a clean installation after backing up saves.

The current launcher preparation includes existing offline/mobile compatibility patches. This helper does not add new Steam authentication bypasses, but those existing patches require their own review; wrapping them in a desktop workflow is not legal clearance. Local personal bundling avoids shipping game files with the desktop product but does not resolve GPL/FNA compatibility, Terraria license terms, Apple distribution requirements or commercial permissions. No payment gate or legal clearance is included.

Full Steam login/download, Xcode compilation against supported real game files, Apple authentication, signing and physical-device installation require user accounts/hardware and must be validated end-to-end before distribution. Unit tests alone do not establish those results.
