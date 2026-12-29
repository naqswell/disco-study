using System;

namespace DiscoStudy.Core
{
    /// <summary>Pure panel layout math, kept game-free so it is unit-tested without Unity.</summary>
    public static class StudyLayout
    {
        /// <summary>Normal bottom gap under the replies block on tall panels.</summary>
        public const float RepliesBottomNoCard = 46f;

        /// <summary>Smallest gap kept under a very long reply list.</summary>
        public const float MinRepliesBottom = 12f;

        /// <summary>Gap kept between the reply list and the panel top.</summary>
        public const float MinPanelGap = 12f;

        /// <summary>
        /// Bottom gap under the replies: normally <see cref="RepliesBottomNoCard"/> units (the
        /// breathing room the game's log keeps above its HUD), reduced on short panels (ultrawide
        /// aspect ratios) so a long reply list can never run off the top of the panel.
        /// </summary>
        public static float EffectiveRepliesBottom(float panelHeight, float repliesHeight)
        {
            return Math.Min(
                RepliesBottomNoCard,
                Math.Max(MinRepliesBottom, panelHeight - Math.Max(0f, repliesHeight) - MinPanelGap));
        }
    }
}
