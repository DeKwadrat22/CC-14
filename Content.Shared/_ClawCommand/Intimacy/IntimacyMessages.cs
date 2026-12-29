// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - everything one participant's intimacy panel shows. Sent by the server to each participant
///     separately (the two panels differ), whenever something in it changes.
/// </summary>
/// <remarks>
///     Texts are already localized by the server, so availability reasons can name clothing and characters.
/// </remarks>
[Serializable, NetSerializable]
public sealed class IntimacyUiState
{
    /// <summary>
    ///     Both partners have the panel open on each other.
    /// </summary>
    public bool Connected;

    /// <summary>
    ///     Why nothing can be done yet, while not connected.
    /// </summary>
    public string? Waiting;

    public string PartnerName = string.Empty;

    /// <summary>
    ///     The partner's height and weight and how they compare ("188 cm, 92 kg: taller and heavier than you").
    /// </summary>
    public string? PartnerSize;

    public IntimacyStance MyStance;
    public ProtoId<IntimacyMoodPrototype>? MyMood;
    public IntimacyStance PartnerStance;
    public ProtoId<IntimacyMoodPrototype>? PartnerMood;

    public ProtoId<IntimacyPositionPrototype>? Position;
    public IntimacyRoleSlot MyRole;

    /// <summary>
    ///     How the partner is shown.
    /// </summary>
    public IntimacyView View;

    public bool CanTurnPartner;

    /// <summary>
    ///     The pair's position belongs to the group's arrangement: easing out of it eases everyone out.
    /// </summary>
    public bool GroupLocked;

    /// <summary>
    ///     The link is about to end (they stepped too far apart, someone dozed off...): why, while there's still a
    ///     moment to fix it. Null when all is well.
    /// </summary>
    public string? Drifting;

    public List<IntimacyZoneState> Zones = new();
    public List<IntimacyPositionOption> Positions = new();
    public List<IntimacyActivityOption> Activities = new();
    public List<IntimacyVoiceOption> Voices = new();

    public IntimacyRunningActivity? Running;
    public IntimacyProposalState? Proposal;

    public bool CanClimax;
    public string? ClimaxBlocked;

    /// <summary>
    ///     The ways the viewer can finish right now, by what's going on between them.
    /// </summary>
    public List<IntimacyFinishOption> Finishes = new();

    /// <summary>
    ///     The partner could finish too, so the viewer can suggest coming together.
    /// </summary>
    public bool CanClimaxTogether;

    /// <summary>
    ///     Everyone else the viewer is with: the same in every one of their panels.
    /// </summary>
    public IntimacyGroupState? Group;

    /// <summary>
    ///     Claw Command - what's going on right now, at a glance: position, what they're doing, the latest touches, a
    ///     climax just now, the rest of the group. Already worded by the server; touches and climaxes drop off
    ///     after a few seconds.
    /// </summary>
    public List<IntimacyNowLine> Now = new();

    /// <summary>
    ///     A string that changes whenever anything shown changes, so the server only sends real updates.
    /// </summary>
    public string Signature()
    {
        var sb = new StringBuilder(512);
        sb.Append(Connected).Append('|').Append(Waiting).Append('|').Append(PartnerName).Append('|').Append(PartnerSize).Append('|')
            .Append(MyStance).Append(MyMood?.Id).Append(PartnerStance).Append(PartnerMood?.Id).Append('|')
            .Append(Position?.Id).Append(MyRole).Append(View).Append(CanTurnPartner).Append(GroupLocked).Append(Drifting).Append('|')
            .Append(CanClimax).Append(ClimaxBlocked).Append(CanClimaxTogether).Append('|');

        foreach (var finish in Finishes)
            sb.Append(finish.Finish.Id).Append(finish.Name).Append(';');

        sb.Append('|').Append(Group?.Signature());
        sb.Append('|');

        foreach (var line in Now)
            sb.Append(line.Kind).Append(line.Text).Append(';');

        sb.Append('|');

        foreach (var zone in Zones)
        {
            sb.Append(zone.Zone.Id).Append(':').Append(zone.Name).Append(zone.Visible).Append(zone.Reachable)
                .Append(zone.Covered).Append('[');
            foreach (var action in zone.Actions)
                sb.Append(action.Action.Id).Append('=').Append(action.Blocked).Append(';');
            sb.Append(']');
        }

        sb.Append('|');
        foreach (var pos in Positions)
            sb.Append(pos.Position.Id).Append(pos.BlockedA).Append('/').Append(pos.BlockedB).Append(pos.SizePlay).Append(';');

        sb.Append('|');
        foreach (var act in Activities)
            sb.Append(act.Activity.Id).Append(act.Variant).Append(act.Blocked).Append(';');

        sb.Append('|');
        foreach (var voice in Voices)
            sb.Append(voice.Voice.Id).Append(';');

        sb.Append('|');
        if (Running is { } run)
            sb.Append(run.Activity.Id).Append(run.Pace).Append(run.ILead).Append(run.Paces.Count).Append(run.VariantName).Append(run.Grouped)
                .Append(run.Depth).Append(run.Depths.Count).Append(run.IDecideDepth).Append(run.DepthText);

        sb.Append('|');
        if (Proposal is { } prop)
            sb.Append(prop.Kind).Append(prop.Id).Append(prop.FromMe).Append(prop.MyRole).Append(prop.Text);

        return sb.ToString();
    }
}

