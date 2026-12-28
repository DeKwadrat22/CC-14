// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.Popups;
using Robust.Shared.Random;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     How deep. While a cock is inside one of the two (or in a mouth: the activity's anatomy lines say so with
///     <see cref="IntimacyAnatomyLines.Penetrator"/>), one of them decides how far it goes, and narration follows it.
///     Who decides: a dominant partner over one who isn't; otherwise the side of the position made for it (riding, on
///     top, behind, pinning: <see cref="IntimacyRole.DecidesDepth"/>); otherwise whoever leads. The other one can ask.
/// </summary>
/// <remarks>
///     Lines (all with <c>$user</c>, <c>$target</c> and both bodies), <c>[prefix]</c> being
///     <c>intimacy-activity-[activity]-[anatomy key]</c>:
///     running <c>[prefix]-[depth](-[cock feature])-N</c>, the partner's side <c>[prefix]-[depth]-partner-N</c>
///     (in these two the knot depth is called "tied": "[prefix]-knot" is about a knotted cock in general);
///     changing it <c>[prefix]-depth-[depth]-[giving|taking]-N</c>, <c>intimacy-depth-unknot-[role]-N</c>,
///     <c>intimacy-depth-[body|mouth]-[depth]-[role]-N</c>, <c>intimacy-depth-[deeper|shallower]-[role]-N</c>;
///     asking <c>intimacy-depth-ask-[depth]-[body|mouth]-[role]-N</c>, <c>intimacy-depth-ask-[deeper|shallower]-[role]-N</c>;
///     finishing <c>intimacy-finish-[finish]-[depth](-[amount])-N</c>, <c>intimacy-finish-depth-[kind]-[depth](-[amount])-N</c>;
///     climaxing <c>intimacy-climax-depth-[kind]-[depth]-[role]-N</c>. <c>giving</c>: the line's <c>$user</c> has the cock.
/// </remarks>
public sealed partial class IntimacySystem
{
    private static readonly TimeSpan DepthCooldown = TimeSpan.FromSeconds(1.2);
    private static readonly TimeSpan DepthAskCooldown = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     Chance a running line is about how deep it is rather than only the pace.
    /// </summary>
    private const float DepthLineChance = 0.5f;

    /// <summary>
    ///     Chance a finish or climax line is the one for this depth, when there is one.
    /// </summary>
    private const float DepthFinishChance = 0.5f;

    private const float DepthClimaxChance = 0.4f;

    private readonly record struct DepthInfo(
        EntityUid Penetrator,
        EntityUid Receiver,
        IntimacyPenetration Into,
        IntimacyAnatomyLines Lines);

    /// <summary>
    ///     Whether a cock is inside one of them in this activity, whose, and where it goes.
    /// </summary>
    private bool TryGetDepthInfo(Session session, RunningActivity running, out DepthInfo info)
    {
        info = default;
        if (AnatomyFor(session, running) is not { Penetrator: { } side } lines)
            return false;

        var penetrator = side == IntimacyActivitySide.Lead ? running.Lead : session.Other(running.Lead);
        info = new DepthInfo(penetrator, session.Other(penetrator), lines.Into, lines);
        return true;
    }

    /// <summary>
    ///     The depths that make sense: a knot only for a knotted cock, and never in a mouth.
    /// </summary>
    private List<IntimacyDepth> AvailableDepths(DepthInfo info)
    {
        var depths = new List<IntimacyDepth> { IntimacyDepth.Tip, IntimacyDepth.Shallow, IntimacyDepth.Deep, IntimacyDepth.Hilt };
        if (info.Into == IntimacyPenetration.Body && GenitalTags(info.Penetrator, IntimacyGenitalPart.Penis).Contains("knot"))
            depths.Add(IntimacyDepth.Knot);

        return depths;
    }

    /// <summary>
    ///     The running depth, fitted to what's possible now (no knot once the bodies don't allow one).
    /// </summary>
    private IntimacyDepth DepthOf(RunningActivity running, DepthInfo info)
    {
        if (!AvailableDepths(info).Contains(running.Depth))
            running.Depth = IntimacyDepth.Hilt;

        return running.Depth;
    }

    private IntimacyStance StanceOf(EntityUid uid)
    {
        return TryComp<IntimacyParticipantComponent>(uid, out var participant) ? participant.Stance : IntimacyStance.None;
    }

    /// <summary>
    ///     Who decides how deep, and why: "dominant", "position" (with the role's name) or "lead".
    /// </summary>
    private EntityUid DepthDecider(Session session, RunningActivity running, out string why, out LocId? role)
    {
        var lead = running.Lead;
        var partner = session.Other(lead);
        role = null;

        // A dominant partner is in charge of it, whatever the position.
        var leadDominant = StanceOf(lead) == IntimacyStance.Dominant;
        var partnerDominant = StanceOf(partner) == IntimacyStance.Dominant;
        if (leadDominant != partnerDominant)
        {
            why = "dominant";
            return leadDominant ? lead : partner;
        }

        // The rider, the one on top or behind.
        if (_proto.TryIndex(session.Position, out var position))
        {
            var leadRole = position.GetRole(session.RoleOf(lead));
            var partnerRole = position.GetRole(session.RoleOf(partner));
            if (leadRole.DecidesDepth != partnerRole.DecidesDepth)
            {
                why = "position";
                role = leadRole.DecidesDepth ? leadRole.Name : partnerRole.Name;
                return leadRole.DecidesDepth ? lead : partner;
            }
        }

        why = "lead";
        return lead;
    }

    /// <summary>
    ///     The depth's word in running lines: "tied" for a knot, since "[prefix]-knot" already means lines about a
    ///     knotted cock in general (any depth).
    /// </summary>
    private static string RunningDepthWord(IntimacyDepth depth)
    {
        return depth == IntimacyDepth.Knot ? "tied" : Key(depth);
    }

    private static string KindKey(IntimacyPenetration into)
    {
        return into == IntimacyPenetration.Mouth ? "mouth" : "body";
    }

    /// <summary>
    ///     "giving" when <paramref name="uid"/>'s cock is the one inside, "taking" otherwise.
    /// </summary>
    private static string DepthRole(DepthInfo info, EntityUid uid)
    {
        return uid == info.Penetrator ? "giving" : "taking";
    }

    private string DepthName(IntimacyDepth depth, IntimacyPenetration into)
    {
        var specific = $"intimacy-depth-name-{KindKey(into)}-{Key(depth)}";
        return Loc.GetString(_loc.HasString(specific) ? specific : $"intimacy-depth-name-{Key(depth)}");
    }

    private void OnSetDepth(EntityUid target, IntimacyPanelComponent comp, IntimacySetDepthMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session)
            || session.Activity is not { } running
            || !TryGetDepthInfo(session, running, out var info)
            || !AvailableDepths(info).Contains(msg.Depth))
        {
            return;
        }

        var current = DepthOf(running, info);
        if (msg.Depth == current)
            return;

        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        if (now < me.NextDepth)
            return;

        var decider = DepthDecider(session, running, out _, out _);
        if (actor != decider)
        {
            me.NextDepth = now + DepthAskCooldown;
            AskDepth(session, info, actor, decider, current, msg.Depth);

            // Asked of someone who says yes to everything: they give it.
            if (AutoAccepts(decider))
                SetDepth(session, running, info, decider, current, msg.Depth);

            return;
        }

        me.NextDepth = now + DepthCooldown;
        SetDepth(session, running, info, actor, current, msg.Depth);
    }

    private void SetDepth(Session session, RunningActivity running, DepthInfo info, EntityUid decider,
        IntimacyDepth current, IntimacyDepth depth)
    {
        running.Depth = depth;
        running.NextLine = _timing.CurTime + TimeSpan.FromSeconds(3);
        NarrateDepthChange(session, running, info, decider, current, depth);
        RefreshBoth(session);

        _adminLog.Add(LogType.Intimacy, LogImpact.Low,
            $"{ToPrettyString(decider):player} set the depth to {depth} with {ToPrettyString(session.Other(decider)):player}");
    }

    private void NarrateDepthChange(Session session, RunningActivity running, DepthInfo info, EntityUid decider,
        IntimacyDepth from, IntimacyDepth to)
    {
        var role = DepthRole(info, decider);
        var depth = Key(to);
        var keys = new List<string>(4);

        // Pulling a knot free is its own moment.
        if (from == IntimacyDepth.Knot)
            keys.Add($"intimacy-depth-unknot-{role}");

        keys.Add($"intimacy-activity-{Key(running.Id.Id)}-{info.Lines.Key}-depth-{depth}-{role}");
        keys.Add($"intimacy-depth-{KindKey(info.Into)}-{depth}-{role}");
        keys.Add($"intimacy-depth-{(to > from ? "deeper" : "shallower")}-{role}");
        Narrate(session, decider, PickLine(keys, PairArgs(decider, session.Other(decider))));
    }

    /// <summary>
    ///     The one who doesn't decide asks for it: a begged "deeper", a breathless "easy". The other one gets a
    ///     popup, the room the line.
    /// </summary>
    private void AskDepth(Session session, DepthInfo info, EntityUid asker, EntityUid decider, IntimacyDepth current,
        IntimacyDepth wanted)
    {
        var role = DepthRole(info, asker);
        var keys = new[]
        {
            $"intimacy-depth-ask-{Key(wanted)}-{KindKey(info.Into)}-{role}",
            $"intimacy-depth-ask-{(wanted > current ? "deeper" : "shallower")}-{role}",
        };

        Narrate(session, asker, PickLine(keys, PairArgs(asker, decider)));
        PopupTo(Loc.GetString("intimacy-ui-depth-ask-popup", ("user", Ident(asker)),
                ("depth", DepthName(wanted, info.Into))),
            decider, decider, PopupType.Medium);
    }

    /// <summary>
    ///     Running-line keys for the current depth, most specific first: by a feature of the cock now and then
    ///     ("-hilt-huge"), then the depth itself. Empty when it isn't about depth this time.
    /// </summary>
    private List<string> DepthLineKeys(Session session, RunningActivity running, string anatomyId, bool partnerLine)
    {
        var keys = new List<string>(4);
        if (!TryGetDepthInfo(session, running, out var info) || !_random.Prob(DepthLineChance))
            return keys;

        var depthKey = $"intimacy-activity-{anatomyId}-{RunningDepthWord(DepthOf(running, info))}";
        if (partnerLine)
        {
            keys.Add($"{depthKey}-partner");
            return keys;
        }

        if (_random.Prob(0.5f))
        {
            var features = new List<string>(GenitalTags(info.Penetrator, IntimacyGenitalPart.Penis));
            _random.Shuffle(features);
            foreach (var feature in features)
            {
                keys.Add($"{depthKey}-{feature}");
            }
        }

        keys.Add(depthKey);
        return keys;
    }

    /// <summary>
    ///     How much hotter a beat runs at this depth: reactions come a little more often, and stronger.
    /// </summary>
    private float DepthHeat(Session session, RunningActivity running)
    {
        if (!TryGetDepthInfo(session, running, out var info))
            return 0f;

        return DepthOf(running, info) switch
        {
            IntimacyDepth.Tip => -0.05f,
            IntimacyDepth.Deep => 0.08f,
            IntimacyDepth.Hilt => 0.15f,
            IntimacyDepth.Knot => 0.2f,
            _ => 0f,
        };
    }

    /// <summary>
    ///     Finish keys for coming at this depth, for the one whose cock it is, when it ends up inside (or in the
    ///     mouth it's in): "intimacy-finish-creampie-hilt-large", "intimacy-finish-depth-body-knot".
    /// </summary>
    private void AddDepthFinishKeys(List<string> keys, string id, IntimacyFinishPrototype finish, Session session,
        EntityUid actor, string? amount)
    {
        if (session.Activity is not { } running
            || !TryGetDepthInfo(session, running, out var info)
            || info.Penetrator != actor
            || !_random.Prob(DepthFinishChance))
        {
            return;
        }

        var fits = info.Into == IntimacyPenetration.Body
            ? finish.Release == IntimacyRelease.Inside
            : finish.Release == IntimacyRelease.Mouth;
        if (!fits)
            return;

        var depth = Key(DepthOf(running, info));
        var kind = KindKey(info.Into);
        if (amount != null)
            keys.Add($"{id}-{depth}-{amount}");

        keys.Add($"{id}-{depth}");
        if (amount != null)
            keys.Add($"intimacy-finish-depth-{kind}-{depth}-{amount}");

        keys.Add($"intimacy-finish-depth-{kind}-{depth}");
    }

    /// <summary>
    ///     A climax line for coming while it's this deep, either side of it.
    /// </summary>
    private void AddDepthClimaxKeys(List<string> keys, Session session, EntityUid actor)
    {
        if (session.Activity is not { } running
            || !TryGetDepthInfo(session, running, out var info)
            || !_random.Prob(DepthClimaxChance))
        {
            return;
        }

        keys.Add($"intimacy-climax-depth-{KindKey(info.Into)}-{Key(DepthOf(running, info))}-{DepthRole(info, actor)}");
    }

    /// <summary>
    ///     The depth part of the panel's running activity: where it is, what's possible, who decides and why.
    /// </summary>
    private void FillDepthState(Session session, RunningActivity running, EntityUid viewer, IntimacyRunningActivity state)
    {
        if (!TryGetDepthInfo(session, running, out var info))
            return;

        state.Depth = DepthOf(running, info);
        state.Depths = AvailableDepths(info);
        state.DepthMouth = info.Into == IntimacyPenetration.Mouth;

        var decider = DepthDecider(session, running, out var why, out var role);
        state.IDecideDepth = decider == viewer;

        // "You decide how deep: you're the one on top." / "Alex decides how deep as the one on top."
        var key = $"intimacy-ui-depth-{(state.IDecideDepth ? "you" : "other")}-{why}";
        state.DepthText = Loc.GetString(key,
            ("name", Identity.Name(decider, EntityManager, viewer)),
            ("role", role is { } roleName ? Loc.GetString(roleName) : string.Empty));
    }
}
