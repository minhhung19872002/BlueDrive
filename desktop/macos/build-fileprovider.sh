#!/bin/bash
# BlueDrive File Provider for macOS (Sync-Phase 10, files on demand): builds the Swift extension (BlueDriveFileProvider.appex) and the
# domain tool (bluedrive-fp) with swiftc — no Xcode project. Runs on macOS (Xcode command line tools).
#   desktop/macos/build-fileprovider.sh <output dir> [version] [arm64|x86_64]
# Output: <out>/BlueDriveFileProvider.appex (goes to BlueDrive.app/Contents/PlugIns) and <out>/bluedrive-fp (Contents/MacOS).
# Signing: BLUEDRIVE_MAC_APP_IDENTITY (Developer ID) and BLUEDRIVE_APP_GROUP (default group.vn.bluestar.bluedrive, must be in the
# provisioning profile). Without an identity both are ad-hoc signed: they build and link, but macOS only loads a File Provider extension
# signed by a team with the app group — CI checks the build, a signed release is needed to run it.
set -euo pipefail
out="${1:?thư mục kết quả}"
version="${2:-1.0.0}"
arch="${3:-arm64}"
here="$(cd "$(dirname "$0")" && pwd)"
group="${BLUEDRIVE_APP_GROUP:-group.vn.bluestar.bluedrive}"
identity="${BLUEDRIVE_MAC_APP_IDENTITY:--}"
sdk="$(xcrun --sdk macosx --show-sdk-path)"
target="$arch-apple-macos13.0"
mkdir -p "$out"
appex="$out/BlueDriveFileProvider.appex"
rm -rf "$appex" && mkdir -p "$appex/Contents/MacOS"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

echo "==> Extension File Provider ($arch)"
# An app extension has no main(): NSExtensionMain starts it and loads the principal class from Info.plist.
xcrun swiftc -parse-as-library -module-name BlueDriveFileProvider -target "$target" -sdk "$sdk" -O \
  -application-extension -Xlinker -e -Xlinker _NSExtensionMain -framework FileProvider -framework UniformTypeIdentifiers \
  -o "$appex/Contents/MacOS/BlueDriveFileProvider" "$here"/FileProvider/*.swift
sed -e "s/@VERSION@/$version/g" -e "s/@APP_GROUP@/$group/g" "$here/FileProvider/Info.plist.template" > "$appex/Contents/Info.plist"
plutil -lint "$appex/Contents/Info.plist"
sed -e "s/@APP_GROUP@/$group/g" "$here/FileProvider/FileProvider.entitlements.template" > "$work/ext.entitlements"
codesign --force --options runtime --timestamp=none --sign "$identity" --entitlements "$work/ext.entitlements" "$appex"

echo "==> Công cụ bluedrive-fp ($arch)"
xcrun swiftc -module-name bluedrive_fp -target "$target" -sdk "$sdk" -O -framework FileProvider -o "$out/bluedrive-fp" "$here/Helper/main.swift"
sed -e "s/@APP_GROUP@/$group/g" "$here/Helper/Helper.entitlements.template" > "$work/helper.entitlements"
codesign --force --options runtime --timestamp=none --sign "$identity" --entitlements "$work/helper.entitlements" "$out/bluedrive-fp"
codesign --verify --verbose "$appex" "$out/bluedrive-fp"
echo "Xong: $appex, $out/bluedrive-fp"
