// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._ClawCommand.Intimacy;
using Robust.Shared.Prototypes;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - added to a character the first time someone opens the intimacy panel on them, so the
///     panel's interface events can be handled.
/// </summary>
[RegisterComponent, Access(typeof(IntimacySystem))]
public sealed partial class IntimacyPanelComponent : Component;

/// <summary>
///     Claw Command - a character who has used the intimacy panel: the stance and mood their player set, which
///     last for the round, and the spam limits on what they do.
/// </summary>
[RegisterComponent, Access(typeof(IntimacySystem))]
public sealed partial class IntimacyParticipantComponent : Component
{
    [DataField]
    public IntimacyStance Stance;

    /// <summary>
    ///     Their mood; null is the default mood.
    /// </summary>
    [DataField]
    public ProtoId<IntimacyMoodPrototype>? Mood;

    public TimeSpan NextAction;
    public TimeSpan NextVoice;
    public TimeSpan NextReactionVoice;
    public TimeSpan NextStatus;
    public TimeSpan NextProposal;
    public TimeSpan NextTurn;
    public TimeSpan NextDepth;
    public TimeSpan NextClimax;
}
