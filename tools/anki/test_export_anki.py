#!/usr/bin/env python3
"""Unit tests for tools/anki/export_anki.py (stdlib only).

Run: python3 -m unittest discover -s tools/anki -p "test_*.py"
Expected strings mirror tests/DiscoStudy.Core.Tests/SaveAnkiTests.cs so the C# and
Python exporters stay in sync.
"""

import json
import os
import sqlite3
import sys
import tempfile
import unittest
import zipfile
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import export_anki as ex  # noqa: E402


def word(**overrides):
    base = {
        "id": 1,
        "word": "squalor",
        "lemma": "squalor",
        "line": "The squalor here is unusual.",
        "speaker": "Kim Kitsuragi",
        "entryKey": "12:34",
        "gloss": "(noun) a state of extreme poverty",
        "meaning": "нищета",
        "rephrase": "This place is very poor.",
        "translation": "Здесь царит нищета.",
        "language": "Russian",
        "savedAtUtc": "2026-12-28T12:00:00Z",
        "status": "learning",
    }
    base.update(overrides)
    return base


class ClozeTests(unittest.TestCase):
    def test_wraps_first_whole_word_and_escapes_html(self):
        cloze = ex.cloze_sentence("\"Don't stop,\" Kim said. The stop was brief.", "stop")
        self.assertEqual("&quot;Don&#x27;t {{c1::stop}},&quot; Kim said. The stop was brief.", cloze)
        self.assertEqual(1, cloze.count("{{c1::"))

    def test_does_not_match_inside_a_longer_word_and_ignores_case(self):
        self.assertEqual("The runner will {{c1::run}} fast.", ex.cloze_sentence("The runner will run fast.", "run"))
        self.assertEqual("{{c1::squalor}} everywhere.", ex.cloze_sentence("squalor everywhere.", "Squalor"))
        self.assertEqual("A {{c1::well-known}} fact.", ex.cloze_sentence("A well-known fact.", "well-known"))

    def test_indices_stay_aligned_after_characters_whose_lowercase_expands(self):
        self.assertEqual("İstanbul is {{c1::big}}.", ex.cloze_sentence("İstanbul is big.", "big"))
        self.assertEqual("İİİ {{c1::stop}} here my friend", ex.cloze_sentence("İİİ stop here my friend", "stop"))
        self.assertEqual("Привет {{c1::мир}}.", ex.cloze_sentence("Привет мир.", "МИР"))

    def test_boundaries_follow_letter_or_decimal_digit_like_csharp(self):
        self.assertEqual("The {{c1::x}}² term and x2 term.", ex.cloze_sentence("The x² term and x2 term.", "x"))

    def test_falls_back_to_an_appended_cloze_when_the_word_is_missing(self):
        cloze = ex.cloze_sentence("Nothing here.", "ghost")
        self.assertEqual("Nothing here. — {{c1::ghost}}", cloze)
        self.assertEqual(1, cloze.count("{{c1::"))


class FrontBackTagsTests(unittest.TestCase):
    def test_front_has_speaker_and_one_cloze(self):
        front = ex.build_front(word())
        self.assertIn('<div class="speaker">Kim Kitsuragi</div>', front)
        self.assertIn('<div class="line">The {{c1::squalor}} here is unusual.</div>', front)
        self.assertEqual(1, front.count("{{c1::"))

    def test_back_prefers_meaning_and_orders_sections(self):
        back = ex.build_back(word())
        self.assertTrue(back.startswith('<div class="meaning">нищета</div>'))
        self.assertNotIn("extreme poverty", back)
        self.assertIn('<div class="label">Plain English</div><div class="rephrase">This place is very poor.</div>', back)
        self.assertIn('<div class="label">Translation · Russian</div><div class="translation">Здесь царит нищета.</div>', back)
        self.assertLess(back.index("нищета"), back.index("Plain English"))
        self.assertLess(back.index("Plain English"), back.index("Translation · Russian"))

    def test_back_uses_the_gloss_when_no_meaning_was_saved(self):
        back = ex.build_back(word(meaning="", rephrase="", translation=""))
        self.assertEqual('<div class="meaning">(noun) a state of extreme poverty</div>', back)
        self.assertNotIn("Plain English", back)

    def test_back_escapes_html_keeps_line_breaks_and_handles_empty(self):
        back = ex.build_back(word(meaning="<b>bold</b>\nsecond line", rephrase="", translation=""))
        self.assertEqual('<div class="meaning">&lt;b&gt;bold&lt;/b&gt;<br>second line</div>', back)
        empty = ex.build_back(word(gloss="", meaning="", rephrase="", translation=""))
        self.assertIn("No meaning was saved", empty)

    def test_labels_and_speaker_are_escaped_and_tags_slug_the_language(self):
        self.assertIn("A&amp;B &lt;i&gt;</div>", ex.build_front(word(speaker="A&B <i>")))
        self.assertEqual("disco-study lang::russian", ex.build_tags(word()))
        self.assertEqual("disco-study lang::brazilian-portuguese", ex.build_tags(word(language="Brazilian Portuguese")))
        self.assertEqual("disco-study", ex.build_tags(word(language="  ")))
        back = ex.build_back(word(translation="<x>", language="Klingon <y>"))
        self.assertIn('<div class="label">Translation · Klingon &lt;y&gt;</div>', back)
        self.assertIn('<div class="translation">&lt;x&gt;</div>', back)


