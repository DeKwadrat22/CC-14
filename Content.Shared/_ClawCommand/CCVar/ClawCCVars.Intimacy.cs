// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Shared._ClawCommand.CCVar;

public sealed partial class ClawCCVars
{
    /// <summary>
    /// Whether the intimacy panel (the heart button when examining someone) exists at all.
    /// </summary>
    public static readonly CVarDef<bool> IntimacyEnabled =
        CVarDef.Create("ic.intimacy_enabled", true, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// How close two characters have to be, in tiles (1.5 covers the eight neighbouring tiles).
    /// Moving further apart closes both panels.
    /// </summary>
    public static readonly CVarDef<float> IntimacyRange =
        CVarDef.Create("ic.intimacy_range", 1.5f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Youngest character age that can take part. Values below 18 are treated as 18.
    /// </summary>
    public static readonly CVarDef<int> IntimacyMinimumAge =
        CVarDef.Create("ic.intimacy_minimum_age", 18, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Seconds between two climaxes of the same character. 0 (the default): none, only a short guard against
    /// double clicks.
    /// </summary>
    public static readonly CVarDef<float> IntimacyClimaxCooldown =
        CVarDef.Create("ic.intimacy_climax_cooldown", 0f, CVar.SERVERONLY);

    /// <summary>
    /// Seconds before the same person can invite the same partner again.
    /// </summary>
    public static readonly CVarDef<float> IntimacyInviteCooldown =
        CVarDef.Create("ic.intimacy_invite_cooldown", 30f, CVar.SERVERONLY);

    /// <summary>
    /// Client setting: be told when someone opens the intimacy panel on you.
    /// </summary>
    public static readonly CVarDef<bool> IntimacyInvites =
        CVarDef.Create("ic.intimacy_invites", true, CVar.CLIENT | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// Client setting: your character reacts by themselves (sounds and short lines) when touched.
    /// </summary>
    public static readonly CVarDef<bool> IntimacyAutoReact =
        CVarDef.Create("ic.intimacy_auto_react", true, CVar.CLIENT | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// Client setting: how far the intimacy lines your character causes can be read. True: as far as an emote
    /// (10 tiles, line of sight). False: only right beside you, like a subtle message (2 tiles).
    /// </summary>
    public static readonly CVarDef<bool> IntimacyNarrationFar =
        CVarDef.Create("ic.intimacy_narration_far", true, CVar.CLIENT | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// Per player: say yes to every suggestion partners make in the intimacy panel (positions, activities, coming
    /// together, group arrangements and activities, depth). Off by default; the panels still need opening on each other.
    /// </summary>
    public static readonly CVarDef<bool> IntimacyAutoAccept =
        CVarDef.Create("ic.intimacy_auto_accept", false, CVar.CLIENT | CVar.REPLICATED | CVar.ARCHIVE);
}
