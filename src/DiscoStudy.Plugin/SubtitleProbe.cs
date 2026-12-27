using System;
using System.Reflection;
using HarmonyLib;
using PixelCrushers.DialogueSystem;

namespace DiscoStudy.Plugin
{
    /// <summary>
    /// Development probe: reports every dialogue line the game shows, with speaker and entry ids.
    /// It patches the Pixel Crushers Dialogue System subtitle controls, which are called with a
    /// Subtitle right when a line is displayed. Later the study panel will hook the same seam.
    /// </summary>
    internal static class SubtitleProbe
    {
        private static string _lastReport = string.Empty;

        /// <summary>The most recent subtitle seen by the probe (for the study panel later).</summary>
        internal static Subtitle? LastSubtitle { get; private set; }

        internal static void Reset()
        {
            _lastReport = string.Empty;
            LastSubtitle = null;
        }

        internal static int Apply(Harmony harmony)
        {
            var applied = 0;
            applied += PatchType(harmony, typeof(StandardUISubtitleControls));
            applied += PatchType(harmony, typeof(StandardUISubtitlePanel));
            return applied;
        }

        private static int PatchType(Harmony harmony, Type type)
        {
            var count = 0;
            foreach (var name in new[] { "ShowSubtitle", "SetSubtitle" })
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (method.Name != name)
                    {
                        continue;
                    }

                    var parameters = method.GetParameters();
                    if (parameters.Length != 1 || parameters[0].ParameterType != typeof(Subtitle))
                    {
                        continue;
                    }

                    try
                    {
                        harmony.Patch(
                            method,
                            postfix: new HarmonyMethod(typeof(SubtitleProbe), nameof(OnSubtitle)));
                        Plugin.Logger.LogInfo($"Hooked {type.FullName}.{method.Name}(Subtitle)");
                        count++;
                    }
                    catch (Exception e)
                    {
                        Plugin.Logger.LogWarning($"Could not hook {type.FullName}.{method.Name}: {e.Message}");
                    }
                }
            }

            return count;
        }

        // Harmony injects the patched method's own `subtitle` argument, plus the original method.
        internal static void OnSubtitle(Subtitle subtitle, MethodBase __originalMethod)
        {
            if (subtitle == null)
            {
                return;
            }

            LastSubtitle = subtitle;

            if (!Plugin.ProbeEnabled.Value)
            {
                return;
            }

            try
            {
                var text = subtitle.formattedText != null ? subtitle.formattedText.text : null;
                var entry = subtitle.dialogueEntry;
                var speaker = subtitle.speakerInfo != null ? subtitle.speakerInfo.Name : null;
                var entryId = entry != null ? entry.id : -1;
                var conversationId = entry != null ? entry.conversationID : -1;

                var report = string.Join(
                    "\n",
                    $"PROBE line from {__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}",
                    $"  conversation={conversationId} entry={entryId} speaker={speaker ?? "(none)"}",
                    $"  text={text}");

                // The same line can arrive twice (ShowSubtitle then SetSubtitle); log it once.
                if (report == _lastReport)
                {
                    return;
                }

                _lastReport = report;
                Plugin.Logger.LogInfo(report);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Probe failed: {e.Message}");
            }
        }
    }
}
