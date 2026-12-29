#!/bin/sh
# Double-click in Finder (macOS) to build disco-study.apkg + disco-study.csv from your saved
# Disco Study cards. Optional arguments are passed straight to export_anki.py:
#   Export Disco Study Deck.command [WORDS_JSON] [--out DIR] [--deck NAME]
# Without arguments it uses the default Steam install (or $DISCO_WORDS when set) and writes
# the export next to words.json, then reveals disco-study.apkg in Finder.
here=$(cd "$(dirname "$0")" && pwd)
out_dir=""

if [ "$#" -eq 0 ] && [ -z "${DISCO_WORDS:-}" ]; then
    for candidate in \
        "$HOME/Library/Application Support/Steam/steamapps/common/Disco Elysium/BepInEx/plugins/DiscoStudy/words.json" \
        "$HOME/.steam/steam/steamapps/common/Disco Elysium/BepInEx/plugins/DiscoStudy/words.json"; do
        if [ -f "$candidate" ]; then
            out_dir=$(dirname "$candidate")
            break
        fi
    done
fi

python3 "$here/export_anki.py" "$@"
status=$?

if [ "$status" -eq 0 ] && [ -n "$out_dir" ] && [ -f "$out_dir/disco-study.apkg" ]; then
    if command -v open >/dev/null 2>&1; then
        open -R "$out_dir/disco-study.apkg" 2>/dev/null || true
    fi
fi

echo
echo "Press Return to close."
read -r _
exit "$status"
