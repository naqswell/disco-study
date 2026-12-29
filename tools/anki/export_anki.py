#!/usr/bin/env python3
"""Turn Disco Study saved words (words.json) into an Anki sentence-cloze deck.

    python3 tools/anki/export_anki.py [WORDS_JSON] [--out DIR] [--deck NAME]

WORDS_JSON defaults to the plugin's words.json in the Disco Elysium Steam install
(or $DISCO_WORDS). Outputs, in --out (default: the folder of words.json):

    disco-study.apkg   double-click to import into Anki (note types "DiscoStudy Sentence Cloze"
                       for saved words and "DiscoStudy Sentence" for saved sentence cards)
    disco-study.csv    plain CSV fallback (columns: Text, Back Extra, Tags)

One note per saved word or sentence card (every row in words.json is exported; the
mod keeps no learning status, caps or trays), one cloze per note, no duplicates for
line + word/sentence.
The cloze/back rules mirror src/DiscoStudy.Core/AnkiExporter.cs - keep the two in
sync (tools/anki/test_export_anki.py pins this side, Core tests pin the C# side).

The exported .apkg is a self-contained deck file: send it or import it into Anki
whenever you like (re-importing adds only new notes). No Anki server needed.
"""

import argparse
import csv
import hashlib
import html
import json
import os
import re
import sqlite3
import sys
import time
import zipfile

DECK_NAME = "Disco Study"
MODEL_NAME = "DiscoStudy Sentence Cloze"
SENTENCE_MODEL_NAME = "DiscoStudy Sentence"
BASE_TAG = "disco-study"

# Fixed ids so re-imports map to the same note types and deck instead of duplicating them.
MODEL_ID = 1798761600001
DECK_ID = 1798761600002
SENTENCE_MODEL_ID = 1798761600003

STYLE = """\
.card { font-family: -apple-system, "Helvetica Neue", Arial, sans-serif; font-size: 20px;
        text-align: left; color: #1c1c1e; background-color: #fbfaf7; }
.speaker { font-size: 12px; font-weight: bold; letter-spacing: 0.08em; text-transform: uppercase;
           color: #9a6b1f; margin-bottom: 10px; }
.line { font-family: Georgia, "Times New Roman", serif; font-size: 22px; line-height: 1.5; }
.cloze { font-weight: bold; color: #c2410c; }
#answer { border-top: 1px solid #d9d4c7; margin-top: 16px; padding-top: 12px; }
.label { font-size: 11px; font-weight: bold; letter-spacing: 0.08em; text-transform: uppercase;
         color: #7c818c; margin-top: 12px; margin-bottom: 2px; }
.meaning { font-size: 19px; }
.rephrase, .translation, .gist, .chunk, .notice, .grammar, .tone { font-size: 18px; }
.muted { color: #8a8f98; font-style: italic; }
"""

APKG_SCHEMA = """
CREATE TABLE col (
    id integer primary key, crt integer not null, mod integer not null, scm integer not null,
    ver integer not null, dty integer not null, usn integer not null, ls integer not null,
    conf text not null, models text not null, decks text not null, dconf text not null, tags text not null);
CREATE TABLE notes (
    id integer primary key, guid text not null, mid integer not null, mod integer not null,
    usn integer not null, tags text not null, flds text not null, sfld integer not null,
    csum integer not null, flags integer not null, data text not null);
CREATE TABLE cards (
    id integer primary key, nid integer not null, did integer not null, ord integer not null,
    mod integer not null, usn integer not null, type integer not null, queue integer not null,
    due integer not null, ivl integer not null, factor integer not null, reps integer not null,
    lapses integer not null, left integer not null, odue integer not null, odid integer not null,
    flags integer not null, data text not null);
CREATE TABLE revlog (
    id integer primary key, cid integer not null, usn integer not null, ease integer not null,
    ivl integer not null, lastIvl integer not null, factor integer not null, time integer not null,
    type integer not null);
CREATE TABLE graves (usn integer not null, oid integer not null, type integer not null);
CREATE INDEX ix_notes_usn on notes (usn);
CREATE INDEX ix_cards_usn on cards (usn);
CREATE INDEX ix_revlog_usn on revlog (usn);
CREATE INDEX ix_cards_nid on cards (nid);
CREATE INDEX ix_cards_sched on cards (did, queue, due);
CREATE INDEX ix_revlog_cid on revlog (cid);
CREATE INDEX ix_notes_csum on notes (csum);
"""


