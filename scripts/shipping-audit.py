#!/usr/bin/env python3
"""Audit existing platform distributions and package each with clean source."""
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import stat
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parent.parent
DIST = ROOT / "helper" / "dist"
EXCLUDED = {".git", "node_modules", "target", "dist", "runtime", "runtime-native-partial",
            "cross-resources", "bin", "obj", ".artifacts", "__pycache__", "screenshots",
            ".DS_Store", ".openai", "self-host"}
EXTENSIONS = {".cs", ".csproj", ".m", ".txt", ".md", ".json", ".cjs", ".js", ".mjs",
              ".html", ".css", ".rs", ".toml", ".lock", ".sh", ".py", ".plist",
              ".entitlements", ".png", ".yml", ".yaml", ".LICENSE"}
ROOTS = ["Assets", "Assets.xcassets", "Native", "scripts", "helper", ".github", "website"]
PRIVATE_EXTENSIONS = {".p12", ".pfx", ".key", ".pem", ".mobileprovision", ".provisionprofile"}
TEXT_EXTENSIONS = EXTENSIONS - {".png"}
GAME_DLLS = {"relogic.dll", "terrariahooks.dll", "steamworks.net.dll", "railsdk.net.dll", "csvhelper.dll"}


def sha(file):
    with file.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def game_path(name):
    parts = PurePosixPath(name.replace("\\", "/")).parts
    return any(part.lower() in {"bundledgames", "personal-content"} for part in parts) or any(
        part.lower() in GAME_DLLS or re.match(r"^(terraria|tmodloader)(?:[.-].*)?\.(dll|exe|zip)$", part, re.I)
        for part in parts)


def source_files():
    files = [p for p in ROOT.iterdir() if p.is_file() and
             (p.suffix in EXTENSIONS or p.name in {"LICENSE", ".gitignore", ".dockerignore"})]
    for directory in ROOTS:
        for parent, dirs, names in os.walk(ROOT / directory, followlinks=False):
            dirs[:] = sorted(d for d in dirs if d not in EXCLUDED)
            for name in names:
                p = Path(parent) / name
                if name in EXCLUDED or p.suffix in PRIVATE_EXTENSIONS:
                    continue
                if directory == "website" and (p.name == "DOMAIN_SETUP.md" or
                    p.suffix == ".zip" or "scripts" in p.relative_to(ROOT / directory).parts):
                    continue  # Personal hosting state is unnecessary for the self-hosted site.
                if p.suffix in EXTENSIONS or name in {"LICENSE", "CMakeLists.txt", "Dockerfile", ".gitignore"}:
                    files.append(p)
    return sorted(set(files))


def audit_source(files):
    hashes = {}
    # Construct the pattern without introducing a literal personal path in this script.
    personal_path = re.compile(r"/" + r"Users/[A-Za-z0-9_.-]+/|[A-Za-z]:[\\/]Users[\\/][A-Za-z0-9_.-]+[\\/]")
    for file in files:
        relative = file.relative_to(ROOT).as_posix()
        if file.is_symlink() or game_path(relative):
            raise ValueError("Unexpected source payload: " + relative)
        if file.suffix in TEXT_EXTENSIONS or file.name in {"LICENSE", "Dockerfile", "CMakeLists.txt"}:
            text = file.read_text(encoding="utf-8")
            if personal_path.search(text):
                raise ValueError("Personal filesystem path in " + relative)
        hashes[relative] = sha(file)
    for name in ["RotatingArtLauncher.iOS.csproj", "scripts/build-ios.sh"]:
        text = (ROOT / name).read_text()
        if re.search(r"CodesignKey|CodesignProvision|DevelopmentTeam|DEVELOPMENT_TEAM|Apple (?:Development|Distribution):", text):
            raise ValueError("Hardcoded signing configuration in " + name)
    return hashes


def audit_ipa(ipa, manifest, expected_rid):
    metadata = json.loads(manifest.read_text())
    if metadata.get("gameContentInIpa") is not False or metadata.get("preparerRuntimeId") != expected_rid:
        raise ValueError("Unexpected runtime manifest")
    if sha(ipa) != metadata["ipaSha256"]:
        raise ValueError("Bundled IPA checksum mismatch")
    with zipfile.ZipFile(ipa) as archive:
        names = archive.namelist()
        bad = [name for name in names if game_path(name) or Path(name).suffix.lower() in PRIVATE_EXTENSIONS]
        if bad:
            raise ValueError("Game payload or provisioning material in IPA: " + repr(bad))
        if archive.testzip():
            raise ValueError("Corrupt IPA")
    return {"ipa_sha256": metadata["ipaSha256"], "ipa_entries_checked": len(names),
            "game_payload_filenames_found": [], "runtime": expected_rid}


def audit_binary(binary, rid):
    if binary.is_dir():
        names = [p.relative_to(binary).as_posix() for p in binary.rglob("*")]
        if any(game_path(name) for name in names):
            raise ValueError("Unexpected game payload in desktop app")
        runtime = binary / "Contents/Resources/runtime"
        return audit_ipa(runtime / "launcher.ipa", runtime / "launcher-manifest.json", rid)
    seven = shutil.which("7z") or shutil.which("7zz")
    if not seven:
        raise ValueError("Install 7-Zip to audit Windows and AppImage contents")
    listing = subprocess.run([seven, "l", "-slt", str(binary)], check=True, capture_output=True, text=True).stdout
    entries = listing.split("----------", 1)[1]
    if any(game_path(line[7:]) for line in entries.splitlines() if line.startswith("Path = ")):
        raise ValueError("Unexpected game payload in " + binary.name)
    with tempfile.TemporaryDirectory(prefix="ather-shipping-audit-") as temporary:
        subprocess.run([seven, "x", "-y", "-o" + temporary, str(binary),
                        "resources/runtime/launcher.ipa", "resources/runtime/launcher-manifest.json"],
                       check=True, capture_output=True)
        runtime = Path(temporary) / "resources/runtime"
        return audit_ipa(runtime / "launcher.ipa", runtime / "launcher-manifest.json", rid)


def add_file(archive, file, name):
    info = zipfile.ZipInfo.from_file(file, name, strict_timestamps=False)
    info.create_system = 3
    info.compress_type = zipfile.ZIP_STORED if file.suffix.lower() in {".ipa", ".appimage", ".png"} or file.name.endswith("-portable.exe") else zipfile.ZIP_DEFLATED
    with file.open("rb") as source, archive.open(info, "w", force_zip64=True) as output:
        shutil.copyfileobj(source, output)


def add_app(archive, app, prefix):
    for parent, dirs, files in os.walk(app, followlinks=False):
        for name in sorted(dirs + files):
            file = Path(parent) / name
            destination = prefix + "/" + file.relative_to(app).as_posix()
            if file.is_symlink():
                target = os.readlink(file)
                if Path(target).is_absolute() or not file.resolve().is_relative_to(app.resolve()):
                    raise ValueError("Unsafe application symlink")
                info = zipfile.ZipInfo(destination)
                info.create_system = 3
                info.external_attr = (stat.S_IFLNK | 0o777) << 16
                archive.writestr(info, target)
            elif file.is_dir():
                archive.write(file, destination + "/")
            else:
                add_file(archive, file, destination)

