#!/usr/bin/env python3
"""Build a compact free language pack for Disco Study from a Kaikki/Wiktextract JSONL dump.

Input: a Kaikki.org / Wiktextract JSONL file for the language being learned, e.g.
  https://kaikki.org/dictionary/English/kaikki.org-dictionary-English.jsonl.gz
  (or the same for German, French, ... ; data is CC BY-SA 4.0 from Wiktionary).
Output: a UTF-8 TSV (optionally gzip if the path ends in .gz) that the plugin loads from
  BepInEx/plugins/DiscoStudy/data/language-packs/<learn>-<target>.tsv

Format:
  #discostudy-language-pack<TAB>1<TAB>learn=en<TAB>learnName=English<TAB>target=ru<TAB>targetName=Russian
    <TAB>name=...<TAB>source=...<TAB>license=...<TAB>attribution=...
  lemma<TAB>pos<TAB>gloss<TAB>translations<TAB>synonyms

- gloss is in the learned language (the Wiktionary's own definitions, up to --max-senses
  definitions joined with " ; ").
- translations are the target-language equivalents found in the entry/senses (up to
  --max-translations, joined with "|").
- synonyms are in the learned language (up to --max-synonyms, joined with "|").
The pack is free and offline; no LLM or API key is used.

Examples:
  python3 tools/packs/build_pack.py kaikki.org-dictionary-English.jsonl \\
      data/language-packs/en-ru.tsv --target-code ru
  python3 tools/packs/build_pack.py kaikki.org-dictionary-German.jsonl.gz \\
      data/language-packs/de-ru.tsv.gz --learn-code de --target-code ru
"""
import argparse
import gzip
import json
import re
import sys
from pathlib import Path

HEADER_PREFIX = "#discostudy-language-pack"
FORMAT_VERSION = 1
SOURCE = "Kaikki/Wiktextract"
LICENSE = "CC BY-SA 4.0"
ATTRIBUTION = "Wiktionary contributors"

LANGUAGE_NAMES = {
    "en": "English",
    "ru": "Russian",
    "de": "German",
    "fr": "French",
    "es": "Spanish",
    "it": "Italian",
    "pt": "Portuguese",
    "nl": "Dutch",
    "cs": "Czech",
    "sv": "Swedish",
    "el": "Greek",
    "tr": "Turkish",
    "pl": "Polish",
    "uk": "Ukrainian",
    "zh": "Chinese",
    "ja": "Japanese",
    "ko": "Korean",
    "ar": "Arabic",
}

POS_NAMES = {
    "n": "noun",
    "noun": "noun",
    "v": "verb",
    "verb": "verb",
    "a": "adjective",
    "adj": "adjective",
    "adjective": "adjective",
    "r": "adverb",
    "adv": "adverb",
    "adverb": "adverb",
    "pron": "pronoun",
    "pronoun": "pronoun",
    "prep": "preposition",
    "preposition": "preposition",
    "conj": "conjunction",
    "conjunction": "conjunction",
    "det": "determiner",
    "determiner": "determiner",
    "num": "numeral",
    "numeral": "numeral",
    "intj": "interjection",
    "interjection": "interjection",
    "particle": "particle",
    "phrase": "phrase",
}


def language_name(code: str) -> str:
    return LANGUAGE_NAMES.get(code.lower(), code)


def language_code(value: str) -> str:
    text = (value or "").strip()
    if not text:
        return ""
    lowered = text.lower()
    if lowered in LANGUAGE_NAMES:
        return lowered
    for code, name in LANGUAGE_NAMES.items():
        if lowered == name.lower():
            return code
    return lowered[:2]


def normalize_pos(value: str) -> str:
    raw = (value or "").strip().lower()
    if raw in POS_NAMES:
        return POS_NAMES[raw]
    # Kaikki sometimes uses "noun phrase", "proper noun", "interjection", etc.
    return raw[:24] if raw else "word"


_SPACE_RE = re.compile(r"\s+")


def clean_text(value) -> str:
    if value is None:
        return ""
    text = str(value).replace("\t", " ").replace("\r", " ").replace("\n", " ")
    text = _SPACE_RE.sub(" ", text).strip()
    return text.replace("|", "/")


def clip_text(text: str, limit: int) -> str:
    if limit <= 0 or len(text) <= limit:
        return text
    cut = text[:limit]
    space = cut.rfind(" ")
    if space > 0:
        cut = cut[:space]
    return cut.rstrip(" ,;:-") + "…"


