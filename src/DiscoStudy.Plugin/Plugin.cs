using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace DiscoStudy.Plugin
{
    [BepInPlugin(Guid, Name, Version)]
    public sealed class Plugin : BasePlugin
    {
        public const string Guid = "dev.discostudy.plugin";
        public const string Name = "Disco Study";
        public const string Version = "0.1.0";

        internal static ManualLogSource Logger { get; private set; } = null!;

        internal static ConfigEntry<bool> ProbeEnabled { get; private set; } = null!;

        public override void Load()
        {
            Logger = Log;
            ProbeEnabled = Config.Bind(
                "Probe",
                "Enabled",
                true,
                "Log the current dialogue line, speaker and entry id when the game shows a new subtitle.");

            Logger.LogInfo($"{Name} {Version} loading");

            var harmony = new Harmony(Guid);
            var applied = SubtitleProbe.Apply(harmony);
            Logger.LogInfo($"Probe hooks applied: {applied}");
        }
    }
}
