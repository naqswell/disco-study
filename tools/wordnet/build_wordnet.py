#!/usr/bin/env python3
"""Build a compact lemma -> senses table from the WordNet 3.1 database files.

Input: the `dict` directory of WordNet 3.1 (data.noun, data.verb, data.adj, data.adv),
e.g. from https://wordnetcode.princeton.edu/wn3.1.dict.tar.gz (WordNet license).

Output: a TSV file, one sense per line:
    lemma<TAB>pos<TAB>gloss<TAB>synonyms
where pos is one of n, v, a, r and synonyms are comma-separated other words of the synset.
Morphological exception rows (irregular plurals, verbs, comparatives) use pos `x`:
    form<TAB>x<TAB>base1, base2<TAB>

Usage: python3 build_wordnet.py <wordnet dict dir> <output.tsv>
"""
import sys
from pathlib import Path

FILES = [("data.noun", "n"), ("data.verb", "v"), ("data.adj", "a"), ("data.adv", "r")]
EXCEPTION_FILES = ["noun.exc", "verb.exc", "adj.exc", "adv.exc"]


def parse_exceptions(path: Path):
    """Morphological exceptions: lines of 'inflected base [base ...]', e.g. 'children child'."""
    rows = []
    with path.open("r", encoding="latin-1") as handle:
        for line in handle:
            parts = line.split()
            if len(parts) >= 2:
                form = parts[0].lower()
                lemmas = sorted(set(p.lower() for p in parts[1:]))
                rows.append((form, "x", ", ".join(lemmas), ""))
    return rows


def parse_line(line: str, pos: str):
    body, sep, gloss = line.partition(" | ")
    if not sep:
        return None
    fields = body.split(" ")
    # offset lex_filenum ss_type w_cnt word lex_id [word lex_id ...] ...
    w_cnt = int(fields[3], 16)
    words = []
    idx = 4
    for _ in range(w_cnt):
        word = fields[idx].replace("_", " ")
        words.append(word)
        idx += 2
    if not words:
        return None
    gloss = gloss.strip()
    return words, pos, gloss


def main():
    if len(sys.argv) != 3:
        print(__doc__)
        return 1
    src = Path(sys.argv[1])
    out_path = Path(sys.argv[2])

    rows = []
    for filename, pos in FILES:
        path = src / filename
        if not path.exists():
            print(f"missing {path}", file=sys.stderr)
            return 1
        with path.open("r", encoding="latin-1") as handle:
            for line in handle:
                if line.startswith("  ") or not line.strip():
                    continue  # license header
                parsed = parse_line(line.rstrip("\n"), pos)
                if not parsed:
                    continue
                words, pos_code, gloss = parsed
                for word in words:
                    lemma = word.lower()
                    synonyms = ", ".join(w.lower() for w in words if w.lower() != lemma)
                    rows.append((lemma, pos_code, gloss, synonyms))

    # Exception rows use pos 'x': form<TAB>x<TAB>lemma1, lemma2<TAB>
    for filename in EXCEPTION_FILES:
        path = src / filename
        if path.exists():
            rows.extend(parse_exceptions(path))

    rows.sort(key=lambda r: (r[0], "nvarx".index(r[1])))
    out_path.parent.mkdir(parents=True, exist_ok=True)
    with out_path.open("w", encoding="utf-8", newline="\n") as handle:
        for lemma, pos, gloss, synonyms in rows:
            handle.write(f"{lemma}\t{pos}\t{gloss}\t{synonyms}\n")
    lemmas = len({r[0] for r in rows})
    print(f"wrote {len(rows)} senses for {lemmas} lemmas -> {out_path} ({out_path.stat().st_size / 1e6:.1f} MB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
