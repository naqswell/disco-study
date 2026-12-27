using System;
using System.Collections.Generic;
using HarmonyLib;
using I2.Loc;

namespace DiscoStudy.Plugin
{
    /// <summary>
    /// Development probe: logs unique strings that pass through I2 Localization's GetTranslation,
    /// which is where the game's dialogue and UI text is resolved (DiscoTranslator uses the same hook).
    /// </summary>
    internal static class LocalizationProbe
    {
        private const int MaxLogged = 400;
        private static readonly HashSet<string> Seen = new HashSet<string>();
        private static int _logged;

        internal static void Reset()
        {
            lock (Seen)
            {
                Seen.Clear();
                _logged = 0;
            }
        }

        // Harmony injects the patched method's arguments by name plus the return value.
        internal static void OnTranslation(string Term, string __result)
        {
            if (!Plugin.ProbeEnabled.Value)
            {
                return;
            }

            try
            {
                var term = Term ?? string.Empty;
                var result = __result ?? string.Empty;
                if (result.Length < 2)
                {
                    return;
                }

                var key = term + "\u0001" + result;
                lock (Seen)
                {
                    if (_logged >= MaxLogged || !Seen.Add(key))
                    {
                        return;
                    }

                    _logged++;
                }

                var language = SafeCurrentLanguage();
                Plugin.Logger.LogInfo($"LOC [{language}] term=\"{Clip(term)}\" -> \"{Clip(result)}\"");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Localization probe failed: {e.Message}");
            }
        }

        private static string SafeCurrentLanguage()
        {
            try
            {
                return LocalizationManager.CurrentLanguage ?? "?";
            }
            catch
            {
                return "?";
            }
        }

        private static string Clip(string value)
        {
            const int max = 400;
            return value.Length <= max ? value : value.Substring(0, max) + "...";
        }
    }
}
