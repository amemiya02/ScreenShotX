#!/bin/bash
# Builds ScreenShotX.app from the SwiftPM products and signs it.
#
# Usage: Scripts/bundle.sh [debug|release]
#
# SCREENSHOTX_UNIVERSAL=1 builds for Apple silicon and Intel in one binary.
#
# Signing: uses the identity named in SCREENSHOTX_SIGN_IDENTITY, otherwise the
# first "Apple Development" identity in the keychain, otherwise ad-hoc; "-" asks
# for ad-hoc. A stable
# identity matters: macOS ties the screen-recording grant to the signature, and
# an ad-hoc signature changes on every build, which silently drops the grant.
set -euo pipefail

CONFIG="${1:-debug}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

ARCHS=()
if [ "${SCREENSHOTX_UNIVERSAL:-}" = "1" ]; then ARCHS=(--arch arm64 --arch x86_64); fi
swift build -c "$CONFIG" ${ARCHS[@]+"${ARCHS[@]}"}
BIN="$(swift build -c "$CONFIG" ${ARCHS[@]+"${ARCHS[@]}"} --show-bin-path)"

APP="$ROOT/build/ScreenShotX.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN/ScreenShotX" "$APP/Contents/MacOS/ScreenShotX"
cp "$ROOT/Resources/Info.plist" "$APP/Contents/Info.plist"
# The icon is drawn by Scripts/make-icon.swift; run that after changing it.
cp "$ROOT/Resources/AppIcon.icns" "$APP/Contents/Resources/AppIcon.icns"
# Interface translations (spec 05, 5.7); English is in the code.
for lproj in "$ROOT"/Resources/*.lproj; do
    cp -R "$lproj" "$APP/Contents/Resources/"
done

IDENTITY="${SCREENSHOTX_SIGN_IDENTITY:-}"
if [ -z "$IDENTITY" ]; then
    IDENTITY="$(security find-identity -v -p codesigning 2>/dev/null \
        | awk -F'"' '/Apple Development/ {print $2; exit}')"
fi
if [ -n "$IDENTITY" ] && [ "$IDENTITY" != "-" ]; then
    codesign --force --options runtime --sign "$IDENTITY" "$APP"
    echo "Signed with: ${IDENTITY%% (*}"
else
    codesign --force --sign - "$APP"
    echo "Signed ad-hoc; permission grants will not survive rebuilds."
fi
echo "Built $APP"
