#!/bin/sh
set -eu
: "${ATHER_GPG_KEY:?Set ATHER_GPG_KEY to the signing key fingerprint}"
cd "$(dirname "$0")/../dist"
gpg --armor --yes --local-user "$ATHER_GPG_KEY" --output Ather2D-0.2.0-x86_64.AppImage.asc --detach-sign Ather2D-0.2.0-x86_64.AppImage
gpg --armor --export "$ATHER_GPG_KEY" > Ather2D-signing-public-key.asc
gpg --verify Ather2D-0.2.0-x86_64.AppImage.asc Ather2D-0.2.0-x86_64.AppImage
