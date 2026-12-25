#!/bin/sh
# Builds Pigeon.app and puts it in ~/Applications. Needs only Apple's Command Line Tools.
set -eu
here=$(cd "$(dirname "$0")" && pwd)
to="${1:-$HOME/Applications}"
work=$(mktemp -d)
app="$work/Pigeon.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$work/Pigeon.iconset" "$to"
swiftc -O -swift-version 5 -o "$app/Contents/MacOS/Pigeon" "$here/App.swift" "$here/Window.swift" "$here/Views.swift" "$here/Manual.swift" "$here/main.swift" &
one=$!
(swift "$here/icon.swift" "$here/pigeon.jpg" "$work/Pigeon.iconset" && iconutil -c icns -o "$app/Contents/Resources/Pigeon.icns" "$work/Pigeon.iconset") &
two=$!
wait $one
wait $two
cp "$here/../src/bottle_core.py" "$here/../src/bottle_receiver.py" "$here/../MANUAL.md" "$app/Contents/Resources/"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleName</key><string>Pigeon</string>
<key>CFBundleIdentifier</key><string>io.github.w8w888.sstp-pigeon</string>
<key>CFBundleExecutable</key><string>Pigeon</string>
<key>CFBundleIconFile</key><string>Pigeon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>1.0</string>
<key>CFBundleVersion</key><string>1</string>
<key>LSMinimumSystemVersion</key><string>14.0</string>
<key>NSHighResolutionCapable</key><true/>
<key>NSHumanReadableCopyright</key><string>An unofficial client for SSTP Bottle</string>
</dict></plist>
PLIST
codesign --force --sign - "$app"
codesign --verify --strict "$app"
ditto "$app" "$to/Pigeon.app.new"
if [ -e "$to/Pigeon.app" ]; then mv "$to/Pigeon.app" "$work/previous.app"; fi
mv "$to/Pigeon.app.new" "$to/Pigeon.app"
echo "Installed $to/Pigeon.app"
