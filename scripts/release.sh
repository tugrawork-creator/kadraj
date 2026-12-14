#!/bin/bash
# Makes the zip of a release: dist/Kadraj-macos-arm64.zip, the name that the website's download buttons link to,
# and the same file as dist/Kadraj-<version>-macos-arm64.zip.
# Usage: scripts/release.sh <version> [--allow-dirty]
#   KADRAJ_SIGN_IDENTITY   a "Developer ID Application: ..." certificate to sign with (default: ad-hoc)
#   KADRAJ_NOTARY_PROFILE  notarise too, with this profile of "xcrun notarytool store-credentials"
# It only builds, checks and packs. Tagging and uploading are left to you.
set -euo pipefail
cd "$(dirname "$0")/.."

APP="build/Kadraj.app"
BINARY="$APP/Contents/MacOS/Kadraj"
WORK="dist/work"

fail() {
  echo "release.sh: $1" >&2
  exit 1
}

# No "._" files with the extended attributes: unpackers other than Apple's leave them in the app as ordinary files,
# which breaks its signature.
pack() {
  ditto -c -k --norsrc --noextattr --keepParent "$APP" "$1"
}

VERSION=""
ALLOW_DIRTY=0
for ARGUMENT in "$@"; do
  case "$ARGUMENT" in
    --allow-dirty) ALLOW_DIRTY=1 ;;
    -*) fail "unknown option $ARGUMENT" ;;
    *) [ -z "$VERSION" ] || fail "one version, please"
       VERSION="$ARGUMENT" ;;
  esac
done
[[ "$VERSION" =~ ^[0-9]+(\.[0-9]+)+$ ]] || fail "usage: scripts/release.sh <version, such as 1.0.1> [--allow-dirty]"

if [ "$ALLOW_DIRTY" = 0 ]; then
  CHANGES="$(git status --porcelain)"
  [ -z "$CHANGES" ] || fail "there are uncommitted changes (--allow-dirty ignores them):
$CHANGES"
fi
PLIST_VERSION="$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" Resources/Info.plist)"
[ "$PLIST_VERSION" = "$VERSION" ] || fail "Resources/Info.plist says $PLIST_VERSION, not $VERSION"
if [ -n "${KADRAJ_NOTARY_PROFILE:-}" ] && [ -z "${KADRAJ_SIGN_IDENTITY:-}" ]; then
  fail "Apple notarises only apps signed with a Developer ID: set KADRAJ_SIGN_IDENTITY too"
fi

# An old zip must not be mistaken for the result of a run that failed.
rm -rf "$WORK"
rm -f "dist/Kadraj-macos-arm64.zip" "dist/Kadraj-$VERSION-macos-arm64.zip"
mkdir -p "$WORK"

KADRAJ_STRIP=1 KADRAJ_TOOLS=0 ./build.sh release

echo "==> checking $APP"
[ "$(lipo -archs "$BINARY")" = "arm64" ] || fail "the app is not an arm64 build"
strings - "$BINARY" > "$WORK/strings.txt"       # "-": all bytes; "-a" would leave out the symbol table
if grep -F -e "/Users/" -e "$(pwd -P)" "$WORK/strings.txt"; then
  fail "the binary contains the paths above"
fi
if grep -F -e "--selftest" -e "--make-sample" -e "KADRAJ_WIRO_URL" "$WORK/strings.txt"; then
  fail "the app contains the developer's tools"
fi
codesign --verify --deep --strict "$APP"
SIGNATURE="$(codesign --display --verbose=2 "$APP" 2>&1)"
HARDENED='flags=0x[0-9a-f]+\([a-z,]*runtime'
[[ "$SIGNATURE" =~ $HARDENED ]] || fail "the hardened runtime is off"
[ "$("$BINARY" --version)" = "$VERSION" ] || fail "the app does not start"

if [ -n "${KADRAJ_NOTARY_PROFILE:-}" ]; then
  echo "==> notarising (this takes some minutes)"
  pack "$WORK/notarise.zip"
  xcrun notarytool submit "$WORK/notarise.zip" --keychain-profile "$KADRAJ_NOTARY_PROFILE" --wait
  xcrun stapler staple "$APP"
  spctl --assess --type execute --verbose "$APP"
fi

echo "==> packing"
pack "$WORK/Kadraj.zip"
mkdir "$WORK/ditto" "$WORK/unzip"
ditto -x -k "$WORK/Kadraj.zip" "$WORK/ditto"
unzip -q "$WORK/Kadraj.zip" -d "$WORK/unzip"
for COPY in "$WORK/ditto" "$WORK/unzip"; do
  STRAY="$(find "$COPY" -name "._*")"
  [ -z "$STRAY" ] || fail "the zip contains hidden files:
$STRAY"
  for FILE in tools.json instructions.txt; do
    cmp "Resources/claude/$FILE" "$COPY/Kadraj.app/Contents/Resources/claude/$FILE" ||
      fail "what Claude has to know ($FILE) is not in the zip"
  done
  codesign --verify --deep --strict "$COPY/Kadraj.app" || fail "the signature does not survive packing"
done

cp "$WORK/Kadraj.zip" "dist/Kadraj-macos-arm64.zip"
cp "$WORK/Kadraj.zip" "dist/Kadraj-$VERSION-macos-arm64.zip"
rm -rf "$WORK"

echo "==> done: Kadraj $VERSION"
for ZIP in "dist/Kadraj-macos-arm64.zip" "dist/Kadraj-$VERSION-macos-arm64.zip"; do
  echo "$ZIP: $(stat -f %z "$ZIP") bytes, SHA-256 $(shasum -a 256 "$ZIP" | cut -d ' ' -f 1)"
done
