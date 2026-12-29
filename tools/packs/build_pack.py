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
import unicodedata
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
    if "-" in lowered:
        base = language_code(lowered.split("-", 1)[0])
        if base:
            return base
    # Unknown 2-letter codes are already codes; other unknown values stay whole so different
    # names can never collide on a made-up two-letter prefix (C# LanguageCodes does the same).
    return lowered


def fold_lemma(value) -> str:
    """Fold a lemma/form like C# WordForms.Normalize: strip outer punctuation, NFC, lowercase,
    drop the combining dot left by Turkish İ, fold Greek final sigma, curve apostrophes."""
    text = clean_text(value)
    if not text:
        return ""
    start, end = 0, len(text) - 1
    while start <= end and not text[start].isalnum():
        start += 1
    while end >= start and not text[end].isalnum():
        end -= 1
    if start > end:
        return ""
    text = text[start:end + 1].replace("\u2019", "'").replace("\u2018", "'")
    text = unicodedata.normalize("NFC", text).lower()
    text = text.replace("\u0307", "").replace("\u03c2", "\u03c3")
    return text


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
    cut = text[:max(1, limit - 1)]
    space = cut.rfind(" ")
    if space > 0:
        cut = cut[:space]
    return cut.rstrip(" ,;:-") + "…"


def header_field(value) -> str:
    """Single-line header value: no tabs/newlines/CR that could split or inject header fields."""
    return clean_text(value).replace("=", "-")


def is_gzip_path(path) -> bool:
    return str(path).lower().endswith(".gz")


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


def _append_unique(values: list, value: str, limit: int) -> None:
    if len(values) >= limit:
        return
    cleaned = clean_text(value)
    if cleaned and cleaned not in values:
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
    # Lightweight buckets: plain lists (no per-lemma sets) keep a full Kaikki dump manageable.
    # Each bucket is [glosses, translations, synonyms].
    grouped = {}
    form_bases = {}
    for entry in entries:
        if not isinstance(entry, dict):
            continue
        entry_lang = str(entry.get("lang_code") or "").strip().lower()
        if entry_lang and learn_code and entry_lang != learn_code.lower():
            continue
        lemma = fold_lemma(entry.get("word"))
        if not lemma:
            continue
        pos = normalize_pos(entry.get("pos"))
        key = (lemma, pos)
        bucket = grouped.get(key)
        if bucket is None:
            bucket = [[], [], []]
            grouped[key] = bucket
        has_content = False
        senses = entry.get("senses")
        if isinstance(senses, list):
            for sense in senses:
                if not isinstance(sense, dict):
                    continue
                if len(bucket[0]) < max_senses:
                    for gloss in collect_glosses(sense):
                        if len(bucket[0]) >= max_senses:
                            break
                        if gloss not in bucket[0]:
                            bucket[0].append(gloss)
                            has_content = True
                for translation in collect_translations(entry, sense, target_code, target_name, max_translations):
                    before = len(bucket[1])
                    _append_unique(bucket[1], translation, max_translations)
                    has_content = has_content or len(bucket[1]) != before
                for synonym in collect_synonyms(entry, sense, max_synonyms):
                    _append_unique(bucket[2], synonym, max_synonyms)
        # Top-level translations/synonyms also count when an entry has no senses list at all.
        for translation in collect_translations(entry, {}, target_code, target_name, max_translations):
            before = len(bucket[1])
            _append_unique(bucket[1], translation, max_translations)
            has_content = has_content or len(bucket[1]) != before
        for synonym in collect_synonyms(entry, {}, max_synonyms):
            _append_unique(bucket[2], synonym, max_synonyms)

        if not has_content:
            continue

        forms = entry.get("forms")
        if isinstance(forms, list):
            for form in forms:
                form_text = ""
                if isinstance(form, str):
                    form_text = fold_lemma(form)
                elif isinstance(form, dict):
                    form_text = fold_lemma(form.get("form"))
                if form_text and form_text != lemma:
                    bases = form_bases.setdefault(form_text, [])
                    if lemma not in bases:
                        bases.append(lemma)

    rows = []
    valid_lemmas = set()
    for key in sorted(grouped):
        lemma, pos = key
        glosses, translations, synonyms = grouped[key]
        gloss = clip_text(" ; ".join(glosses), max_gloss_chars)
        if not gloss and not translations:
            continue
        valid_lemmas.add(lemma)
        rows.append((lemma, pos, gloss, "|".join(translations), "|".join(synonyms)))

    # Inflected forms (children -> child, Hunde -> hund) as exception rows: form<TAB>x<TAB>bases.
    # Only rows whose base actually has a dictionary sense are emitted.
    for form in sorted(form_bases):
        bases = sorted(base for base in form_bases[form] if base in valid_lemmas)
        if bases:
            rows.append((form, "x", "|".join(bases), "", ""))
    rows.sort(key=lambda row: (row[0], row[1]))
    return rows