class NotesTests(unittest.TestCase):
    def test_every_saved_row_is_exported_deduped_on_word_and_line_with_one_cloze_each(self):
        rows = [
            word(),
            word(word="SQUALOR"),  # duplicate
            word(word="unusual", gloss="(adj) not common", meaning="", rephrase="", translation=""),
            word(word="legacy_tray_word", entryKey="12:35", line="A tray word here.", status="tray"),
            word(word="legacy_dropped_word", entryKey="12:36", line="A dropped word here.", status="dropped"),
            word(word="elsewhere", entryKey="13:1", line="Squalor elsewhere."),
        ]
        notes = ex.build_notes(rows)
        self.assertEqual(5, len(notes))
        self.assertEqual(1, len([n for n in notes if n["word"].lower() == "squalor"]))
        # Old files may carry learning/tray/other statuses from earlier builds: everything saved is exported.
        self.assertIn("legacy_tray_word", [n["word"] for n in notes])
        self.assertIn("legacy_dropped_word", [n["word"] for n in notes])
        self.assertTrue(all(n["front"].count("{{c1::") == 1 for n in notes))
        self.assertEqual("disco-study lang::russian", notes[0]["tags"])
        self.assertEqual("12:34", notes[0]["entryKey"])

    def test_non_string_fields_are_treated_as_empty_and_skipped(self):
        rows = [
            {"word": 5, "line": "five", "entryKey": "1:1", "status": "learning"},
            {"word": "ok", "line": 7, "entryKey": "1:2", "status": "learning"},
            "not a dict",
            None,
        ]
        self.assertEqual([], ex.build_notes(rows))

    def test_normalize_word_is_length_preserving_simple_lowercase(self):
        self.assertEqual("squalor", ex.normalize_word("  SQUALOR "))
        self.assertEqual("istanbul", ex.normalize_word("Istanbul"))
        self.assertEqual("İstanbul", ex.normalize_word("İstanbul"))
        self.assertEqual("café", ex.normalize_word("CAFÉ"))
        notes = ex.build_notes([
            word(word="İstanbul", entryKey="1:1", line="İstanbul is big."),
            word(word="istanbul", entryKey="1:1", line="İstanbul is big."),
        ])
        self.assertEqual(2, len(notes))  # same rule as C#: İ does not fold onto i


