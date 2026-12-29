using System;
using System.Reflection;
using FortressOccident;
using HarmonyLib;

namespace DiscoStudy.Plugin
{
    /// <summary>
    /// The game's CameraController reads the mouse scroll wheel for zoom in its own Update /
    /// LateUpdate. Our UI (Settings dialog and study panel transcript) also scrolls on the wheel,
    /// so on frames where our UI consumes the wheel we skip the camera update; the game view
    /// stays put while scrolling Settings/panel, and zooms normally everywhere else.
    /// </summary>
    internal static class CameraScrollGuard
    {
        internal static int Apply(Harmony harmony)
        {
            var applied = 0;
            applied += Patch(harmony, "Update");
            applied += Patch(harmony, "LateUpdate");
            return applied;
        }

        private static int Patch(Harmony harmony, string methodName)
        {
            try
            {
                var method = typeof(CameraController).GetMethod(
                    methodName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    Type.EmptyTypes,
                    null);
                if (method == null)
                {
                    Plugin.Logger.LogWarning("CameraController." + methodName + "() not found; scroll guard not applied");
                    return 0;
                }

                harmony.Patch(method, prefix: new HarmonyMethod(typeof(CameraScrollGuard), nameof(OnCameraUpdate)));
                Plugin.Logger.LogInfo("Scroll guard: hooked CameraController." + methodName + "()");
                return 1;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Could not hook CameraController." + methodName + ": " + e.Message);
                return 0;
            }
        }

        // Harmony prefix: returning false skips the game camera update for this frame.
        private static bool OnCameraUpdate()
        {
            return !StudyPanelBehaviour.ShouldBlockGameScroll();
        }
    }
}
