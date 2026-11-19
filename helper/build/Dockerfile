FROM rust:1.95-bookworm
ENV DEBIAN_FRONTEND=noninteractive DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
RUN apt-get update && apt-get install -y --no-install-recommends curl ca-certificates xz-utils \
    gcc-mingw-w64-x86-64 g++-mingw-w64-x86-64 wine wine64 \
    pkg-config libssl-dev libdbus-1-dev libudev-dev libicu72 libfuse2 \
    libgtk-3-0 libnss3 libgbm1 libasound2 xvfb xauth \
    && rm -rf /var/lib/apt/lists/*
RUN curl -fsSL https://nodejs.org/dist/v26.0.0/node-v26.0.0-linux-x64.tar.xz | tar -xJ --strip-components=1 -C /usr/local
RUN curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh \
    && bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /opt/dotnet
ENV PATH="/opt/dotnet:${PATH}" APPIMAGE_EXTRACT_AND_RUN=1 WINEDEBUG=-all
RUN rustup target add x86_64-pc-windows-gnu
WORKDIR /work/helper
COPY helper/package.json helper/package-lock.json ./
RUN npm ci
COPY helper/src ./src
COPY helper/test ./test
COPY helper/ui ./ui
COPY helper/assets ./assets
COPY helper/licenses ./licenses
COPY helper/electron-builder.cjs helper/README.md helper/THIRD_PARTY_NOTICES.md ./
COPY helper/sideload ./sideload
COPY helper/runtime/launcher.ipa helper/runtime/launcher-manifest.json ./runtime/
COPY scripts /work/scripts
COPY TModLoaderCompatibility.cs /work/TModLoaderCompatibility.cs
COPY LICENSE /work/LICENSE
ENV CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER=x86_64-w64-mingw32-gcc \
    CC_x86_64_pc_windows_gnu=x86_64-w64-mingw32-gcc AR_x86_64_pc_windows_gnu=x86_64-w64-mingw32-ar
CMD ["node","src/cross-dist.cjs"]
