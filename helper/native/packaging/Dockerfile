FROM rust:1.95-slim-bookworm
ENV DEBIAN_FRONTEND=noninteractive CARGO_TARGET_DIR=/target CARGO_INCREMENTAL=0
RUN apt-get update && apt-get install -y --no-install-recommends pkg-config libssl-dev libx11-dev libxkbcommon-dev libwayland-dev libegl1-mesa-dev gcc-mingw-w64-x86-64-posix g++-mingw-w64-x86-64-posix ca-certificates curl file squashfs-tools && rm -rf /var/lib/apt/lists/*
RUN rustup target add x86_64-pc-windows-gnu
ENV CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER=x86_64-w64-mingw32-gcc CC_x86_64_pc_windows_gnu=x86_64-w64-mingw32-gcc AR_x86_64_pc_windows_gnu=x86_64-w64-mingw32-ar
WORKDIR /work
