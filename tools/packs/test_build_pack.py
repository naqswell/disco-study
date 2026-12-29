import gzip
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
SPEC = importlib.util.spec_from_file_location("build_pack", HERE / "build_pack.py")
build_pack = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(build_pack)


class BuildPackTests(unittest.TestCase):
    def entries(self):
        return [
            {
                "word": "Apple",
                "lang_code": "en",
                "pos": "noun",
                "forms": [{"form": "apples", "tags": ["plural"]}, {"form": "Apple"}],
                "senses": [
                    {
                        "glosses": ["A round fruit with red or green skin."],
                        "translations": [
                            {"lang": "Russian", "code": "ru", "word": "яблоко"},
                            {"lang": "German", "code": "de", "word": "Apfel"},
                        ],
                        "synonyms": [{"word": "pome"}],
                    },
                    {"glosses": ["The tree that bears apples."], "translations": [{"lang": "Russian", "code": "ru", "word": "яблоня"}]},
                ],
            },
            {
                "word": "run",
                "lang_code": "en",
                "pos": "v",
                "senses": [{"glosses": ["To move quickly on foot."]}],
                "translations": [{"lang": "Russian", "code": "ru", "word": "бежать"}],
            },
            {"word": "fremd", "lang_code": "de", "pos": "adj", "senses": [{"glosses": ["not native"]}]},
            {"word": "", "lang_code": "en", "pos": "noun", "senses": [{"glosses": ["empty"]}]},
        ]

    def test_rows_keep_target_translations_glosses_and_synonyms(self):
        rows = build_pack.build_rows(self.entries(), "en", "English", "ru", "Russian")
        by_lemma = {(row[0], row[1]): row for row in rows}
        self.assertEqual(set(by_lemma), {("apple", "noun"), ("apples", "x"), ("run", "verb")})
        apple = by_lemma[("apple", "noun")]
        self.assertIn("A round fruit", apple[2])
        self.assertIn("The tree", apple[2])
        self.assertEqual(apple[3], "яблоко|яблоня")
        self.assertNotIn("Apfel", apple[3])
        self.assertEqual(apple[4], "pome")
        # Inflected forms point back to their lemma via exception rows.
        self.assertEqual(by_lemma[("apples", "x")][2], "apple")
        # Top-level translations are kept when senses have none.
        self.assertEqual(by_lemma[("run", "verb")][3], "бежать")

    def test_caps_are_enforced(self):
        entries = [
            {
                "word": "many",
                "lang_code": "en",
                "pos": "noun",
                "senses": [{"glosses": [f"gloss {i}"], "translations": [{"code": "ru", "word": f"t{i}"}]} for i in range(10)],
            }
        ]
        rows = build_pack.build_rows(entries, "en", "English", "ru", "Russian", max_senses=2, max_translations=3, max_gloss_chars=100)
        self.assertEqual(len(rows), 1)
        self.assertEqual(rows[0][3], "t0|t1|t2")
        self.assertIn("gloss 0 ; gloss 1", rows[0][2])
        self.assertNotIn("gloss 2", rows[0][2])

    def test_main_writes_parseable_tsv_and_gzip(self):
        with tempfile.TemporaryDirectory() as tmp:
            src = Path(tmp) / "kaikki.jsonl"
            with src.open("w", encoding="utf-8") as handle:
                for entry in self.entries():
                    handle.write(json.dumps(entry, ensure_ascii=False) + "\n")
                handle.write("not json\n")
            out = Path(tmp) / "en-ru.tsv"
            rc = build_pack.main([str(src), str(out), "--target-code", "ru"])
            self.assertEqual(rc, 0)
            lines = out.read_text(encoding="utf-8").splitlines()
            self.assertTrue(lines[0].startswith("#discostudy-language-pack\t1\t"))
            self.assertIn("learn=en", lines[0])
            self.assertIn("learnName=English", lines[0])
            self.assertIn("target=ru", lines[0])
            self.assertIn("targetName=Russian", lines[0])
            self.assertIn("license=CC BY-SA 4.0", lines[0])
            data = [line.split("\t") for line in lines[1:]]
            self.assertEqual(len(data), 3)
            self.assertEqual(data[0][0], "apple")
            self.assertEqual(data[0][1], "noun")
            self.assertEqual(data[0][3], "яблоко|яблоня")
            self.assertEqual(data[1][0], "apples")
            self.assertEqual(data[1][1], "x")
            self.assertEqual(data[1][2], "apple")

            gz_out = Path(tmp) / "en-ru.tsv.gz"
            self.assertEqual(build_pack.main([str(src), str(gz_out), "--target-code", "ru"]), 0)
            with gzip.open(gz_out, "rt", encoding="utf-8") as handle:
                gz_lines = handle.read().splitlines()
            self.assertEqual(gz_lines, lines)

    def test_uppercase_gz_extension_is_really_gzipped_and_round_trips(self):
        with tempfile.TemporaryDirectory() as tmp:
            src = Path(tmp) / "kaikki.jsonl"
            with src.open("w", encoding="utf-8") as handle:
                for entry in self.entries():
                    handle.write(json.dumps(entry, ensure_ascii=False) + "\n")
            out = Path(tmp) / "en-ru.TSV.GZ"
            self.assertEqual(build_pack.main([str(src), str(out), "--target-code", "ru"]), 0)
            self.assertEqual(out.read_bytes()[:2], b"\x1f\x8b")
            with gzip.open(out, "rt", encoding="utf-8") as handle:
                self.assertIn("apple\tnoun\t", handle.read())

            # Reading an upper-case .GZ input works via gzip magic sniffing.
            gz_input = Path(tmp) / "kaikki.JSONL.GZ"
            with gzip.open(gz_input, "wt", encoding="utf-8") as handle:
                for entry in self.entries():
                    handle.write(json.dumps(entry, ensure_ascii=False) + "\n")
            out2 = Path(tmp) / "en-ru-2.tsv"
            self.assertEqual(build_pack.main([str(gz_input), str(out2), "--target-code", "ru"]), 0)
            self.assertIn("apple\tnoun\t", out2.read_text(encoding="utf-8"))

    def test_rejects_empty_language_codes_and_sanitizes_header_values(self):
        with tempfile.TemporaryDirectory() as tmp:
            src = Path(tmp) / "kaikki.jsonl"
            with src.open("w", encoding="utf-8") as handle:
                handle.write(json.dumps(self.entries()[0], ensure_ascii=False) + "\n")
            out = Path(tmp) / "out.tsv"
            self.assertEqual(build_pack.main([str(src), str(out), "--target-code", ""]), 2)
            self.assertEqual(build_pack.main([str(src), str(out), "--target-code", "ru", "--name", "Bad\tName"]), 0)
            header = out.read_text(encoding="utf-8").splitlines()[0]
            self.assertIn("name=Bad Name", header)
            self.assertNotIn("Bad\tName", header)
            self.assertEqual(len(header.split("\t")), 10)

    def test_empty_or_corrupt_input_fails_instead_of_writing_an_empty_pack(self):
        with tempfile.TemporaryDirectory() as tmp:
            empty = Path(tmp) / "empty.jsonl"
            empty.write_text("", encoding="utf-8")
            out = Path(tmp) / "out.tsv"
            self.assertEqual(build_pack.main([str(empty), str(out)]), 1)
            self.assertFalse(out.exists())

            bad_gz = Path(tmp) / "bad.jsonl.gz"
            bad_gz.write_bytes(b"\x1f\x8bnot really gzip")
            self.assertEqual(build_pack.main([str(bad_gz), str(out)]), 1)
            self.assertFalse(out.exists())

    def test_committed_fixture_matches_builder_output(self):
        fixtures = HERE.parents[1] / "tests" / "fixtures"
        source = fixtures / "sample-kaikki.jsonl"
        expected = fixtures / "sample-en-ru.tsv"
        with tempfile.TemporaryDirectory() as tmp:
            out = Path(tmp) / "sample-en-ru.tsv"
            self.assertEqual(
                build_pack.main([str(source), str(out), "--learn-code", "en", "--target-code", "ru", "--name", "Fixture English → Russian"]),
                0,
            )
            self.assertEqual(out.read_text(encoding="utf-8"), expected.read_text(encoding="utf-8"))

    def test_unicode_and_form_folding_match_the_plugin(self):
        self.assertEqual(build_pack.fold_lemma("İstanbul"), "istanbul")
        self.assertEqual(build_pack.fold_lemma("ΛΌΓΟΣ"), "λόγοσ")
        self.assertEqual(build_pack.fold_lemma("λόγος"), "λόγοσ")
        self.assertEqual(build_pack.fold_lemma("etc."), "etc")
        rows = build_pack.build_rows(
            [
                {
                    "word": "İstanbul",
                    "lang_code": "tr",
                    "pos": "noun",
                    "senses": [{"glosses": ["city"]}],
                    "forms": [{"form": "İstanbul'da"}],
                }
            ],
            "tr",
            "Turkish",
            "ru",
            "Russian",
        )
        by_key = {(row[0], row[1]): row for row in rows}
        self.assertIn(("istanbul", "noun"), by_key)
        self.assertEqual(by_key[("istanbul'da", "x")][2], "istanbul")


if __name__ == "__main__":
    unittest.main()