def item_matches_language(item: dict, target_code: str, target_name: str) -> bool:
    if not isinstance(item, dict):
        return False
    code = str(item.get("code") or item.get("lang_code") or "").strip().lower()
    lang = str(item.get("lang") or "").strip().lower()
    wanted_code = target_code.lower()
    wanted_name = target_name.lower()
    if code and code == wanted_code:
        return True
    if lang and (lang == wanted_name or lang == wanted_code):
        return True
    return False


def _add_unique(values: list, seen: set, value: str, limit: int) -> None:
    if len(values) >= limit:
        return
    cleaned = clean_text(value)
    if cleaned and cleaned not in seen:
        seen.add(cleaned)
        values.append(cleaned)


def collect_translations(entry: dict, sense: dict, target_code: str, target_name: str, limit: int) -> list:
    result, seen = [], set()
    containers = []
    for holder in (sense, entry):
        if isinstance(holder, dict):
            tr = holder.get("translations")
            if isinstance(tr, list):
                containers.append(tr)
    for container in containers:
        for item in container:
            if len(result) >= limit:
                break
            if isinstance(item, str):
                if not target_code:
                    _add_unique(result, seen, item, limit)
                continue
            if not isinstance(item, dict):
                continue
            if not item_matches_language(item, target_code, target_name):
                continue
            _add_unique(result, seen, item.get("word") or item.get("translation") or item.get("form") or "", limit)
    return result


def collect_synonyms(entry: dict, sense: dict, limit: int) -> list:
    result, seen = [], set()
    for holder in (sense, entry):
        if not isinstance(holder, dict):
            continue
        syns = holder.get("synonyms")
        if not isinstance(syns, list):
            continue
        for item in syns:
            if len(result) >= limit:
                break
            if isinstance(item, str):
                _add_unique(result, seen, item, limit)
            elif isinstance(item, dict):
                _add_unique(result, seen, item.get("word") or item.get("form") or "", limit)
    return result


def collect_glosses(sense: dict) -> list:
    glosses = sense.get("glosses") if isinstance(sense, dict) else None
    if not isinstance(glosses, list):
        return []
    out = []
    for gloss in glosses:
        cleaned = clean_text(gloss)
        if cleaned:
            out.append(cleaned)
    return out


def build_rows(
    entries,
    learn_code: str,
    learn_name: str,
    target_code: str,
    target_name: str,
    max_senses: int = 5,
    max_gloss_chars: int = 280,
    max_translations: int = 8,
    max_synonyms: int = 8,
):
    """Turn an iterable of Kaikki entry dicts into sorted pack rows (lemma, pos, gloss, translations, synonyms)."""
    grouped = {}
    order = []
    form_bases = {}
    for entry in entries:
        if not isinstance(entry, dict):
            continue
        entry_lang = str(entry.get("lang_code") or "").strip().lower()
        if entry_lang and learn_code and entry_lang != learn_code.lower():
            continue
        lemma = clean_text(entry.get("word"))
        if not lemma:
            continue
        lemma = lemma.lower()
        forms = entry.get("forms")
        if isinstance(forms, list):
            for form in forms:
                form_text = ""
                if isinstance(form, str):
                    form_text = clean_text(form).lower()
                elif isinstance(form, dict):
                    form_text = clean_text(form.get("form")).lower()
                if form_text and form_text != lemma:
                    form_bases.setdefault(form_text, set()).add(lemma)
        pos = normalize_pos(entry.get("pos"))
        key = (lemma, pos)
        if key not in grouped:
            grouped[key] = {
                "glosses": [],
                "gloss_seen": set(),
                "translations": [],
                "translation_seen": set(),
                "synonyms": [],
                "synonym_seen": set(),
            }
            order.append(key)
        bucket = grouped[key]
        senses = entry.get("senses")
        if isinstance(senses, list):
            for sense in senses:
                if not isinstance(sense, dict):
                    continue
                if len(bucket["glosses"]) < max_senses:
                    for gloss in collect_glosses(sense):
                        if len(bucket["glosses"]) >= max_senses:
                            break
                        if gloss not in bucket["gloss_seen"]:
                            bucket["gloss_seen"].add(gloss)
                            bucket["glosses"].append(gloss)
                for translation in collect_translations(entry, sense, target_code, target_name, max_translations):
                    _add_unique(bucket["translations"], bucket["translation_seen"], translation, max_translations)
                for synonym in collect_synonyms(entry, sense, max_synonyms):
                    _add_unique(bucket["synonyms"], bucket["synonym_seen"], synonym, max_synonyms)
        else:
            for translation in collect_translations(entry, {}, target_code, target_name, max_translations):
                _add_unique(bucket["translations"], bucket["translation_seen"], translation, max_translations)
            for synonym in collect_synonyms(entry, {}, max_synonyms):
                _add_unique(bucket["synonyms"], bucket["synonym_seen"], synonym, max_synonyms)

    rows = []
    for key in order:
        lemma, pos = key
        bucket = grouped[key]
        gloss = clip_text(" ; ".join(bucket["glosses"]), max_gloss_chars)
        translations = bucket["translations"]
        synonyms = bucket["synonyms"]
        if not gloss and not translations:
            continue
        rows.append((lemma, pos, gloss, "|".join(translations), "|".join(synonyms)))

    # Inflected forms (children -> child, Hunde -> hund) as exception rows: form<TAB>x<TAB>bases.
    for form in sorted(form_bases):
        bases = sorted(form_bases[form])
        rows.append((form, "x", "|".join(bases), "", ""))
    rows.sort(key=lambda row: (row[0], row[1]))
    return rows


