#!/bin/zsh
# Penguin (Mac) — derler ve mac/build/Penguin.app paketini kurar.
# Kullanım:  ./mac/build.sh          (release)
#            ./mac/build.sh debug
set -euo pipefail

cd "$(dirname "$0")"
CONFIG="${1:-release}"
APP="build/Penguin.app"
VERSION="0.1.0"

swift build -c "$CONFIG"
BIN="$(swift build -c "$CONFIG" --show-bin-path)/Penguin"

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/Penguin"
cp ../src/Penguin/assets/penguin.png "$APP/Contents/Resources/penguin.png"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>Penguin</string>
    <key>CFBundleDisplayName</key><string>Penguin</string>
    <key>CFBundleIdentifier</key><string>io.github.omerp14.penguin</string>
    <key>CFBundleExecutable</key><string>Penguin</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>$VERSION</string>
    <key>CFBundleVersion</key><string>$VERSION</string>
    <key>LSMinimumSystemVersion</key><string>13.0</string>
    <key>LSUIElement</key><true/>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

# Ad-hoc imza (Apple Silicon'da çalıştırmak için gerekli).
codesign --force --sign - "$APP" >/dev/null
echo "Hazır: $(pwd)/$APP"
