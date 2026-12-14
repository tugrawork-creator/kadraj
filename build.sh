#!/bin/bash
# Builds Kadraj and wraps it into build/Kadraj.app.
# Usage: ./build.sh [release|debug]
#   KADRAJ_SIGN_IDENTITY  a "Developer ID Application: ..." certificate to sign with (default: ad-hoc)
#   KADRAJ_STRIP=1        remove the symbols before signing, as scripts/release.sh does
#   KADRAJ_TOOLS=1        with the developer's tools and launch flags (Sources/Kadraj/App/DevTools.swift). The app that
#                         is published has none of them
#   KADRAJ_SWIFT_FLAGS    more arguments for "swift build"
set -euo pipefail
cd "$(dirname "$0")"

CONFIG="${1:-release}"
APP="build/Kadraj.app"
ICNS="build/AppIcon.icns"

FLAGS="${KADRAJ_SWIFT_FLAGS:-}"
if [ "${KADRAJ_TOOLS:-0}" = 1 ]; then
  FLAGS="$FLAGS -Xswiftc -DKADRAJ_TOOLS"
fi

echo "==> swift build -c $CONFIG"
swift build -c "$CONFIG" $FLAGS
BIN="$(swift build -c "$CONFIG" --show-bin-path)/Kadraj"

mkdir -p build
if [ ! -f "$ICNS" ] || [ scripts/make_icon.swift -nt "$ICNS" ]; then
  echo "==> generating app icon"
  ICONSET="build/AppIcon.iconset"
  rm -rf "$ICONSET"
  mkdir -p "$ICONSET"
  swift scripts/make_icon.swift "$ICONSET"
  iconutil -c icns "$ICONSET" -o "$ICNS"
  rm -rf "$ICONSET"
fi

echo "==> assembling $APP"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/Kadraj"
cp Resources/Info.plist "$APP/Contents/Info.plist"
cp "$ICNS" "$APP/Contents/Resources/AppIcon.icns"
cp -R Resources/en.lproj Resources/tr.lproj Resources/claude "$APP/Contents/Resources/"
# The texts in the source code are Turkish, so in the Turkish table every key stands for itself. It has to be
# there all the same: macOS would show the English text of a key that it does not find.
LC_ALL=C sed -E 's/^("([^"\]|\\.)*") = .*;$/\1 = \1;/' Resources/en.lproj/Localizable.strings \
  > "$APP/Contents/Resources/tr.lproj/Localizable.strings"
plutil -lint -s "$APP"/Contents/Resources/*.lproj/*.strings*
if [ "${KADRAJ_TOOLS:-0}" = 1 ]; then
  # The tests talk to a server on this Mac that plays wiro.ai (scripts/fake_wiro.py), without https.
  plutil -insert NSAppTransportSecurity -json '{"NSAllowsLocalNetworking": true}' "$APP/Contents/Info.plist"
fi
printf 'APPL????' > "$APP/Contents/PkgInfo"

if [ "${KADRAJ_STRIP:-0}" = 1 ]; then
  # -no_code_signature_warning: the linker's signature goes, but the real one comes next.
  strip -S -x -no_code_signature_warning "$APP/Contents/MacOS/Kadraj"
fi

# Hardened runtime: without it any program on this Mac could load its own code into Kadraj and use Kadraj's
# screen, camera and microphone permission. It needs the entitlements, or camera and microphone stay silent.
if [ -n "${KADRAJ_SIGN_IDENTITY:-}" ]; then
  echo "==> signing ($KADRAJ_SIGN_IDENTITY)"
  IDENTITY="$KADRAJ_SIGN_IDENTITY"
  TIMESTAMP="--timestamp"
else
  echo "==> signing (ad-hoc)"
  IDENTITY="-"
  TIMESTAMP="--timestamp=none"
fi
codesign --force --sign "$IDENTITY" "$TIMESTAMP" --options runtime \
  --entitlements Resources/Kadraj.entitlements "$APP"
codesign --verify --strict "$APP"

echo "==> done: $(pwd)/$APP"
