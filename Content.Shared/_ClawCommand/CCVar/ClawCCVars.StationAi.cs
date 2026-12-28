using Robust.Shared.Configuration;

namespace Content.Shared._ClawCommand.CCVar;

public sealed partial class ClawCCVars
{
    /// <summary>
    /// Minutes a station AI can go without its player (ghosted, disconnected, or no input at all) before it is freed:
    /// the player is ghosted, the core emptied and the StationAi job slot reopened for someone else. 0 turns it off.
    /// Separate from the general AFK timer.
    /// </summary>
    public static readonly CVarDef<int> StationAiVacateMinutes =
        CVarDef.Create("ai.vacate_after_minutes", 25, CVar.SERVERONLY);
}
