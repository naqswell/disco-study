#!/bin/sh
# Installs the mod loader, the launcher and the Disco Study plugin into a local macOS Steam copy
# of Disco Elysium: The Final Cut (Apple Silicon, native arm64). Close the game first.
#
#   scripts/install-macos.sh [game folder]
#
# Game folder defaults to DISCO_ELYSIUM_DIR, then Steam's default library. The plugin DLLs are
# taken from DISCOSTUDY_PLUGIN_DIR, ./plugin (release zip), or the repo's build output.
#
# The macOS mod loader is the MIT-licensed patched BepInEx build from NonVisualCalculus
# (https://github.com/rashadnaqeeb/NonVisualCalculus), pinned to one commit. Its license notices are
# installed with it. Nothing from the game is copied anywhere except the loader inside the game
# folder itself.
set -eu

here=$(cd "$(dirname "$0")" && pwd)
game_dir="${1:-${DISCO_ELYSIUM_DIR:-$HOME/Library/Application Support/Steam/steamapps/common/Disco Elysium}}"

loader_repo="https://raw.githubusercontent.com/rashadnaqeeb/NonVisualCalculus/75179785eda5c6bc32e5e5b012a0ea121deecc08/third_party/bepinex-macos"
loader_name="BepInEx-Unity.IL2CPP-macos-arm64-nvc.zip"
loader_sha256="7f8128387d654087e537b92ee68c2ba41efd169f72a8deb6425f39f135e3b3dd"

if [ "$(sysctl -n hw.optional.arm64 2>/dev/null || echo 0)" != 1 ]; then
    echo "Disco Study on macOS needs an Apple Silicon Mac." >&2
    exit 1
fi
if [ ! -d "$game_dir/disco.app" ]; then
    echo "Disco Elysium was not found at: $game_dir" >&2
    echo "Pass the folder containing disco.app, or set DISCO_ELYSIUM_DIR." >&2
    exit 1
fi

# --- plugin binaries -------------------------------------------------------------------------
plugin_dir="${DISCOSTUDY_PLUGIN_DIR:-}"
if [ -z "$plugin_dir" ]; then
    for candidate in "$here/plugin" \
        "$here/../src/DiscoStudy.Plugin/bin/Release/net6.0" \
        "$here/../src/DiscoStudy.Plugin/bin/Debug/net6.0"; do
        if [ -f "$candidate/DiscoStudy.Plugin.dll" ]; then
            plugin_dir="$candidate"
            break
        fi
    done
fi
if [ -z "$plugin_dir" ] || [ ! -f "$plugin_dir/DiscoStudy.Plugin.dll" ]; then
    echo "DiscoStudy.Plugin.dll not found. Build it first (dotnet build src/DiscoStudy.Plugin) or set DISCOSTUDY_PLUGIN_DIR." >&2
    exit 1
fi

# --- loader zip ------------------------------------------------------------------------------
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
zip="$here/loader/$loader_name"
if [ ! -f "$zip" ]; then
    zip="$tmp/$loader_name"
    echo "Downloading the macOS loader..."
    curl -fsSL "$loader_repo/$loader_name" -o "$zip"
fi
actual_sha=$(shasum -a 256 "$zip" | cut -d' ' -f1)
if [ "$actual_sha" != "$loader_sha256" ]; then
    echo "Loader checksum mismatch: got $actual_sha, expected $loader_sha256" >&2
    exit 1
fi

# --- install ---------------------------------------------------------------------------------
echo "Installing into: $game_dir"
rm -rf "$game_dir/BepInEx/core" "$game_dir/BepInEx/licenses" "$game_dir/dotnet" \
    "$game_dir/libdoorstop.dylib" "$game_dir/DiscoStudy.app" "$game_dir/BepInEx/plugins/DiscoStudy"
unzip -q -o "$zip" -d "$game_dir"
install -m 755 "$here/macos/run-modded.sh" "$game_dir/run-modded.sh"
cp -R "$here/macos/DiscoStudy.app" "$game_dir/DiscoStudy.app"
chmod 755 "$game_dir/DiscoStudy.app/Contents/MacOS/run-modded"
mkdir -p "$game_dir/BepInEx/plugins/DiscoStudy"
cp "$plugin_dir/DiscoStudy.Plugin.dll" "$plugin_dir/DiscoStudy.Core.dll" "$game_dir/BepInEx/plugins/DiscoStudy/"
# Apple Intelligence bridge (optional): use the built helper beside the DLLs, else build from source.
if [ -f "$plugin_dir/DiscoStudyAppleAI" ]; then
    install -m 755 "$plugin_dir/DiscoStudyAppleAI" "$game_dir/BepInEx/plugins/DiscoStudy/DiscoStudyAppleAI"
elif [ -f "$here/../tools/apple-intelligence/DiscoStudyAppleAI.swift" ] && command -v swiftc >/dev/null 2>&1; then
    echo "Building Apple Intelligence helper..."
    "$here/build-apple-ai.sh" "$game_dir/BepInEx/plugins/DiscoStudy/DiscoStudyAppleAI" >/dev/null
else
    echo "Apple Intelligence helper not built (no prebuilt DiscoStudyAppleAI and no swiftc); the mod falls back to OpenAI-compatible/offline LLM."
fi
xattr -dr com.apple.quarantine "$game_dir" 2>/dev/null || true

launch_option="\"$game_dir/DiscoStudy.app\" %command%"
if printf '%s' "$launch_option" | pbcopy 2>/dev/null; then
    copied=" (copied to clipboard)"
else
    copied=""
fi

cat <<EOF

Installed. One step remains, in Steam:
right-click Disco Elysium, Properties, General, Launch Options, and paste$copied:

$launch_option

Then launch from Steam. The first modded launch prepares interop assemblies for your copy
(a minute or two with a black screen). Plugin log: BepInEx/LogOutput.log in the game folder.
EOF
