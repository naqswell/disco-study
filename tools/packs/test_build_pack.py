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


if __name__ == "__main__":
    unittest.main()
