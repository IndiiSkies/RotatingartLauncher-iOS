#!/usr/bin/env python3
"""Compile and package the local 1.3 diagnostic mods for tModLoader 0.11.8.11."""
import argparse
import hashlib
from pathlib import Path
import struct
import subprocess
import tempfile

LOADER_VERSION = "0.11.8.11"
LOADER_SHA256 = "036273c0344fa1953cfc6687b55e46acb7c02849208a8eca19969f66c577aee1"
MOD_VERSION = "1.0"


def string(value):
    encoded = value.encode("utf-8")
    length = len(encoded)
    prefix = bytearray()
    while length >= 128:
        prefix.append((length & 127) | 128)
        length >>= 7
    prefix.append(length)
    return bytes(prefix) + encoded


def write_mod(destination, name, display_name, assembly):
    fields = ("version", MOD_VERSION, "displayName", display_name,
              "buildVersion", LOADER_VERSION, "")
    info = b"".join(map(string, fields))
    entries = {"Info": info, name + ".All.dll": assembly}
    table = b"".join(string(path) + struct.pack("<ii", len(data), len(data))
                     for path, data in entries.items())
    payload = string(name) + string(MOD_VERSION) + struct.pack("<i", len(entries))
    payload += table + b"".join(entries.values())
    header = b"TMOD" + string(LOADER_VERSION) + hashlib.sha1(payload).digest()
    destination.write_bytes(header + bytes(256) + struct.pack("<i", len(payload)) + payload)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("loader", type=Path, help="Official macOS 0.11.8.11 tModLoader.exe")
    parser.add_argument("output", type=Path, help="Directory for the two .tmod files")
    args = parser.parse_args()
    loader = args.loader.resolve()
    if hashlib.sha256(loader.read_bytes()).hexdigest() != LOADER_SHA256:
        parser.error("Expected the official macOS tModLoader v0.11.8.11 executable.")
    args.output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        for name, label in (("RalSmoke", "RAL Smoke Test"),
                            ("RalHookSmoke", "RAL Runtime Hook Test")):
            dll = Path(tmp) / (name + ".dll")
            subprocess.run(["mcs", "-sdk:4.5", "-target:library", "-out:" + str(dll),
                            "-r:" + str(loader),
                            str(Path(__file__).with_name(name + ".cs"))], check=True)
            write_mod(args.output / (name + ".tmod"), name, label, dll.read_bytes())


if __name__ == "__main__":
    main()
