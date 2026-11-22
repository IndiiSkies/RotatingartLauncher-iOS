# Ather2D Rust desktop companion

The production desktop helper is now a native Rust application (eframe/egui), not an Electron wrapper. Windows x64, macOS Apple Silicon and Linux x64 use the same Rust implementation. The Rust isideload USB bridge and self-contained .NET game-preparation tool remain separate native components. Node.js is used only for website development; end users do not need it. No Electron implementation is included in release source archives.

## Purchase access

Manual license-key entry is disabled. Sign in with Gumroad opens the system browser and completes a short-lived, challenge-bound OAuth flow against https://ather2d.com/api/auth. The Netlify service compares the OAuth account's Gumroad ID with the sale's purchaser ID for the Ather2D product. No email-only entitlement fallback is used. Guest purchases must be linked to the buyer's Gumroad account/library first. The verified Ather2D product creator can sign in without purchasing their own product; the server checks the current seller account ID and owned product list.

Sessions last one hour, stay in desktop memory, and are bound to a random verifier. A new login replaces the previous desktop session for that account. The backend rechecks the authoritative sale before preparation and installation, rejecting refunded, charged-back, disabled or expired access. Sharing a license key alone cannot authenticate. This cannot prevent deliberate account sharing or modification of a GPLv3 client. It does not revoke the redistribution/modification rights granted by GPLv3.

The Gumroad connector was used to confirm product metadata. It is a creator-side development tool, not a runtime buyer authentication service. OAuth application secrets and the private encrypted seller token live only in Netlify; no credentials belong in the desktop source or packages. See website/auth for backend tests and website/netlify/functions for deployment code. Netlify CLI deploys with `netlify deploy --prod --build --cwd website`.

## Build and test

Use Rust 1.95 or newer. From the repository root:

```
cargo test --release --locked --manifest-path helper/native/Cargo.toml
cargo build --release --locked --manifest-path helper/native/Cargo.toml
```

Build the game-free IPA and all preparation runtimes on macOS with `python3 helper/native/packaging/build-runtime.py`. This uses Python, Xcode and .NET, without Electron or Node. You can also publish the patched preparation tool for each host:

```
dotnet publish scripts/prepare-tmodloader/PrepareTModLoader.csproj -c Release -r osx-arm64 --self-contained true -p:UseAppHost=true -o helper/native/build/resources/osx-arm64/runtime/preparer
```

Use win-x64 or linux-x64 for the other releases. Bundle the matching native USB bridge (build helper/sideload/Cargo.toml or retain the corresponding previously built bridge). The runtime manifest must match the IPA, preparation DLL and platform host hashes. Packaging and signing scripts live in helper/native/packaging. Build-only credentials must be supplied through the operating-system keychain, Azure CLI session, or GPG agent.

Cross-build Windows/Linux on the supplied Linux amd64 container. The output directory contains native binaries, not renamed macOS executables. Linux requires glibc 2.36 or newer, a working OpenGL desktop, the system portal for file dialogs, usbmuxd/iPhone udev support and a desktop Secret Service/keyring. Windows requires Apple device drivers. Mac source compilation additionally requires Xcode/.NET/CMake/Ninja.

## Files and cleanup

Two tModLoader profiles are retained: 2026.03.3.0 and Legacy v0.11.8.11. Releases download from the official GitHub API into system temporary storage; no Terraria or tModLoader payload ships in the IPA. The helper copies only allowlisted game runtime files and clean Content/Libraries trees. Saves, players, worlds, mods, resource packs and personal settings are excluded; original Steam content is never moved or deleted.

Downloads and build intermediates are removed after preparation. The game-free IPA and staged personal game files remain only until installation succeeds, fails, is cancelled, is discarded, or the helper exits. Owned interrupted jobs are cleaned at the next startup. A single-instance lock prevents a second helper from cleaning an active job. Apple credentials are sent over the local bridge's stdin and never forwarded to logs or command arguments.

The new desktop helper sends no analytics events. The website and iPhone app retain their separate consent-based analytics behavior. About, terms, privacy and third-party license links open the website in the system browser.

A physical USB installation test is still required on each operating system. Cross-compilation and signature verification alone do not test Apple sign-in or USB drivers on a customer's computer.

Production signing and packaging commands (maintainer only):

```
python3 helper/native/packaging/build-macos.py
python3 helper/native/packaging/sign-macos.py
python3 helper/native/packaging/sign-windows.py --account ACCOUNT --profile PROFILE --tenant TENANT
python3 helper/native/packaging/appimage.py
ATHER_GPG_KEY=FINGERPRINT sh helper/native/packaging/sign-linux.sh
python3 helper/native/packaging/package.py
```

The Rust notice collection includes the license text for the embedded Ubuntu, Hack, Noto Emoji and emoji-icon fonts, in addition to crate declarations and bundled notices. Retain those notices when redistributing.

The AppImage bundles its X11/Wayland support libraries and their copyright notices, including libXcursor, libXi, libXrandr, libXinerama and xkbcommon. A working system OpenGL driver is still required. The AppImage runtime build asset and its license/provenance are included in packaging/, so creating a new AppImage does not require an older Ather2D binary.
