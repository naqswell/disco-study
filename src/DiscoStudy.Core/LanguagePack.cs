using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DiscoStudy.Core
{
    /// <summary>Header metadata of one installed language pack (from tools/packs/build_pack.py).</summary>
    public sealed class LanguagePackInfo
    {
        public LanguagePackInfo(
            int formatVersion,
            string learnCode,
            string learnLanguage,
            string targetCode,
            string targetLanguage,
            string name,
            string source,
            string license,
            string attribution)
        {
            FormatVersion = formatVersion;
            LearnCode = learnCode ?? string.Empty;
            LearnLanguage = learnLanguage ?? string.Empty;
            TargetCode = targetCode ?? string.Empty;
            TargetLanguage = targetLanguage ?? string.Empty;
            Name = name ?? string.Empty;
            Source = source ?? string.Empty;
            License = license ?? string.Empty;
            Attribution = attribution ?? string.Empty;
        }

        public int FormatVersion { get; }

        public string LearnCode { get; }

        public string LearnLanguage { get; }

        public string TargetCode { get; }

        public string TargetLanguage { get; }

        public string Name { get; }

        public string Source { get; }

        public string License { get; }

        public string Attribution { get; }
    }

    /// <summary>
    /// One offline Wiktionary/Kaikki-derived language pack for a (learn language, target language)
    /// pair. Text format (UTF-8, plain or gzip):
    /// <code>
    /// #discostudy-language-pack&lt;TAB&gt;1&lt;TAB&gt;learn=en&lt;TAB&gt;learnName=English&lt;TAB&gt;target=ru&lt;TAB&gt;targetName=Russian&lt;TAB&gt;name=...&lt;TAB&gt;source=...&lt;TAB&gt;license=...&lt;TAB&gt;attribution=...
    /// lemma&lt;TAB&gt;pos&lt;TAB&gt;gloss&lt;TAB&gt;translations&lt;TAB&gt;synonyms
    /// </code>
    /// translations and synonyms are <c>|</c>-separated. No native database library is needed, so
    /// packs load in the IL2CPP plugin on macOS and Windows.
    /// </summary>
    public sealed class LanguagePack
    {
        public const string HeaderPrefix = "#discostudy-language-pack";
        public const int CurrentFormatVersion = 1;

        private static readonly char[] ValueSeparators = { '|' };

        private readonly Dictionary<string, List<WordNetSense>> _senses;
        private readonly Dictionary<string, string[]> _exceptions;

        private LanguagePack(LanguagePackInfo info, Dictionary<string, List<WordNetSense>> senses, Dictionary<string, string[]> exceptions)
        {
            Info = info;
            _senses = senses;
            _exceptions = exceptions;
        }

        public LanguagePackInfo Info { get; }

        public int LemmaCount => _senses.Count;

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

        /// <summary>True when this pack is for the requested language pair (names or codes).</summary>
        public bool Matches(string? learnLanguage, string? targetLanguage)
        {
            return MatchesLanguage(Info.LearnCode, Info.LearnLanguage, learnLanguage) &&
                   MatchesLanguage(Info.TargetCode, Info.TargetLanguage, targetLanguage);
        }

        private static bool MatchesLanguage(string code, string name, string? requested)
        {
            var wanted = (requested ?? string.Empty).Trim();
            if (wanted.Length == 0)
            {
                return false;
            }

            return string.Equals(code, wanted, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(LanguageCodes.Code(code), LanguageCodes.Code(wanted), StringComparison.OrdinalIgnoreCase);
        }

        public static LanguagePack LoadFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                using var file = File.OpenRead(path);
                using var gzip = new GZipStream(file, CompressionMode.Decompress);
                using var reader = new StreamReader(gzip, Encoding.UTF8, true);
                return Load(reader);
            }

            using (var reader = new StreamReader(path, Encoding.UTF8, true))
            {
                return Load(reader);
            }
        }

        public static LanguagePack Load(TextReader reader)
        {
            if (reader == null)
            {
                throw new ArgumentNullException(nameof(reader));
            }

            LanguagePackInfo? info = null;
            var senses = new Dictionary<string, List<WordNetSense>>(StringComparer.Ordinal);
            var exceptions = new Dictionary<string, string[]>(StringComparer.Ordinal);
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);

            string? line;
            var lineNumber = 0;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (line.Length == 0)
                {
                    continue;
                }

                if (line[0] == '#')
                {
                    if (info == null &&
                        (line == HeaderPrefix || line.StartsWith(HeaderPrefix + "\t", StringComparison.Ordinal)))
                    {
                        info = ParseHeader(line, lineNumber);
                    }

                    continue;
                }

                if (info == null)
                {
                    throw new FormatException("Language pack is missing its " + HeaderPrefix + " header (line " + lineNumber + ").");
                }

                var parts = line.Split('\t');
                if (parts.Length < 3)
                {
                    continue;
                }

                var lemma = NormalizeLemma(parts[0]);
                if (lemma.Length == 0)
                {
                    continue;
                }

                var rawPos = parts[1].Trim().ToLowerInvariant();
                if (rawPos == "x")
                {
                    // Inflected-form row: form<TAB>x<TAB>base1|base2. Bases are folded the same
                    // way as lemmas so a base with punctuation (etc. -> etc) still matches.
                    var rawBases = parts.Length > 2 ? SplitValues(parts[2]) : Array.Empty<string>();
                    var bases = new List<string>();
                    foreach (var rawBase in rawBases)
                    {
                        var folded = NormalizeLemma(rawBase);
                        if (folded.Length > 0 && !bases.Contains(folded))
                        {
                            bases.Add(folded);
                        }
                    }

                    if (bases.Count > 0)
                    {
                        exceptions[lemma] = bases.ToArray();
                    }

                    continue;
                }

                var pos = PartsOfSpeech.Normalize(rawPos);
                var gloss = parts.Length > 2 ? CleanField(parts[2]) : string.Empty;
                var translations = parts.Length > 3 ? SplitValues(parts[3]) : Array.Empty<string>();
                var synonyms = parts.Length > 4 ? SplitValues(parts[4]) : Array.Empty<string>();
                if (gloss.Length == 0 && translations.Count == 0)
                {
                    continue;
                }

                // Pack rows may repeat a lemma across parts of speech or files; collapse identical
                // senses, keeping the union of their synonyms.
                var senseKey = lemma + "\t" + pos + "\t" + gloss + "\t" + string.Join("|", translations);
                if (seen.TryGetValue(senseKey, out var existingIndex) &&
                    senses.TryGetValue(lemma, out var existingList) &&
                    existingIndex >= 0 && existingIndex < existingList.Count)
                {
                    var existing = existingList[existingIndex];
                    var merged = MergeValues(existing.Synonyms, synonyms);
                    if (merged.Count != existing.Synonyms.Count)
                    {
                        existingList[existingIndex] = new WordNetSense(existing.PartOfSpeech, existing.Gloss, merged, existing.Translations);
                    }

                    continue;
                }

                if (!senses.TryGetValue(lemma, out var list))
                {
                    list = new List<WordNetSense>();
                    senses[lemma] = list;
                }

                seen[senseKey] = list.Count;
                list.Add(new WordNetSense(pos, gloss, synonyms, translations));
            }

            if (info == null)
            {
                throw new FormatException("Language pack is missing its " + HeaderPrefix + " header.");
            }

            return new LanguagePack(info, senses, exceptions);
        }

        private static LanguagePackInfo ParseHeader(string line, int lineNumber)
        {
            var parts = line.Split('\t');
            if (parts.Length < 2 || !int.TryParse(parts[1], out var version))
            {
                throw new FormatException("Language pack header has no format version (line " + lineNumber + ").");
            }

            if (version < 1 || version > CurrentFormatVersion)
            {
                throw new FormatException("Language pack format version " + version + " is not supported (expected 1.." + CurrentFormatVersion + ").");
            }

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 2; i < parts.Length; i++)
            {
                var separator = parts[i].IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                var key = parts[i].Substring(0, separator).Trim();
                var value = parts[i].Substring(separator + 1).Trim();
                values[key] = value;
            }

            string Get(string key, string fallback = "") => values.TryGetValue(key, out var value) ? value : fallback;
            var learnCode = Get("learn");
            var learnName = Get("learnName");
            var targetCode = Get("target");
            var targetName = Get("targetName");
            if (learnName.Length == 0)
            {
                learnName = learnCode;
            }

            if (targetName.Length == 0)
            {
                targetName = targetCode;
            }

            if (learnName.Length == 0 || targetName.Length == 0)
            {
                throw new FormatException("Language pack header must name the language pair (learn=... target=...).");
            }

            var name = Get("name");
            if (name.Length == 0)
            {
                name = learnName + " → " + targetName + " pack";
            }

            return new LanguagePackInfo(
                version,
                learnCode.Length > 0 ? learnCode : LanguageCodes.Code(learnName),
                learnName,
                targetCode.Length > 0 ? targetCode : LanguageCodes.Code(targetName),
                targetName,
                name,
                Get("source", "Wiktionary/Kaikki"),
                Get("license"),
                Get("attribution"));
        }

        /// <summary>Exact lookup of an already-normalised lemma.</summary>
        public IReadOnlyList<WordNetSense> Lookup(string lemma)
        {
            if (string.IsNullOrEmpty(lemma))
            {
                return Array.Empty<WordNetSense>();
            }

            return _senses.TryGetValue(lemma, out var list) ? list : (IReadOnlyList<WordNetSense>)Array.Empty<WordNetSense>();
        }

        /// <summary>
        /// Lookup with the same English morphology candidates WordNet uses when learning English;
        /// other learned languages use exact (normalised) lookup.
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

        public IReadOnlyList<string> ExpandCandidates(string word)
        {
            var ordered = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(string value)
            {
                if (value.Length > 0 && seen.Add(value))
                {
                    ordered.Add(value);
                }
            }

            void AddCandidate(string candidate)
            {
                Add(candidate);
                if (_exceptions.TryGetValue(candidate, out var bases))
                {
                    foreach (var basis in bases)
                    {
                        Add(basis);
                    }
                }
            }

            if (Info.LearnCode.Equals("en", StringComparison.OrdinalIgnoreCase) ||
                Info.LearnLanguage.Equals("English", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var candidate in WordForms.Candidates(word))
                {
                    AddCandidate(candidate);
                }
            }
            else
            {
                AddCandidate(NormalizeLemma(word));
            }

            return ordered;
        }

        private static string NormalizeLemma(string? value)
        {
            return WordForms.Normalize(value);
        }

        private static string CleanField(string value)
        {
            return value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        private static IReadOnlyList<string> SplitValues(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return Array.Empty<string>();
            }

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var part in value.Split(ValueSeparators, StringSplitOptions.RemoveEmptyEntries))
            {
                var cleaned = CleanField(part);
                if (cleaned.Length > 0 && seen.Add(cleaned))
                {
                    result.Add(cleaned);
                }
            }

            return result;
        }

        private static IReadOnlyList<string> MergeValues(IReadOnlyList<string> first, IReadOnlyList<string> second)
        {
            var result = new List<string>(first);
            foreach (var value in second)
            {
                if (!result.Contains(value))
                {
                    result.Add(value);
                }
            }

            return result;
        }
    }

    /// <summary>A pack hit: senses, resolved lemma and the pack's display name.</summary>
    public sealed class LanguagePackMatch
    {
        public LanguagePackMatch(string lemma, IReadOnlyList<WordNetSense> senses, string source)
        {
            Lemma = lemma ?? string.Empty;
            Senses = senses ?? Array.Empty<WordNetSense>();
            Source = source ?? string.Empty;
        }

        public string Lemma { get; }

        public IReadOnlyList<WordNetSense> Senses { get; }

        public string Source { get; }
    }

    /// <summary>All language packs installed in data/language-packs (never fails startup on one bad file).</summary>
    public sealed class LanguagePackLibrary
    {
        private readonly List<LanguagePack> _packs;
        private readonly List<string> _errors;

        public LanguagePackLibrary(IEnumerable<LanguagePack>? packs = null, IEnumerable<string>? errors = null)
        {
            _packs = packs != null ? new List<LanguagePack>(packs) : new List<LanguagePack>();
            _errors = errors != null ? new List<string>(errors) : new List<string>();
        }

        public static LanguagePackLibrary Empty => new LanguagePackLibrary();

        public IReadOnlyList<LanguagePack> Packs => _packs;

        public IReadOnlyList<string> Errors => _errors;

        public int PackCount => _packs.Count;

        public static LanguagePackLibrary LoadDirectory(string directory)
        {
            var packs = new List<LanguagePack>();
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return new LanguagePackLibrary(packs, errors);
            }

            var files = new List<string>();
            try
            {
                foreach (var file in Directory.GetFiles(directory))
                {
                    // Filter case-insensitively so .TSV.GZ from the builder also loads on a
                    // case-sensitive filesystem.
                    var name = Path.GetFileName(file).ToLowerInvariant();
                    if (name.EndsWith(".tsv", StringComparison.Ordinal) ||
                        name.EndsWith(".tsv.gz", StringComparison.Ordinal))
                    {
                        files.Add(file);
                    }
                }
            }
            catch (Exception e)
            {
                errors.Add(directory + ": " + e.Message);
                return new LanguagePackLibrary(packs, errors);
            }

            files.Sort(StringComparer.Ordinal);

            foreach (var file in files)
            {
                try
                {
                    packs.Add(LanguagePack.LoadFile(file));
                }
                catch (Exception e)
                {
                    errors.Add(Path.GetFileName(file) + ": " + e.Message);
                }
            }

            return new LanguagePackLibrary(packs, errors);
        }

        public IReadOnlyList<LanguagePack> PacksFor(string? learnLanguage, string? targetLanguage)
        {
            var result = new List<LanguagePack>();
            foreach (var pack in _packs)
            {
                if (pack.Matches(learnLanguage, targetLanguage))
                {
                    result.Add(pack);
                }
            }

            return result;
        }

        /// <summary>Looks up a word in the packs for this language pair (first pack with a hit wins).</summary>
        public LanguagePackMatch? Find(string? learnLanguage, string? targetLanguage, string word)
        {
            foreach (var pack in _packs)
            {
                if (!pack.Matches(learnLanguage, targetLanguage))
                {
                    continue;
                }

                var senses = pack.Find(word);
                if (senses.Count == 0)
                {
                    continue;
                }

                var lemma = WordForms.Normalize(word);
                foreach (var candidate in pack.ExpandCandidates(word))
                {
                    if (pack.Lookup(candidate).Count > 0)
                    {
                        lemma = candidate;
                        break;
                    }
                }

                return new LanguagePackMatch(lemma, senses, pack.Info.Name);
            }

            return null;
        }

        /// <summary>Short display name for the installed pack(s) of a language pair, or empty.</summary>
        public string DescribePair(string? learnLanguage, string? targetLanguage)
        {
            var packs = PacksFor(learnLanguage, targetLanguage);
            if (packs.Count == 0)
            {
                return string.Empty;
            }

            if (packs.Count == 1)
            {
                return packs[0].Info.Name;
            }

            var names = new List<string>();
            foreach (var pack in packs)
            {
                names.Add(pack.Info.Name);
            }

            return string.Join(", ", names);
        }
    }
}
