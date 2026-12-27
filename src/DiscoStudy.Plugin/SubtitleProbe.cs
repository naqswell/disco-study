using System;
using System.Reflection;
using HarmonyLib;
using I2.Loc;
using PixelCrushers.DialogueSystem;

namespace DiscoStudy.Plugin
{
    /// <summary>
    /// Development probe: reports every dialogue line the game shows, with speaker and entry ids.
    /// It patches the Pixel Crushers Dialogue System subtitle path (subtitle controls, subtitle
    /// panels and the controller's spoken-entry callback) and I2 Localization's GetTranslation.
    /// Later the study panel will hook the same seams.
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
            LocalizationProbe.Reset();
        }

        internal static int Apply(Harmony harmony)
        {
            var applied = 0;
            applied += PatchType(harmony, typeof(StandardUISubtitleControls), "ShowSubtitle", "SetSubtitle");
            applied += PatchType(harmony, typeof(StandardUISubtitlePanel), "ShowSubtitle", "SetSubtitle");
            applied += PatchType(harmony, typeof(DialogueSystemController), "OnDialogueEntrySpoken");

            // Disco draws dialogue with its own log view; every spoken line lands here as a FinalEntry.
            try
            {
                var delayedAdd = typeof(LogRenderer).GetMethod(
                    "DelayedAdd",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new[] { typeof(FinalEntry) },
                    null);
                if (delayedAdd == null)
                {
                    Plugin.Logger.LogWarning("LogRenderer.DelayedAdd(FinalEntry) not found");
                }
                else
                {
                    harmony.Patch(
                        delayedAdd,
                        postfix: new HarmonyMethod(typeof(SubtitleProbe), nameof(OnLogEntry)));
                    Plugin.Logger.LogInfo("Hooked LogRenderer.DelayedAdd(FinalEntry)");
                    applied++;
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Could not hook LogRenderer.DelayedAdd: {e.Message}");
            }

            try
            {
                MethodInfo? getTranslation = null;
                foreach (var candidate in typeof(LocalizationManager).GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    var parameters = candidate.GetParameters();
                    if (candidate.Name == "GetTranslation" && parameters.Length > 0 && parameters[0].ParameterType == typeof(string))
                    {
                        getTranslation = candidate;
                        break;
                    }
                }

                if (getTranslation == null)
                {
                    Plugin.Logger.LogWarning("I2.Loc.LocalizationManager.GetTranslation not found");
                }
                else
                {
                    harmony.Patch(
                        getTranslation,
                        postfix: new HarmonyMethod(typeof(LocalizationProbe), nameof(LocalizationProbe.OnTranslation)));
                    Plugin.Logger.LogInfo("Hooked I2.Loc.LocalizationManager.GetTranslation(string, ...)");
                    applied++;
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Could not hook LocalizationManager.GetTranslation: {e.Message}");
            }

            return applied;
        }

        // Harmony injects the FinalEntry argument of LogRenderer.DelayedAdd.
        internal static void OnLogEntry(FinalEntry entry)
        {
            if (entry == null)
            {
                return;
            }

            try
            {
                var dialogueEntry = entry.entry;
                var entryId = dialogueEntry != null ? dialogueEntry.id : -1;
                var conversationId = dialogueEntry != null ? dialogueEntry.conversationID : -1;
                // Capture always runs; the Probe.Enabled flag only controls the verbose log lines.
                DialogueCapture.Set(entry.speakerName, entry.spokenLine, conversationId, entryId);

                if (!Plugin.ProbeEnabled.Value)
                {
                    return;
                }

                var report = string.Join(
                    "\n",
                    "PROBE line from LogRenderer.DelayedAdd",
                    $"  conversation={conversationId} entry={entryId} speaker={entry.speakerName ?? "(none)"}",
                    $"  text={entry.spokenLine}");

                if (report == _lastReport)
                {
                    return;
                }

                _lastReport = report;
                Plugin.Logger.LogInfo(report);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Log probe failed: {e.Message}");
            }
        }

        private static int PatchType(Harmony harmony, Type type, params string[] names)
        {
            var count = 0;
            foreach (var name in names)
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

            try
            {
                var text = subtitle.formattedText != null ? subtitle.formattedText.text : null;
                var entry = subtitle.dialogueEntry;
                var speaker = subtitle.speakerInfo != null ? subtitle.speakerInfo.Name : null;
                var entryId = entry != null ? entry.id : -1;
                var conversationId = entry != null ? entry.conversationID : -1;
                DialogueCapture.Set(speaker, text, conversationId, entryId);

                if (!Plugin.ProbeEnabled.Value)
                {
                    return;
                }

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
