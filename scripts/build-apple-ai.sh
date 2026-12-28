#!/bin/sh
# Builds the Apple Intelligence helper for Disco Study (macOS 26+, Apple Silicon).
#
#   scripts/build-apple-ai.sh [output path]
#
# Default output: src/DiscoStudy.Plugin/bin/Release/net6.0/DiscoStudyAppleAI, so it sits beside
# the Release DLLs for copying into BepInEx/plugins/DiscoStudy/. Needs Xcode / swiftc.
set -eu
here=$(cd "$(dirname "$0")" && pwd)
src="$here/../tools/apple-intelligence/DiscoStudyAppleAI.swift"
out="${1:-$here/../src/DiscoStudy.Plugin/bin/Release/net6.0/DiscoStudyAppleAI}"
if ! command -v swiftc >/dev/null 2>&1; then
    echo "swiftc not found; install Xcode or the Command Line Tools." >&2
    exit 1
fi
mkdir -p "$(dirname "$out")"
swiftc -O -parse-as-library -target arm64-apple-macosx26.0 "$src" -o "$out"
chmod 755 "$out"
echo "Built Apple Intelligence helper: $out"
