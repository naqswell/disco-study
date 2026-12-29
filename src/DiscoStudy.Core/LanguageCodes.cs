using System;

namespace DiscoStudy.Core
{
    /// <summary>
    /// Maps the language names used in settings/prompts to short codes used by language packs and
    /// the keyless web translator. Common languages are mapped explicitly; unknown names/codes
    /// are returned in a normalised form instead of being truncated to two letters (so "Slovak"
    /// and "Slovenian" can never collide on "sl", and an empty value never means English).
    /// </summary>
    public static class LanguageCodes
    {
        public static string Code(string? language)
        {
            var name = (language ?? string.Empty).Trim().ToLowerInvariant();
            if (name.Length == 0)
            {
                return string.Empty;
            }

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
                case "pt-br":
                case "brazilian portuguese":
                    return "pt";
                case "ukrainian":
                case "uk":
                    return "uk";
                case "chinese":
                case "zh":
                case "zh-cn":
                case "zh-tw":
                case "mandarin":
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
                case "slovak":
                case "sk":
                    return "sk";
                case "slovenian":
                case "sl":
                    return "sl";
                case "norwegian":
                case "no":
                    return "no";
                case "danish":
                case "da":
                    return "da";
                case "finnish":
                case "fi":
                    return "fi";
                case "romanian":
                case "ro":
                    return "ro";
                case "hungarian":
                case "hu":
                    return "hu";
                case "bulgarian":
                case "bg":
                    return "bg";
                case "croatian":
                case "hr":
                    return "hr";
                case "serbian":
                case "sr":
                    return "sr";
                case "hebrew":
                case "he":
                    return "he";
                case "hindi":
                case "hi":
                    return "hi";
                case "persian":
                case "farsi":
                case "fa":
                    return "fa";
                case "vietnamese":
                case "vi":
                    return "vi";
                case "thai":
                case "th":
                    return "th";
                case "indonesian":
                case "id":
                    return "id";
                case "malay":
                case "ms":
                    return "ms";
                case "lithuanian":
                case "lt":
                    return "lt";
                case "latvian":
                case "lv":
                    return "lv";
                case "estonian":
                case "et":
                    return "et";
                case "icelandic":
                case "is":
                    return "is";
                case "irish":
                case "ga":
                    return "ga";
                case "welsh":
                case "cy":
                    return "cy";
                case "catalan":
                case "ca":
                    return "ca";
                case "basque":
                case "eu":
                    return "eu";
                case "galician":
                case "gl":
                    return "gl";
                case "belarusian":
                case "be":
                    return "be";
                case "bosnian":
                case "bs":
                    return "bs";
                case "macedonian":
                case "mk":
                    return "mk";
                case "albanian":
                case "sq":
                    return "sq";
                case "georgian":
                case "ka":
                    return "ka";
                case "armenian":
                case "hy":
                    return "hy";
                case "azerbaijani":
                case "az":
                    return "az";
                case "kazakh":
                case "kk":
                    return "kk";
                case "uzbek":
                case "uz":
                    return "uz";
                case "mongolian":
                case "mn":
                    return "mn";
                case "swahili":
                case "sw":
                    return "sw";
                case "afrikaans":
                case "af":
                    return "af";
                case "latin":
                case "la":
                    return "la";
                case "esperanto":
                case "eo":
                    return "eo";
                default:
                    // Generic language tags like "pt-BR" / "en-US": map their base language.
                    var dash = name.IndexOf('-');
                    if (dash > 0)
                    {
                        var baseCode = Code(name.Substring(0, dash));
                        if (baseCode.Length > 0)
                        {
                            return baseCode;
                        }
                    }

                    return name;
            }
        }

        /// <summary>True when two language names/codes refer to the same language.</summary>
        public static bool Same(string? a, string? b)
        {
            return string.Equals(Code(a), Code(b), StringComparison.OrdinalIgnoreCase);
        }
    }
}