def as_text(value):
    """String fields from the JSON file; anything that is not a string counts as empty."""
    return value.strip() if isinstance(value, str) else ""


def escape(text):
    """Escape only the HTML-significant characters (same table as the C# exporter)."""
    return html.escape(text or "", quote=True)


def multiline(text):
    return escape(text).replace("\r\n", "\n").replace("\n", "<br>")


def _simple_lower(text):
    """Length-preserving lowercase: a character whose lowercase expands (e.g. U+0130) stays as is."""
    out = []
    for ch in text:
        low = ch.lower()
        out.append(low if len(low) == 1 else ch)
    return "".join(out)


def normalize_word(text):
    """Dedupe key: trimmed, simple lowercase - mirrors WordStore.NormalizeWord in C#."""
    return _simple_lower((text or "").strip())


def _simple_upper(text):
    """Length-preserving uppercase, like .NET OrdinalIgnoreCase per char."""
    out = []
    for ch in text:
        up = ch.upper()
        out.append(up if len(up) == 1 else ch)
    return "".join(out)


def _is_word_char(ch):
    """Letter or decimal digit, matching C# char.IsLetterOrDigit (not superscripts/fractions)."""
    return ch.isalpha() or ch.isdecimal()


def find_occurrence(line, word):
    """First whole-word, case-insensitive match of word in line (original-string indices), or -1."""
    if not word:
        return -1
    length = len(word)
    target = _simple_upper(word)
    for index in range(0, len(line) - length + 1):
        if _simple_upper(line[index:index + length]) != target:
            continue
        before_ok = index == 0 or not _is_word_char(line[index - 1]) or not _is_word_char(word[0])
        after = index + length
        after_ok = after >= len(line) or not _is_word_char(line[after]) or not _is_word_char(word[-1])
        if before_ok and after_ok:
            return index
    return -1


def cloze_sentence(line, word):
    line = line or ""
    word = (word or "").strip()
    if not word:
        return escape(line)
    index = find_occurrence(line, word)
    if index < 0:
        return escape(line) + " — {{c1::" + escape(word) + "}}"
    return (
        escape(line[:index])
        + "{{c1::" + escape(line[index:index + len(word)]) + "}}"
        + escape(line[index + len(word):])
    )


def build_front(word):
    parts = []
    speaker = as_text(word.get("speaker"))
    if speaker:
        parts.append('<div class="speaker">' + escape(speaker) + "</div>")
    parts.append('<div class="line">' + cloze_sentence(as_text(word.get("line")), as_text(word.get("word"))) + "</div>")
    return "".join(parts)


def build_back(word):
    meaning = as_text(word.get("meaning"))
    gloss = as_text(word.get("gloss"))
    rephrase = as_text(word.get("rephrase"))
    translation = as_text(word.get("translation"))
    language = as_text(word.get("language"))

    parts = []
    primary = meaning or gloss
    if primary:
        parts.append('<div class="meaning">' + multiline(primary) + "</div>")
    if rephrase:
        parts.append('<div class="label">Simpler version</div>')
        parts.append('<div class="rephrase">' + multiline(rephrase) + "</div>")
    if translation:
        label = "Translation · " + language if language else "Translation"
        parts.append('<div class="label">' + escape(label) + "</div>")
        parts.append('<div class="translation">' + multiline(translation) + "</div>")
    if not parts:
        parts.append('<div class="muted">No meaning was saved with this word.</div>')
    return "".join(parts)


def slug(text):
    """Lower-case tag slug: letters/digits kept, runs of space/-/_ become one dash."""
    out = []
    for ch in (text or "").strip().lower():
        if ch.isalnum():
            out.append(ch)
        elif ch in " -_" and out and out[-1] != "-":
            out.append("-")
    return "".join(out).strip("-")


def tags_for_language(language):
    tags = [BASE_TAG]
    lang = slug(language)
    if lang:
        tags.append("lang::" + lang)
    return " ".join(tags)


def build_tags(word):
    return tags_for_language(as_text(word.get("language")))


def sentence_cloze(sentence, key_chunk):
    """Cloze the key chunk; with no revealed chunk, cloze the whole sentence."""
    sentence = sentence or ""
    key_chunk = (key_chunk or "").strip()
    if not key_chunk:
        return "{{c1::" + escape(sentence) + "}}"
    return cloze_sentence(sentence, key_chunk)


