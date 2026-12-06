#!/bin/zsh
# Penguin (Mac) — derler ve mac/build/Penguin.app paketini kurar.
# Kullanım:  ./mac/build.sh          (release)
#            ./mac/build.sh debug
set -euo pipefail

cd "$(dirname "$0")"
CONFIG="${1:-release}"
APP="build/Penguin.app"
VERSION="1.0.0"

# Evrensel ikili: hem Apple Silicon (arm64) hem Intel (x86_64) Mac'lerde çalışır.
ARCHS=(--arch arm64 --arch x86_64)
swift build -c "$CONFIG" "${ARCHS[@]}"
BIN="$(swift build -c "$CONFIG" "${ARCHS[@]}" --show-bin-path)/Penguin"

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/Penguin"
cp ../src/Penguin/assets/penguin.png "$APP/Contents/Resources/penguin.png"
cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"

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
    <key>CFBundleIconFile</key><string>AppIcon</string>
    <key>CFBundleShortVersionString</key><string>$VERSION</string>
    <key>CFBundleVersion</key><string>$VERSION</string>
    <key>LSMinimumSystemVersion</key><string>13.0</string>
    <key>LSUIElement</key><true/>
    <key>NSHighResolutionCapable</key><true/>
    <key>NSAppleEventsUsageDescription</key><string>App Store'dan kurulan uygulamaları kaldırırken Finder'a Çöp Sepeti'ne taşıtmak için (şifreni macOS sorar). / To have Finder move App Store apps to the Trash when you uninstall them.</string>
</dict>
</plist>
PLIST

# İmza: bu Mac'te bir "Apple Development" sertifikası varsa onunla imzalanır. İmza her derlemede
# aynı kaldığı için macOS'un verdiğin izinleri (Tam Disk Erişimi, klasör erişimi) unutmaz.
# Sertifika yoksa geçici (ad-hoc) imza: çalışır ama izinler her derlemede yeniden sorulur.
IDENTITY="$(security find-identity -v -p codesigning 2>/dev/null | grep -m1 'Apple Development' | awk '{print $2}')"
if [[ -n "$IDENTITY" ]]; then
    codesign --force --sign "$IDENTITY" "$APP" >/dev/null
    echo "İmza: Apple Development (kalıcı)"
else
    codesign --force --sign - "$APP" >/dev/null
    echo "İmza: geçici (ad-hoc) — izinler her derlemede sıfırlanır"
fi
echo "Hazır: $(pwd)/$APP"
