using System;
using System.Collections.Generic;
using System.IO;

namespace DiscoStudy.Core
{
    /// <summary>
    /// One dictionary sense of a word: part of speech, gloss, synonyms and optional translations
    /// into the target language (language packs and the free web dictionary fill Translations;
    /// WordNet leaves it empty).
    /// </summary>
    public sealed class WordNetSense
    {
        public WordNetSense(
            string partOfSpeech,
            string gloss,
            IReadOnlyList<string> synonyms,
            IReadOnlyList<string>? translations = null)
        {
            PartOfSpeech = partOfSpeech ?? string.Empty;
            Gloss = gloss ?? string.Empty;
            Synonyms = synonyms ?? Array.Empty<string>();
            Translations = translations ?? Array.Empty<string>();
        }

        /// <summary>"noun", "verb", "adjective" or "adverb" (other part-of-speech names are kept).</summary>
        public string PartOfSpeech { get; }

        public string Gloss { get; }

        public IReadOnlyList<string> Synonyms { get; }

        /// <summary>Translations of the word into the target language (empty for WordNet).</summary>
        public IReadOnlyList<string> Translations { get; }
    }

    /// <summary>
    /// In-memory WordNet dictionary built by tools/wordnet/build_wordnet.py from the WordNet 3.1
    /// database. TSV rows: lemma, pos (n|v|a|r, or x for a morphological exception),
    /// gloss, synonyms.
    /// </summary>
    public sealed class WordNetDictionary
    {
        private static readonly char[] SynonymSeparators = { ',' };

        private readonly Dictionary<string, List<WordNetSense>> _senses;
        private readonly Dictionary<string, string[]> _exceptions;

        private WordNetDictionary(Dictionary<string, List<WordNetSense>> senses, Dictionary<string, string[]> exceptions)
        {
            _senses = senses;
            _exceptions = exceptions;
        }

        public int SenseCount
        {
            get
            {
                var total = 0;
                foreach (var list in _senses.Values)
                {
                    total += list.Count;
                }

                return total;
            }
        }

        public int LemmaCount => _senses.Count;

        public static WordNetDictionary LoadFile(string path)
        {
            using var reader = new StreamReader(path);
            return Load(reader);
        }

        public static WordNetDictionary Load(TextReader reader)
        {
            if (reader == null)
            {
                throw new ArgumentNullException(nameof(reader));
            }

            var senses = new Dictionary<string, List<WordNetSense>>(StringComparer.Ordinal);
            var exceptions = new Dictionary<string, string[]>(StringComparer.Ordinal);

            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0)
                {
                    continue;
                }

                var parts = line.Split('\t');
                if (parts.Length < 4)
                {
                    continue;
                }

                var lemma = parts[0];
                var pos = parts[1];
                if (pos == "x")
                {
                    var lemmas = parts[2].Split(SynonymSeparators, StringSplitOptions.RemoveEmptyEntries);
                    for (var i = 0; i < lemmas.Length; i++)
                    {
                        lemmas[i] = lemmas[i].Trim();
                    }

                    exceptions[lemma] = lemmas;
                    continue;
                }

                IReadOnlyList<string> synonyms = parts[3].Length == 0
                    ? Array.Empty<string>()
                    : TrimAll(parts[3].Split(SynonymSeparators, StringSplitOptions.RemoveEmptyEntries));

                if (!senses.TryGetValue(lemma, out var list))
                {
                    list = new List<WordNetSense>();
                    senses[lemma] = list;
                }

                list.Add(new WordNetSense(PosName(pos), parts[2], synonyms));
            }

            return new WordNetDictionary(senses, exceptions);
        }

        /// <summary>Exact lookup of an already-lowercased lemma.</summary>
        public IReadOnlyList<WordNetSense> Lookup(string lemma)
        {
            if (string.IsNullOrEmpty(lemma))
            {
                return Array.Empty<WordNetSense>();
            }

            return _senses.TryGetValue(lemma, out var list) ? list : (IReadOnlyList<WordNetSense>)Array.Empty<WordNetSense>();
        }

        /// <summary>
        /// Lookup with word-form handling: exact lemma, contractions/plurals/past/ing via
        /// WordForms candidates and WordNet exception lists (children -> child, went -> go).
        /// </summary>
        public IReadOnlyList<WordNetSense> Find(string word)
        {
            foreach (var candidate in ExpandCandidates(word))
            {
                var found = Lookup(candidate);
                if (found.Count > 0)
                {
                    return found;
                }
            }

            return Array.Empty<WordNetSense>();
        }

        /// <summary>Ordered distinct lemmas to try for a raw word token.</summary>
        public IReadOnlyList<string> ExpandCandidates(string word)
        {
            var ordered = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in WordForms.Candidates(word))
            {
                if (seen.Add(candidate))
                {
                    ordered.Add(candidate);
                }

                if (_exceptions.TryGetValue(candidate, out var lemmas))
                {
                    foreach (var lemma in lemmas)
                    {
                        if (seen.Add(lemma))
                        {
                            ordered.Add(lemma);
                        }
                    }
                }
            }

            return ordered;
        }

        private static string[] TrimAll(string[] values)
        {
            var result = new string[values.Length];
            for (var i = 0; i < values.Length; i++)
            {
                result[i] = values[i].Trim();
            }

            return result;
        }

        private static string PosName(string code) => code switch
        {
            "n" => "noun",
            "v" => "verb",
            "a" => "adjective",
            "r" => "adverb",
            _ => code,
        };
    }
}
