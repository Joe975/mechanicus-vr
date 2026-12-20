namespace MechanicusVr.Core
{
    internal static class HudHover
    {
        // Only these two game components expose battle information on enter/exit
        // without a click. A generic listener or a graphic behind another hit
        // must not turn a passive overlay into an opaque HUD surface.
        public static bool Accept(int build, string assembly, string type, bool frontGraphic, bool active) =>
            build == GameBuild.Steam14431362 && frontGraphic && active && assembly == "Assembly-CSharp" &&
            (type == "Mechanicus.Dungeon.UI.UITurnEntityInfo" || type == "Mechanicus.Dungeon.UI.UICanticleBattle");

        // A held analog button stays down all the way to its release threshold.
        public static bool Neutral(float select, float confirm, Thresholds settings)
        {
            float release = settings.Sanitised.Release;
            return select >= 0 && select < release && confirm >= 0 && confirm < release;
        }
    }
}