def build_sentence_front(sentence):
    parts = []
    speaker = as_text(sentence.get("speaker"))
    if speaker:
        parts.append('<div class="speaker">' + escape(speaker) + "</div>")
    parts.append(
        '<div class="line">'
        + sentence_cloze(as_text(sentence.get("sentence")), as_text(sentence.get("keyChunk")))
        + "</div>"
    )
    return "".join(parts)


def sentence_chunks(sentence):
    raw = sentence.get("chunks")
    if not isinstance(raw, list):
        return []
    chunks = []
    for chunk in raw:
        if not isinstance(chunk, dict):
            continue
        text = as_text(chunk.get("text"))
        plain = as_text(chunk.get("plain"))
        if text or plain:
            chunks.append((text, plain))
    return chunks


def build_sentence_back(sentence):
    gist = as_text(sentence.get("gist"))
    notice = as_text(sentence.get("notice"))
    grammar = as_text(sentence.get("grammar"))
    tone = as_text(sentence.get("tone"))
    translation = as_text(sentence.get("translation"))
    language = as_text(sentence.get("language"))

    parts = []
    if gist:
        parts.append('<div class="label">Gist</div>')
        parts.append('<div class="gist">' + multiline(gist) + "</div>")
    chunks = sentence_chunks(sentence)
    if chunks:
        parts.append('<div class="label">Breakdown</div>')
        for text, plain in chunks:
            parts.append('<div class="chunk">“' + escape(text) + "” — " + multiline(plain) + "</div>")
    for label, css_class, value in (
        ("What to notice", "notice", notice),
        ("Grammar", "grammar", grammar),
        ("Tone", "tone", tone),
    ):
        if value:
            parts.append('<div class="label">' + escape(label) + "</div>")
            parts.append('<div class="' + css_class + '">' + multiline(value) + "</div>")
    if translation:
        label = "Translation · " + language if language else "Translation"
        parts.append('<div class="label">' + escape(label) + "</div>")
        parts.append('<div class="translation">' + multiline(translation) + "</div>")
    if not parts:
        parts.append('<div class="muted">No explanation was saved with this sentence.</div>')
    return "".join(parts)


def build_sentence_tags(sentence):
    return tags_for_language(as_text(sentence.get("language")))


def load_store(path):
    with open(path, "r", encoding="utf-8") as handle:
        data = json.load(handle)
    if isinstance(data, list):
        words, sentences = data, []
    elif isinstance(data, dict):
        words = data.get("words") or []
        sentences = data.get("sentences") or []
    else:
        raise ValueError("words.json must contain an object with a 'words' list")
    if not isinstance(words, list):
        raise ValueError("words.json: 'words' must be a list")
    if not isinstance(sentences, list):
        raise ValueError("words.json: 'sentences' must be a list")
    return words, sentences


def load_words(path):
    return load_store(path)[0]


def build_notes(words):
    notes = []
    seen = set()
    for word in words:
        if not isinstance(word, dict):
            continue
        text = as_text(word.get("word"))
        line = as_text(word.get("line"))
        if not text or not line:
            continue
        entry_key = as_text(word.get("entryKey"))
        key = entry_key + "\n" + normalize_word(text)
        if key in seen:
            continue
        seen.add(key)
        notes.append({
            "front": build_front(word),
            "back": build_back(word),
            "tags": build_tags(word),
            "word": text,
            "entryKey": entry_key,
            "model": MODEL_NAME,
            "guidKey": key,
        })
    return notes


def build_sentence_notes(sentences):
    notes = []
    seen = set()
    for sentence in sentences:
        if not isinstance(sentence, dict):
            continue
        text = as_text(sentence.get("sentence"))
        if not text:
            continue
        entry_key = as_text(sentence.get("entryKey"))
        key = entry_key + "\n" + normalize_word(text)
        if key in seen:
            continue
        seen.add(key)
        notes.append({
            "front": build_sentence_front(sentence),
            "back": build_sentence_back(sentence),
            "tags": build_sentence_tags(sentence),
            "word": as_text(sentence.get("keyChunk")),
            "entryKey": entry_key,
            "model": SENTENCE_MODEL_NAME,
            "guidKey": key,
        })
    return notes


def build_all_notes(words, sentences):
    return build_notes(words) + build_sentence_notes(sentences)