/// <summary>
///     Claw Command - one line of the panel's "right now" summary.
/// </summary>
[Serializable, NetSerializable]
public sealed class IntimacyNowLine
{
    public IntimacyNowKind Kind;
    public string Text = string.Empty;
}

/// <summary>
///     What a "right now" line is about, which picks its label and colour.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyNowKind : byte
{
    Position,
    Doing,
    Touch,
    Climax,
    Group,
}

[Serializable, NetSerializable]
public sealed class IntimacyZoneState
{
    public ProtoId<IntimacyZonePrototype> Zone;

    /// <summary>
    ///     Name on this partner ("muzzle", "breasts"...).
    /// </summary>
    public string Name = string.Empty;

    /// <summary>
    ///     Drawn on the partner in the current view.
    /// </summary>
    public bool Visible;

    /// <summary>
    ///     At least one action can be done to it right now.
    /// </summary>
    public bool Reachable;

    /// <summary>
    ///     The clothing covering it, if any.
    /// </summary>
    public string? Covered;

    public List<IntimacyActionOption> Actions = new();
}

[Serializable, NetSerializable]
public sealed class IntimacyActionOption
{
    public ProtoId<IntimacyActionPrototype> Action;

    /// <summary>
    ///     Why it can't be done right now. Null when it can.
    /// </summary>
    public string? Blocked;
}

[Serializable, NetSerializable]
public sealed class IntimacyPositionOption
{
    public ProtoId<IntimacyPositionPrototype> Position;

    /// <summary>
    ///     Why the viewer can't take side A (or, for symmetric positions, the position at all). Null: they can.
    /// </summary>
    public string? BlockedA;

    /// <summary>
    ///     Why the viewer can't take side B. Ignored for symmetric positions.
    /// </summary>
    public string? BlockedB;

    /// <summary>
    ///     It depends on how the two partners compare in size, so the panel marks it.
    /// </summary>
    public bool SizePlay;
}

[Serializable, NetSerializable]
public sealed class IntimacyActivityOption
{
    public ProtoId<IntimacyActivityPrototype> Activity;

    /// <summary>
    ///     Which bodies' version it is, when more than one fits ("penis" or "vagina" for oral on someone with both).
    /// </summary>
    public string? Variant;

    /// <summary>
    ///     Shown next to the name for <see cref="Variant"/> ("their cock").
    /// </summary>
    public string? VariantName;

    /// <summary>
    ///     Why the viewer can't start it. Null: they can.
    /// </summary>
    public string? Blocked;
}

[Serializable, NetSerializable]
public sealed class IntimacyVoiceOption
{
    public ProtoId<IntimacyVoicePrototype> Voice;
}

[Serializable, NetSerializable]
public sealed class IntimacyRunningActivity
{
    public ProtoId<IntimacyActivityPrototype> Activity;
    public IntimacyPace Pace;
    public List<IntimacyPace> Paces = new();

    /// <summary>
    ///     The viewer leads it.
    /// </summary>
    public bool ILead;

    public string? VariantName;