def header_line(learn_code: str, learn_name: str, target_code: str, target_name: str, name: str) -> str:
    fields = [
        HEADER_PREFIX,
        str(FORMAT_VERSION),
        f"learn={header_field(learn_code)}",
        f"learnName={header_field(learn_name)}",
        f"target={header_field(target_code)}",
        f"targetName={header_field(target_name)}",
        f"name={header_field(name)}",
        f"source={SOURCE}",
        f"license={LICENSE}",
        f"attribution={ATTRIBUTION}",
    ]
    return "\t".join(fields)


def write_pack(path: Path, header: str, rows) -> None:
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    gzipped = is_gzip_path(path)
    opener = gzip.open if gzipped else open
    kwargs = {"encoding": "utf-8", "newline": "\n"}
    if gzipped:
        kwargs["compresslevel"] = 9
    with opener(path, "wt", **kwargs) as handle:
        handle.write(header + "\n")
        for lemma, pos, gloss, translations, synonyms in rows:
            handle.write(f"{lemma}\t{pos}\t{gloss}\t{translations}\t{synonyms}\n")


def open_text(path: str):
    if path == "-":
        return sys.stdin
    with open(path, "rb") as probe:
        magic = probe.read(2)
    # Sniff gzip magic so an upper-case .GZ (or a mislabelled file) still decompresses.
    if magic == b"\x1f\x8b":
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
    args = parse_args(argv if argv is not None else sys.argv[1:])
    learn_code = header_field(language_code(args.learn_code))
    target_code = header_field(language_code(args.target_code))
    if not learn_code or not target_code:
        print("--learn-code and --target-code must name non-empty languages", file=sys.stderr)
        return 2
    learn_name = header_field(args.learn_language) or language_name(learn_code)
    target_name = header_field(args.target_language) or language_name(target_code)
    name = header_field(args.name) or f"Wiktionary {learn_name} → {target_name}"

    try:
        handle = open_text(args.input)
    except OSError as exc:
        print(f"could not open input: {exc}", file=sys.stderr)
        return 1

    stats = {"bad_json": 0, "not_object": 0}

    def entries():
        for line in handle:
            line = line.strip()
            if not line:
                continue
            try:
                value = json.loads(line)
            except json.JSONDecodeError:
                stats["bad_json"] += 1
                continue
            if not isinstance(value, dict):
                stats["not_object"] += 1
                continue
            yield value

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
    except (OSError, EOFError, gzip.BadGzipFile) as exc:
        print(f"could not read input (corrupt or truncated gzip/JSONL?): {exc}", file=sys.stderr)
        return 1
    finally:
        if args.input != "-":
            handle.close()

    if stats["bad_json"] or stats["not_object"]:
        print(
            f"warning: skipped {stats['bad_json']} invalid JSON line(s), {stats['not_object']} non-object line(s)",
            file=sys.stderr,
        )
    if not rows:
        print("error: no usable entries found (wrong language, empty input, or not a JSONL dump)", file=sys.stderr)
        return 1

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