def default_dconf(mod):
    return {
        "id": 1, "name": "Default", "replayq": True, "mod": mod, "usn": 0, "reps": 0,
        "timer": 0, "maxTaken": 60, "autoplay": True,
        "lapse": {"leechFails": 8, "minInt": 1, "delays": [10], "leechAction": 0, "mult": 0.0},
        "rev": {"perDay": 100, "ease4": 1.3, "fuzz": 0.05, "minSpace": 1, "ivlFct": 1.0,
                "maxIvl": 36500, "hardFactor": 1.2, "bury": True},
        "new": {"perDay": 20, "delays": [1.0, 10.0], "separate": True, "order": 1,
                "bury": True, "initialFactor": 2500, "ints": [1, 4, 7]},
    }


def deck_entry(deck_id, name, mod):
    return {
        "id": deck_id, "name": name, "mod": mod, "usn": 0, "desc": "", "dyn": 0,
        "collapsed": False, "browserCollapsed": False, "extendNew": 10, "extendRev": 50,
        "conf": 1, "newToday": [0, 0], "revToday": [0, 0], "lrnToday": [0, 0], "timeToday": [0, 0],
    }


def model_entry(mod, model_id=MODEL_ID, model_name=MODEL_NAME):
    return {
        "id": model_id, "name": model_name, "type": 1, "mod": mod, "usn": 0, "sortf": 0,
        "did": DECK_ID, "tags": [], "vers": [],
        "tmpls": [{
            "name": "Cloze", "ord": 0,
            "qfmt": "{{cloze:Text}}",
            "afmt": '{{cloze:Text}}\n<div id="answer">{{Back Extra}}</div>',
            "bqfmt": "", "bafmt": "", "did": None, "bfont": "", "bsize": 0,
        }],
        "flds": [
            {"name": "Text", "ord": 0, "sticky": False, "rtl": False, "font": "Arial", "size": 20, "media": []},
            {"name": "Back Extra", "ord": 1, "sticky": False, "rtl": False, "font": "Arial", "size": 20, "media": []},
        ],
        "css": STYLE,
        "latexPre": "\\documentclass[12pt]{article}\n\\special{preamble}{\\usepackage{amsmath}\n"
                    "\\usepackage{amssymb}\n\\usepackage{amsfonts}}\n\\begin{document}",
        "latexPost": "\\end{document}",
    }


def strip_html(text):
    return re.sub(r"<[^>]+>", "", text or "")


def field_checksum(text):
    return int(hashlib.sha1((text or "").encode("utf-8")).hexdigest()[:8], 16)


def build_collection_sqlite(path, notes):
    now_sec = int(time.time())
    now_ms = now_sec * 1000
    db = sqlite3.connect(path)
    try:
        db.executescript(APKG_SCHEMA)
        conf = {
            "nextPos": len(notes) + 1, "estTimes": True, "activeDecks": [1], "sortType": "noteFld",
            "timeLim": 0, "sortBackwards": False, "addToCur": True, "curDeck": 1, "newBury": True,
            "newSpread": 0, "dueCounts": True, "curModel": MODEL_ID, "collapseTime": 1200,
        }
        models = {
            str(MODEL_ID): model_entry(now_sec, MODEL_ID, MODEL_NAME),
            str(SENTENCE_MODEL_ID): model_entry(now_sec, SENTENCE_MODEL_ID, SENTENCE_MODEL_NAME),
        }
        decks = {
            "1": deck_entry(1, "Default", now_sec),
            str(DECK_ID): deck_entry(DECK_ID, DECK_NAME, now_sec),
        }
        dconf = {"1": default_dconf(now_sec)}
        db.execute(
            "INSERT INTO col (id, crt, mod, scm, ver, dty, usn, ls, conf, models, decks, dconf, tags) "
            "VALUES (1, ?, ?, ?, 11, 0, 0, 0, ?, ?, ?, ?, ?)",
            (now_sec, now_ms, now_ms, json.dumps(conf), json.dumps(models), json.dumps(decks),
             json.dumps(dconf), "{}"),
        )
        for index, note in enumerate(notes):
            note_id = now_ms + index
            card_id = now_ms + 100000 + index
            model_name = note.get("model") or MODEL_NAME
            model_id = SENTENCE_MODEL_ID if model_name == SENTENCE_MODEL_NAME else MODEL_ID
            guid_key = note.get("guidKey") or (note["entryKey"] + "\n" + normalize_word(note["word"]))
            guid = hashlib.sha1(guid_key.encode("utf-8")).hexdigest()[:16]
            fields = note["front"] + "\x1f" + note["back"]
            sfld = strip_html(note["front"])
            tags = " " + note["tags"] + " "
            db.execute(
                "INSERT INTO notes (id, guid, mid, mod, usn, tags, flds, sfld, csum, flags, data) "
                "VALUES (?, ?, ?, ?, -1, ?, ?, ?, ?, 0, '')",
                (note_id, guid, model_id, now_sec, tags, fields, sfld, field_checksum(sfld)),
            )
            db.execute(
                "INSERT INTO cards (id, nid, did, ord, mod, usn, type, queue, due, ivl, factor, reps, "
                "lapses, left, odue, odid, flags, data) VALUES (?, ?, ?, 0, ?, -1, 0, 0, ?, 0, 0, 0, 0, 0, 0, 0, 0, '')",
                (card_id, note_id, DECK_ID, now_sec, index + 1),
            )
        db.commit()
    finally:
        db.close()