class ApkgTests(unittest.TestCase):
    def test_apkg_has_cloze_note_type_deck_and_cards(self):
        notes = ex.build_notes([word()])
        with tempfile.TemporaryDirectory() as folder:
            apkg = os.path.join(folder, "disco-study.apkg")
            csv_path = os.path.join(folder, "disco-study.csv")
            ex.write_apkg(apkg, notes)
            ex.write_csv(csv_path, notes)

            with zipfile.ZipFile(apkg) as archive:
                self.assertEqual(["collection.anki2", "media"], sorted(archive.namelist()))
                self.assertEqual("{}", archive.read("media").decode("utf-8"))
                db_path = os.path.join(folder, "collection.anki2")
                with open(db_path, "wb") as handle:
                    handle.write(archive.read("collection.anki2"))

            db = sqlite3.connect(db_path)
            try:
                self.assertEqual(11, db.execute("select ver from col").fetchone()[0])
                self.assertEqual(1, db.execute("select count(*) from notes").fetchone()[0])
                self.assertEqual(1, db.execute("select count(*) from cards").fetchone()[0])
                flds = db.execute("select flds from notes").fetchone()[0]
                front, back = flds.split("\x1f")
                self.assertEqual(notes[0]["front"], front)
                self.assertEqual(notes[0]["back"], back)
                self.assertEqual(1, front.count("{{c1::"))
                models = json.loads(db.execute("select models from col").fetchone()[0])
                decks = json.loads(db.execute("select decks from col").fetchone()[0])
                model = models[str(ex.MODEL_ID)]
                self.assertEqual(ex.MODEL_NAME, model["name"])
                self.assertEqual(1, model["type"])  # cloze
                self.assertEqual(["Text", "Back Extra"], [f["name"] for f in model["flds"]])
                self.assertEqual("{{cloze:Text}}", model["tmpls"][0]["qfmt"])
                self.assertIn(ex.DECK_NAME, [d["name"] for d in decks.values()])
                self.assertEqual(ex.DECK_ID, db.execute("select did from cards").fetchone()[0])
            finally:
                db.close()

            with open(csv_path, "r", encoding="utf-8", newline="") as handle:
                lines = handle.read().splitlines()
            self.assertEqual("#columns:Text,Back Extra,Tags", lines[0])
            self.assertEqual(2, len(lines))


class CliTests(unittest.TestCase):
    def tearDown(self):
        ex.DECK_NAME = "Disco Study"

    def run_main(self, argv):
        from io import StringIO
        from contextlib import redirect_stderr, redirect_stdout
        out, err = StringIO(), StringIO()
        with redirect_stdout(out), redirect_stderr(err):
            code = ex.main(argv)
        return code, out.getvalue(), err.getvalue()

    def test_exports_words_json_and_reports_bad_input(self):
        with tempfile.TemporaryDirectory() as folder:
            words_path = os.path.join(folder, "words.json")
            with open(words_path, "w", encoding="utf-8") as handle:
                json.dump({"version": 1, "words": [word()]}, handle)
            out_dir = os.path.join(folder, "out")

            code, out, _ = self.run_main([words_path, "--out", out_dir, "--deck", "My Deck"])
            self.assertEqual(0, code)
            self.assertIn("Exported 1 note(s)", out)
            self.assertTrue(os.path.exists(os.path.join(out_dir, "disco-study.apkg")))
            self.assertTrue(os.path.exists(os.path.join(out_dir, "disco-study.csv")))

            self.assertEqual(1, self.run_main([words_path, "--out", out_dir, "--deck", "  "])[0])
            self.assertEqual(1, self.run_main([os.path.join(folder, "missing.json")])[0])

            with mock.patch.dict(os.environ, {"DISCO_WORDS": os.path.join(folder, "missing.json")}):
                self.assertEqual(1, self.run_main([])[0])

            bad = os.path.join(folder, "bad.json")
            with open(bad, "w", encoding="utf-8") as handle:
                handle.write("{ not json")
            code, _, err = self.run_main([bad])
            self.assertEqual(1, code)
            self.assertIn("Could not read", err)

            wrong_shape = os.path.join(folder, "wrong.json")
            with open(wrong_shape, "w", encoding="utf-8") as handle:
                json.dump({"words": {"a": 1}}, handle)
            self.assertEqual(1, self.run_main([wrong_shape])[0])

            legacy = os.path.join(folder, "legacy.json")
            with open(legacy, "w", encoding="utf-8") as handle:
                json.dump({"words": [word(status="tray")]}, handle)
            self.assertEqual(0, self.run_main([legacy, "--out", out_dir])[0])

            empty = os.path.join(folder, "empty.json")
            with open(empty, "w", encoding="utf-8") as handle:
                json.dump({"words": []}, handle)
            self.assertEqual(1, self.run_main([empty])[0])


if __name__ == "__main__":
    unittest.main()