    /// <summary>
    ///     Part of something the whole group does: pace and stopping go for everyone (Group tab).
    /// </summary>
    public bool Grouped;

    /// <summary>
    ///     How deep it goes, while a cock is inside one of them (or in a mouth). Null otherwise.
    /// </summary>
    public IntimacyDepth? Depth;

    /// <summary>
    ///     The depths that make sense right now (knot only with a knotted cock, never in a mouth).
    /// </summary>
    public List<IntimacyDepth> Depths = new();

    /// <summary>
    ///     The cock goes into a mouth: depths are named for that ("Down the throat").
    /// </summary>
    public bool DepthMouth;

    /// <summary>
    ///     The viewer decides how deep; otherwise picking a depth asks the one who does.
    /// </summary>
    public bool IDecideDepth;

    /// <summary>
    ///     Who decides and why ("Alex decides: they're riding you"), for the panel.
    /// </summary>
    public string? DepthText;
}

[Serializable, NetSerializable]
public sealed class IntimacyFinishOption
{
    public ProtoId<IntimacyFinishPrototype> Finish;

    /// <summary>
    ///     Ready to show ("Inside them", "Over their face").
    /// </summary>
    public string Name = string.Empty;

    public string? Description;
}

/// <summary>
///     Claw Command - the group around the viewer: who's in it, how they're arranged and what they do together.
/// </summary>
[Serializable, NetSerializable]
public sealed class IntimacyGroupState
{
    /// <summary>
    ///     Everyone in the group but the viewer.
    /// </summary>
    public List<IntimacyGroupMember> Members = new();

    /// <summary>
    ///     People who opened the panel on the viewer, who hasn't opened it back.
    /// </summary>
    public List<IntimacyGroupMember> Invites = new();

    public ProtoId<IntimacyArrangementPrototype>? Arrangement;

    /// <summary>
    ///     The arrangement and who has which place ("you: in the middle · Sam: behind").
    /// </summary>
    public string? ArrangementText;

    public List<IntimacyArrangementOption> Arrangements = new();
    public List<IntimacyGroupActivityOption> Activities = new();
    public IntimacyGroupRunning? Running;
    public IntimacyGroupProposalState? Proposal;

    public string Signature()
    {
        var sb = new StringBuilder(256);
        foreach (var member in Members)
            sb.Append(member.Entity).Append(member.Name).Append(member.Linked).Append(member.Status).Append(';');

        sb.Append('|');
        foreach (var invite in Invites)
            sb.Append(invite.Entity).Append(invite.Name).Append(';');

        sb.Append('|').Append(Arrangement?.Id).Append(ArrangementText).Append('|');
        foreach (var option in Arrangements)
        {
            sb.Append(option.Arrangement.Id).Append(option.Blocked).Append('[');
            foreach (var casting in option.Castings)
                sb.Append(casting.Text).Append(';');
            sb.Append(']');
        }

        sb.Append('|');
        foreach (var option in Activities)
            sb.Append(option.Activity.Id).Append(option.Blocked).Append(';');

        sb.Append('|');
        if (Running is { } run)
            sb.Append(run.Activity.Id).Append(run.Pace).Append(run.Text).Append(run.Mine);

        sb.Append('|');
        if (Proposal is { } prop)
            sb.Append(prop.Text).Append(prop.Details).Append(prop.Waiting).Append(prop.FromMe).Append(prop.NeedsMyAnswer);

        return sb.ToString();
    }
}

[Serializable, NetSerializable]
public sealed class IntimacyGroupMember
{
    public NetEntity Entity;
    public string Name = string.Empty;

    /// <summary>
    ///     The viewer and they have the panel open on each other.
    /// </summary>
    public bool Linked;

    /// <summary>
    ///     Their stance and mood, or what they do right now.
    /// </summary>
    public string? Status;
}

[Serializable, NetSerializable]
public sealed class IntimacyArrangementOption
{
    public ProtoId<IntimacyArrangementPrototype> Arrangement;

    /// <summary>
    ///     Why no way of placing the group works, or null.
    /// </summary>
    public string? Blocked;

    /// <summary>
    ///     Ways the group can take the places with the viewer in one of them, best first.
    /// </summary>
    public List<IntimacyCasting> Castings = new();
}

