using System;

namespace DiscoStudy.Core
{
    /// <summary>
    /// Maps the language names used in settings/prompts to short codes used by language packs and
    /// the keyless web translator. Any language not listed falls back to its first two letters,
    /// so custom language names keep working.
    /// </summary>
    public static class LanguageCodes
    {
        public static string Code(string? language)
        {
            var name = (language ?? string.Empty).Trim().ToLowerInvariant();
            switch (name)
            {
                case "russian":
                case "ru":
                    return "ru";
                case "english":
                case "en":
                    return "en";
                case "turkish":
                case "tr":
                    return "tr";
                case "polish":
                case "pl":
                    return "pl";
                case "spanish":
                case "es":
                    return "es";
                case "german":
                case "de":
                    return "de";
                case "french":
                case "fr":
                    return "fr";
                case "italian":
                case "it":
                    return "it";
                case "portuguese":
                case "pt":
                    return "pt";
                case "ukrainian":
                case "uk":
                    return "uk";
                case "chinese":
                case "zh":
                case "zh-cn":
                    return "zh-CN";
                case "japanese":
                case "ja":
                    return "ja";
                case "korean":
                case "ko":
                    return "ko";
                case "arabic":
                case "ar":
                    return "ar";
                case "dutch":
                case "nl":
                    return "nl";
                case "czech":
                case "cs":
                    return "cs";
                case "swedish":
                case "sv":
                    return "sv";
                case "greek":
                case "el":
                    return "el";
                default:
                    return name.Length >= 2 ? name.Substring(0, 2) : "en";
            }
        }

        /// <summary>True when two language names/codes refer to the same language.</summary>
        public static bool Same(string? a, string? b)
        {
            return string.Equals(Code(a), Code(b), StringComparison.OrdinalIgnoreCase);
        }
    }
}
