#!/bin/sh
# Builds Bottle.app and puts it in ~/Applications. Needs only Apple's Command Line Tools.
set -eu
here=$(cd "$(dirname "$0")" && pwd)
to="${1:-$HOME/Applications}"
work=$(mktemp -d)
app="$work/Bottle.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$work/Bottle.iconset" "$to"
swiftc -O -swift-version 5 -o "$app/Contents/MacOS/Bottle" "$here/App.swift" "$here/main.swift" &
one=$!
(swift "$here/icon.swift" "$work/Bottle.iconset" && iconutil -c icns -o "$app/Contents/Resources/Bottle.icns" "$work/Bottle.iconset") &
two=$!
wait $one
wait $two
cp "$here/../src/bottle_core.py" "$here/../src/bottle_receiver.py" "$here/../src/index.html" "$app/Contents/Resources/"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleName</key><string>Bottle</string>
<key>CFBundleIdentifier</key><string>io.github.w8w888.sstp-pigeon</string>
<key>CFBundleExecutable</key><string>Bottle</string>
<key>CFBundleIconFile</key><string>Bottle</string>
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
ditto "$app" "$to/Bottle.app.new"
if [ -e "$to/Bottle.app" ]; then mv "$to/Bottle.app" "$work/previous.app"; fi
mv "$to/Bottle.app.new" "$to/Bottle.app"
echo "Installed $to/Bottle.app"
