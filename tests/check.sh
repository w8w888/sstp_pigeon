#!/bin/sh
# Tests the window against a pretend Bottle. Pictures go in the folder given, or a temporary one.
set -eu
top=$(cd "$(dirname "$0")/.." && pwd)
out="${1:-$(mktemp -d)}"
mkdir -p "$out"
swiftc -swift-version 5 -parse-as-library -o "$out/check" "$top/mac/App.swift" "$top/mac/Window.swift" "$top/mac/Views.swift" "$top/mac/Manual.swift" "$top/tests/check_window.swift"
"$out/check" "$top" "$out"