[Serializable, NetSerializable]
public sealed class IntimacyCasting
{
    /// <summary>
    ///     Who takes each place, in the arrangement's order. Invalid for an empty optional place.
    /// </summary>
    public List<NetEntity> Cast = new();

    /// <summary>
    ///     "you: in the middle · Sam: behind · Alex: in front".
    /// </summary>
    public string Text = string.Empty;

    /// <summary>
    ///     The place the viewer takes in it ("in the middle"), so the panel can offer a choice of place first.
    /// </summary>
    public string MyPlace = string.Empty;
}

[Serializable, NetSerializable]
public sealed class IntimacyGroupActivityOption
{
    public ProtoId<IntimacyGroupActivityPrototype> Activity;
    public string? Blocked;
}

[Serializable, NetSerializable]
public sealed class IntimacyGroupRunning
{
    public ProtoId<IntimacyGroupActivityPrototype> Activity;
    public IntimacyPace Pace;
    public List<IntimacyPace> Paces = new();

    /// <summary>
    ///     Who does what with whom ("Sam takes you · you pleasure Alex with your mouth").
    /// </summary>
    public string Text = string.Empty;

    /// <summary>
    ///     The viewer has a place in it, so they can set its pace and stop it.
    /// </summary>
    public bool Mine;
}

[Serializable, NetSerializable]
public sealed class IntimacyGroupProposalState
{
    /// <summary>
    ///     Who suggests what ("Sam suggests Spit-roast").
    /// </summary>
    public string Text = string.Empty;

    /// <summary>
    ///     Who takes which place, or what each pair would do. Null when there's nothing to add.
    /// </summary>
    public string? Details;

    /// <summary>
    ///     Who still has to say yes ("Waiting for: you, Alex").
    /// </summary>
    public string Waiting = string.Empty;

    public bool FromMe;

    /// <summary>
    ///     The viewer has a place in it and hasn't answered yet.
    /// </summary>
    public bool NeedsMyAnswer;
}

[Serializable, NetSerializable]
public sealed class IntimacyProposalState
{
    public IntimacyProposalKind Kind;
    public string Id = string.Empty;

    /// <summary>
    ///     The viewer made the proposal and is waiting for an answer.
    /// </summary>
    public bool FromMe;

    /// <summary>
    ///     The side the viewer would take (positions).
    /// </summary>
    public IntimacyRoleSlot MyRole;

    /// <summary>
    ///     Ready-made description, e.g. "Spooning - you would be the little spoon".
    /// </summary>
    public string Text = string.Empty;
}

// Server -> client

[Serializable, NetSerializable]
public sealed class IntimacyStateMessage(IntimacyUiState state) : BoundUserInterfaceMessage
{
    public readonly IntimacyUiState State = state;
}

/// <summary>
///     A narration line for the panel's own little log.
/// </summary>
[Serializable, NetSerializable]
public sealed class IntimacyLogMessage(string text) : BoundUserInterfaceMessage
{
    public readonly string Text = text;
}

// Client -> server

[Serializable, NetSerializable]
public sealed class IntimacyActMessage(
    ProtoId<IntimacyZonePrototype> zone,
    ProtoId<IntimacyActionPrototype> action,
    IntimacyFirmness firmness,
    IntimacyIntent intent) : BoundUserInterfaceMessage
{
    public readonly ProtoId<IntimacyZonePrototype> Zone = zone;
    public readonly ProtoId<IntimacyActionPrototype> Action = action;
    public readonly IntimacyFirmness Firmness = firmness;
    public readonly IntimacyIntent Intent = intent;
}

[Serializable, NetSerializable]
public sealed class IntimacyProposePositionMessage(ProtoId<IntimacyPositionPrototype> position, IntimacyRoleSlot role)
    : BoundUserInterfaceMessage
{
    public readonly ProtoId<IntimacyPositionPrototype> Position = position;
    public readonly IntimacyRoleSlot Role = role;
}

[Serializable, NetSerializable]
public sealed class IntimacyProposeActivityMessage(ProtoId<IntimacyActivityPrototype> activity, string? variant = null)
    : BoundUserInterfaceMessage
{
    public readonly ProtoId<IntimacyActivityPrototype> Activity = activity;

    /// <summary>
    ///     Which version, for bodies where more than one fits (see <see cref="IntimacyActivityOption.Variant"/>).
    /// </summary>
    public readonly string? Variant = variant;
}

