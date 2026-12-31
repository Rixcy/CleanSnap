#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
version=${1:-1.0.0}
version=${version#v}
if [[ ! $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo "Expected a version such as v1.0.0" >&2
    exit 2
fi
notarize=${2:-}
if [[ -n $notarize && $notarize != --notarize ]]; then
    echo "Usage: macOS/build.sh [version] [--notarize]" >&2
    exit 2
fi
if [[ $notarize ]]; then
    : "${ASC_KEY_PATH:?}" "${ASC_KEY_ID:?}" "${ASC_ISSUER_ID:?}"
fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
app="$work/CleanSnap.app"
contents="$app/Contents"
icons="$work/CleanSnap.iconset"
mkdir -p "$contents/MacOS" "$contents/Resources" "$icons" dist

xcrun swiftc macOS/Sources/{CaptureModel,Markup,WindowShadow}.swift macOS/Tests/main.swift -o "$work/tests"
"$work/tests"
for arch in arm64 x86_64; do
    xcrun --sdk macosx swiftc -swift-version 5 -target "$arch-apple-macosx14.0" -O \
        -framework Carbon -framework ScreenCaptureKit -framework ServiceManagement \
        macOS/Sources/*.swift -o "$work/$arch"
done
binary="$contents/MacOS/CleanSnap"
xcrun lipo -create "$work/arm64" "$work/x86_64" -output "$binary"
# Xcode 27.3 treats a second architecture as another input file.
xcrun lipo "$binary" -verify_arch arm64
xcrun lipo "$binary" -verify_arch x86_64

cp macOS/Info.plist "$contents/"
for key in CFBundleVersion CFBundleShortVersionString; do
    plutil -replace "$key" -string "$version" "$contents/Info.plist"
done
plutil -lint "$contents/Info.plist"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" Assets/CleanSnap.png --out "$icons/icon_${size}x${size}.png" >/dev/null
    double=$((size * 2))
    sips -z "$double" "$double" Assets/CleanSnap.png --out "$icons/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$contents/Resources/CleanSnap.icns"
cp LICENSE Assets/SettingsHeader.png "$contents/Resources/"
if [[ $notarize ]]; then
    codesign --force --options runtime --timestamp --sign "Developer ID Application" "$app"
    ditto -c -k --keepParent "$app" "$work/notarize.zip"
    # A rejected app has no ticket, so stapling is what fails the build.
    xcrun notarytool submit "$work/notarize.zip" --wait \
        --key "$ASC_KEY_PATH" --key-id "$ASC_KEY_ID" --issuer "$ASC_ISSUER_ID"
    xcrun stapler staple "$app"
    spctl --assess --type execute --verbose "$app"
else
    codesign --force --sign - "$app"
fi
codesign --verify --strict --all-architectures "$app"
archive="CleanSnap-$version-macos-universal.zip"
ditto -c -k --keepParent "$app" "$work/$archive"
ditto -x -k "$work/$archive" "$work/unpacked"
codesign --verify --strict --all-architectures "$work/unpacked/CleanSnap.app"
mv "$work/$archive" "dist/$archive"
shasum -a 256 "dist/$archive"
