# Third-party components

The helper is distributed under the repository's GPLv3 license; retain the parent LICENSE when distributing it. This does not replace dependencies' individual notices.

- Electron: MIT, https://github.com/electron/electron/blob/main/LICENSE. Its distribution also includes Chromium/Node.js and their notices; preserve Electron's supplied LICENSE/LICENSES.chromium.html files.
- electron-builder: MIT, https://github.com/electron-userland/electron-builder. Build-time packaging tool.
- yauzl, yazl, plist and bplist-parser: MIT-licensed ZIP/plist libraries. Their notices are preserved in node_modules and licenses/.
- The bundled preparation executable includes this repository's GPLv3 preparation code and .NET runtime (MIT with third-party components), Mono.Cecil (MIT) and log4net (Apache-2.0). See licenses/ for the retained license and notice texts. The reusable IPA contains launcher/runtime code, not Terraria game files.
- isideload: MIT, https://github.com/nab138/isideload. Native signing/installation library also used by https://github.com/nab138/iloader. Integration based on its minimal example. No endorsement is implied and no iLoader branding assets are copied.
- isideload's transitive Rust dependencies have separate licenses. Preserve their notices and audit the resolved Cargo.lock for release. The top-level MIT license is not a complete transitive dependency clearance.
- Official Steam client: separately installed by the user, not included in this product. Steam handles authentication and installation under its own agreements.
- Terraria and tModLoader: user-obtained game files, never part of the helper package. Game-free IPA outputs do not contain those files; separately staged personal-content folders must not be distributed as helper release assets.

## isideload MIT notice

Copyright (c) 2025 nab138

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