/// <summary>
///     Accept or decline the partner's proposal, or withdraw one's own.
/// </summary>
[Serializable, NetSerializable]
public sealed class IntimacyRespondMessage(bool accept, ProtoId<IntimacyFinishPrototype>? finish = null) : BoundUserInterfaceMessage
{
    public readonly bool Accept = accept;

    /// <summary>
    ///     Saying yes to coming together: how the one answering finishes. Null: the first way open to them.
    /// </summary>
    public readonly ProtoId<IntimacyFinishPrototype>? Finish = finish;
}

[Serializable, NetSerializable]
public sealed class IntimacySetPaceMessage(IntimacyPace pace) : BoundUserInterfaceMessage
{
    public readonly IntimacyPace Pace = pace;
}

/// <summary>
///     Sets how deep it goes, from whoever decides; from the other one it asks them for it instead.
/// </summary>
[Serializable, NetSerializable]
public sealed class IntimacySetDepthMessage(IntimacyDepth depth) : BoundUserInterfaceMessage
{
    public readonly IntimacyDepth Depth = depth;
}

[Serializable, NetSerializable]
public sealed class IntimacyStopActivityMessage : BoundUserInterfaceMessage
{
}

/// <summary>
///     Go back to the default position.
/// </summary>
[Serializable, NetSerializable]
public sealed class IntimacyLeavePositionMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class IntimacySetStatusMessage(IntimacyStance stance, ProtoId<IntimacyMoodPrototype> mood) : BoundUserInterfaceMessage
{
    public readonly IntimacyStance Stance = stance;
    public readonly ProtoId<IntimacyMoodPrototype> Mood = mood;
}

[Serializable, NetSerializable]
public sealed class IntimacyVoiceMessage(ProtoId<IntimacyVoicePrototype> voice) : BoundUserInterfaceMessage
{
    public readonly ProtoId<IntimacyVoicePrototype> Voice = voice;
}

[Serializable, NetSerializable]
public sealed class IntimacyTurnPartnerMessage : BoundUserInterfaceMessage
{
}

/// <summary>
///     Finish the given way; with <see cref="Together"/>, suggest coming together instead.
/// </summary>
[Serializable, NetSerializable]
public sealed class IntimacyClimaxMessage(ProtoId<IntimacyFinishPrototype>? finish, bool together = false) : BoundUserInterfaceMessage
{
    public readonly ProtoId<IntimacyFinishPrototype>? Finish = finish;
    public readonly bool Together = together;
}

/// <summary>
///     Open the panel on someone else from this one: a group member, or someone who opened it on the viewer.
/// </summary>
[Serializable, NetSerializable]
public sealed class IntimacyLinkMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class IntimacyArrangeMessage(ProtoId<IntimacyArrangementPrototype> arrangement, List<NetEntity> cast)
    : BoundUserInterfaceMessage
{
    public readonly ProtoId<IntimacyArrangementPrototype> Arrangement = arrangement;
    public readonly List<NetEntity> Cast = cast;
}

[Serializable, NetSerializable]
public sealed class IntimacyGroupActivityMessage(ProtoId<IntimacyGroupActivityPrototype> activity) : BoundUserInterfaceMessage
{
    public readonly ProtoId<IntimacyGroupActivityPrototype> Activity = activity;
}

[Serializable, NetSerializable]
public sealed class IntimacyGroupRespondMessage(bool accept) : BoundUserInterfaceMessage
{
    public readonly bool Accept = accept;
}

[Serializable, NetSerializable]
public sealed class IntimacyGroupPaceMessage(IntimacyPace pace) : BoundUserInterfaceMessage
{
    public readonly IntimacyPace Pace = pace;
}

[Serializable, NetSerializable]
public sealed class IntimacyGroupStopMessage : BoundUserInterfaceMessage
{
}

/// <summary>
///     Leave the group arrangement: everyone eases back out of it.
/// </summary>
[Serializable, NetSerializable]
public sealed class IntimacyGroupLeaveMessage : BoundUserInterfaceMessage
{
}
