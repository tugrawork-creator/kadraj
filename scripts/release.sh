#!/bin/bash
# Makes the zip of a release: dist/Kadraj-macos-arm64.zip, the name that the website's download buttons link to,
# and the same file as dist/Kadraj-<version>-macos-arm64.zip.
# Usage: scripts/release.sh <version> [--allow-dirty]
#   KADRAJ_SIGN_IDENTITY   a "Developer ID Application: ..." certificate to sign with (default: ad-hoc)
#   KADRAJ_NOTARY_PROFILE  have Apple notarise it too, with this profile of "xcrun notarytool store-credentials"
#   KADRAJ_NOTARY_KEY      or with this key of App Store Connect (a .p8 file), its ID in KADRAJ_NOTARY_KEY_ID and the
#                          issuer in KADRAJ_NOTARY_ISSUER (a personal key has none)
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

# What Apple said about the app ("id", "status"), or nothing: plutil writes its complaints where the value would be.
answer() {
  local VALUE
  if VALUE="$(plutil -extract "$1" raw "$WORK/notary.plist" 2>/dev/null)"; then printf '%s' "$VALUE"; fi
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
NOTARISE=0
if [ -n "${KADRAJ_NOTARY_PROFILE:-}" ]; then
  NOTARISE=1
  NOTARY=(--keychain-profile "$KADRAJ_NOTARY_PROFILE")
elif [ -n "${KADRAJ_NOTARY_KEY:-}" ]; then
  NOTARISE=1
  [ -s "$KADRAJ_NOTARY_KEY" ] || fail "KADRAJ_NOTARY_KEY: there is no such file, or it is empty"
  [ -n "${KADRAJ_NOTARY_KEY_ID:-}" ] || fail "KADRAJ_NOTARY_KEY needs KADRAJ_NOTARY_KEY_ID too"
  NOTARY=(--key "$KADRAJ_NOTARY_KEY" --key-id "$KADRAJ_NOTARY_KEY_ID")
  [ -z "${KADRAJ_NOTARY_ISSUER:-}" ] || NOTARY+=(--issuer "$KADRAJ_NOTARY_ISSUER")
fi
if [ "$NOTARISE" = 1 ] && [ -z "${KADRAJ_SIGN_IDENTITY:-}" ]; then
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

if [ "$NOTARISE" = 1 ]; then
  echo "==> notarising (this takes some minutes)"
  pack "$WORK/notarise.zip"
  # It also ends without an error when Apple has refused the app, and it may end with one when Apple is only slow, so what
  # counts is the answer.
  xcrun notarytool submit "$WORK/notarise.zip" "${NOTARY[@]}" --wait --timeout 100m --output-format plist \
    > "$WORK/notary.plist" || true
  SUBMISSION="$(answer id)"
  ANSWER="$(answer status)"
  echo "Apple: ${ANSWER:-no answer} (submission ${SUBMISSION:-none})"
  case "$ANSWER" in
    Accepted) ;;
    Invalid | Rejected)
      xcrun notarytool log "$SUBMISSION" "${NOTARY[@]}" >&2 || true
      fail "Apple did not notarise the app" ;;
    *)
      cat "$WORK/notary.plist" >&2
      [ -n "$SUBMISSION" ] || fail "Apple did not take the app"
      fail "Apple has the app ($SUBMISSION) and is not done with it. It is usually quicker the next time: start again later" ;;
  esac
  xcrun stapler staple "$APP"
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
  if [ "$NOTARISE" = 1 ]; then
    # What macOS asks before it opens an app from the Internet for the first time, here also without the Internet.
    xcrun stapler validate "$COPY/Kadraj.app" || fail "Apple's ticket does not survive packing"
    spctl --assess --type execute --verbose=2 "$COPY/Kadraj.app" || fail "macOS would not open the app"
  fi
done

cp "$WORK/Kadraj.zip" "dist/Kadraj-macos-arm64.zip"
cp "$WORK/Kadraj.zip" "dist/Kadraj-$VERSION-macos-arm64.zip"
rm -rf "$WORK"

echo "==> done: Kadraj $VERSION"
for ZIP in "dist/Kadraj-macos-arm64.zip" "dist/Kadraj-$VERSION-macos-arm64.zip"; do
  echo "$ZIP: $(stat -f %z "$ZIP") bytes, SHA-256 $(shasum -a 256 "$ZIP" | cut -d ' ' -f 1)"
done
