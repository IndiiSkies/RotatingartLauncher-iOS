# Windows and Linux distributions from Docker

Prerequisites: Docker with Linux amd64 execution support, adequate disk space, and the game-free assets in `helper/runtime`. Run from the repository root:

```sh
docker build --platform linux/amd64 -f helper/build/Dockerfile -t ather2d-dist-builder .
docker run --rm --platform linux/amd64 \
  --mount type=bind,source="$PWD/helper/dist",target=/out \
  --tmpfs /work/helper/sideload/target:rw,exec,size=3g \
  --tmpfs /work/helper/dist:rw,exec,size=2g \
  -e ATHER_ARTIFACT_OUTPUT=/out ather2d-dist-builder
```

The container publishes self-contained .NET tools for `linux-x64` and `win-x64`, compiles separate Rust signing bridges for Linux GNU and Windows GNU, then packages a Linux AppImage and a portable Windows executable. Wine is used only for Windows executable resources during packaging. Builds are unsigned. Runtime artifacts and source Steam/game files are not uploaded to a service.

Linux binaries built in this Debian 12 container require glibc 2.36 or newer and the documented USB/keyring system services. AppImage's FUSE requirements still apply. Windows needs Apple device drivers. Compilation/packaging does not validate physical USB installation on either OS.

Only distributable files are copied to `helper/dist`; unpacked applications and compiler outputs remain in the disposable container/tmpfs. Temporary output requires several GB of Docker memory. The image is a reusable build cache, removable when no longer needed. The existing native-host `npm run dist` workflow and GitHub Actions matrix remain available.

The cross-build uses the portable Windows target to avoid the 32-bit Wine requirement of NSIS uninstaller generation on an ARM Mac. The native Windows/GitHub Actions path still produces the NSIS setup installer. Portable output: `Ather2D-0.1.0-x64-portable.exe`; Linux output: `Ather2D-0.1.0-x86_64.AppImage`.
