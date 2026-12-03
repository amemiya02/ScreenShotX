#!/bin/bash
# Builds the package that goes on the release page:
#   build/ScreenShotX-<version>-macos.zip
# The name is what the app's updater looks for (spec 06, 6.7); the version
# comes from Resources/Info.plist and must match the release's tag.
#
# Usage: Scripts/release.sh
#
# Signing follows Scripts/bundle.sh. A release signed ad-hoc carries no
# developer identity; set SCREENSHOTX_SIGN_IDENTITY to sign with one.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

VERSION="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Resources/Info.plist)"
SCREENSHOTX_SIGN_IDENTITY="${SCREENSHOTX_SIGN_IDENTITY:--}" SCREENSHOTX_UNIVERSAL=1 Scripts/bundle.sh release

codesign --verify --strict --deep build/ScreenShotX.app
ZIP="build/ScreenShotX-$VERSION-macos.zip"
rm -f "$ZIP"
ditto -c -k --keepParent build/ScreenShotX.app "$ZIP"
echo "Package: $ROOT/$ZIP"
echo "SHA-256: $(shasum -a 256 "$ZIP" | cut -d' ' -f1)"
