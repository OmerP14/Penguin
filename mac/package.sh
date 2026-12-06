#!/bin/zsh
# Penguin (Mac) — yayın paketi: release derlemesi + mac/build/Penguin-mac.zip (GitHub Release'e yüklenir).
# Kullanım:  ./mac/package.sh
set -euo pipefail
cd "$(dirname "$0")"
./build.sh release
rm -f build/Penguin-mac.zip
# ditto: macOS'un kendi arşivleyicisi; imzayı ve paket yapısını bozmadan sıkıştırır.
ditto -c -k --keepParent build/Penguin.app build/Penguin-mac.zip
codesign --verify --deep --strict build/Penguin.app
echo "Paket: $(pwd)/build/Penguin-mac.zip ($(du -h build/Penguin-mac.zip | cut -f1))"