def write_apkg(path, notes):
    temporary = path + ".building"
    partial = path + ".writing"
    for leftover in (temporary, partial):
        if os.path.exists(leftover):
            os.remove(leftover)
    try:
        build_collection_sqlite(temporary, notes)
        with zipfile.ZipFile(partial, "w", zipfile.ZIP_DEFLATED) as archive:
            archive.write(temporary, "collection.anki2")
            archive.writestr("media", "{}")
        # Atomic replace: a failed/interrupted write never truncates an existing deck.
        os.replace(partial, path)
    finally:
        for leftover in (temporary, partial):
            if os.path.exists(leftover):
                os.remove(leftover)


def write_csv(path, notes):
    with open(path, "w", encoding="utf-8", newline="") as handle:
        writer = csv.writer(handle)
        # Anki text-import header: names the columns and marks the row as a directive, not a note.
        writer.writerow(["#columns:Text", "Back Extra", "Tags"])
        for note in notes:
            writer.writerow([note["front"], note["back"], note["tags"]])


def candidate_paths():
    home = os.path.expanduser("~")
    relative = os.path.join("BepInEx", "plugins", "DiscoStudy", "words.json")
    return [
        os.path.join(home, "Library", "Application Support", "Steam", "steamapps", "common",
                     "Disco Elysium", relative),
        os.path.join("C:" + os.sep, "Program Files (x86)", "Steam", "steamapps", "common",
                     "Disco Elysium", relative),
        os.path.join(home, ".steam", "steam", "steamapps", "common", "Disco Elysium", relative),
    ]


def main(argv=None):
    global DECK_NAME
    parser = argparse.ArgumentParser(description="Export Disco Study saved words to an Anki sentence-cloze deck.")
    parser.add_argument("words", nargs="?", help="path to words.json (default: the plugin's file)")
    parser.add_argument("--out", help="output folder (default: the folder of words.json)")
    parser.add_argument("--deck", default=DECK_NAME, help="deck name (default: %(default)s)")
    args = parser.parse_args(argv)
    deck = (args.deck or "").strip()
    if not deck:
        print("--deck must not be empty", file=sys.stderr)
        return 1
    DECK_NAME = deck

    env_path = os.environ.get("DISCO_WORDS", "")
    if args.words:
        path = args.words
    elif env_path:
        path = env_path  # explicit: never fall through to the default installs
    else:
        path = ""
        for candidate in candidate_paths():
            if os.path.exists(candidate):
                path = candidate
                break
    if not path or not os.path.exists(path):
        print("words.json not found%s. Pass its path: export_anki.py <words.json>"
              % (" ($DISCO_WORDS=" + env_path + ")" if env_path and not args.words else ""), file=sys.stderr)
        return 1

    try:
        words, sentences = load_store(path)
        notes = build_all_notes(words, sentences)
    except (OSError, ValueError) as error:
        print("Could not read %s: %s" % (path, error), file=sys.stderr)
        return 1
    if not notes:
        print("No saved cards to export.", file=sys.stderr)
        return 1

    out_dir = args.out or os.path.dirname(os.path.abspath(path))
    apkg_path = os.path.join(out_dir, "disco-study.apkg")
    csv_path = os.path.join(out_dir, "disco-study.csv")
    try:
        os.makedirs(out_dir, exist_ok=True)
        write_apkg(apkg_path, notes)
        write_csv(csv_path, notes)
    except (OSError, sqlite3.Error, zipfile.BadZipFile) as error:
        print("Could not write the export: %s" % error, file=sys.stderr)
        return 1
    print("Exported %d note(s) from %s" % (len(notes), path))
    print("  deck: %s" % apkg_path)
    print("  csv:  %s" % csv_path)
    return 0


if __name__ == "__main__":
    sys.exit(main())