def header_line(learn_code: str, learn_name: str, target_code: str, target_name: str, name: str) -> str:
    fields = [
        HEADER_PREFIX,
        str(FORMAT_VERSION),
        f"learn={learn_code}",
        f"learnName={learn_name}",
        f"target={target_code}",
        f"targetName={target_name}",
        f"name={name}",
        f"source={SOURCE}",
        f"license={LICENSE}",
        f"attribution={ATTRIBUTION}",
    ]
    return "\t".join(fields)


def write_pack(path: Path, header: str, rows) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    opener = gzip.open if str(path).endswith(".gz") else open
    kwargs = {"encoding": "utf-8", "newline": "\n"}
    if str(path).endswith(".gz"):
        kwargs["compresslevel"] = 9
    with opener(path, "wt", **kwargs) as handle:
        handle.write(header + "\n")
        for lemma, pos, gloss, translations, synonyms in rows:
            handle.write(f"{lemma}\t{pos}\t{gloss}\t{translations}\t{synonyms}\n")


def open_text(path: str):
    if path == "-":
        return sys.stdin
    if path.endswith(".gz"):
        return gzip.open(path, "rt", encoding="utf-8", errors="replace")
    return open(path, "r", encoding="utf-8", errors="replace")


def parse_args(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("input", help="Kaikki/Wiktextract JSONL file (.jsonl or .jsonl.gz), or - for stdin")
    parser.add_argument("output", help="pack .tsv or .tsv.gz path")
    parser.add_argument("--learn-code", default="en", help="language being learned (ISO code, e.g. en, de, fr)")
    parser.add_argument("--learn-language", default="", help="display name of the learned language (default: from code)")
    parser.add_argument("--target-code", default="ru", help="explanation/translation language code (e.g. ru, en)")
    parser.add_argument("--target-language", default="", help="display name of the target language (default: from code)")
    parser.add_argument("--name", default="", help="pack display name (default: Wiktionary <Learn> → <Target>)")
    parser.add_argument("--max-senses", type=int, default=5, help="max definitions kept per word+part of speech")
    parser.add_argument("--max-gloss-chars", type=int, default=280, help="max gloss length per row")
    parser.add_argument("--max-translations", type=int, default=8, help="max translations kept per row")
    parser.add_argument("--max-synonyms", type=int, default=8, help="max synonyms kept per row")
    return parser.parse_args(argv)


def main(argv=None) -> int:
    args = parse_args(argv or sys.argv[1:])
    learn_code = language_code(args.learn_code)
    target_code = language_code(args.target_code)
    learn_name = args.learn_language.strip() or language_name(learn_code)
    target_name = args.target_language.strip() or language_name(target_code)
    name = args.name.strip() or f"Wiktionary {learn_name} → {target_name}"

    try:
        handle = open_text(args.input)
    except OSError as exc:
        print(f"could not open input: {exc}", file=sys.stderr)
        return 1

    def entries():
        for line in handle:
            line = line.strip()
            if not line:
                continue
            try:
                yield json.loads(line)
            except json.JSONDecodeError:
                continue

    try:
        rows = build_rows(
            entries(),
            learn_code,
            learn_name,
            target_code,
            target_name,
            max_senses=max(1, args.max_senses),
            max_gloss_chars=max(20, args.max_gloss_chars),
            max_translations=max(0, args.max_translations),
            max_synonyms=max(0, args.max_synonyms),
        )
    finally:
        if args.input != "-":
            handle.close()

    out = Path(args.output)
    try:
        write_pack(out, header_line(learn_code, learn_name, target_code, target_name, name), rows)
    except OSError as exc:
        print(f"could not write output: {exc}", file=sys.stderr)
        return 1

    with_translations = sum(1 for row in rows if row[3])
    size_mb = out.stat().st_size / 1e6
    print(f"wrote {len(rows)} entries ({with_translations} with translations) for {learn_name} → {target_name} -> {out} ({size_mb:.1f} MB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
