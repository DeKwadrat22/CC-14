// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.Database;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Positions and activities. Both need the partner's yes: one side proposes, the other accepts or declines.
///     While an activity runs it narrates itself at its pace and plays its rhythm.
/// </summary>
public sealed partial class IntimacySystem
{
    private static readonly TimeSpan ProposalCooldown = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FirstActivityLine = TimeSpan.FromSeconds(3.5);

    private void OnProposePosition(EntityUid target, IntimacyPanelComponent comp, IntimacyProposePositionMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session)
            || !Enum.IsDefined(msg.Role)
            || !_proto.TryIndex(msg.Position, out var position)
            || !CanPropose(session, actor))
        {
            return;
        }

        var role = position.Symmetric ? IntimacyRoleSlot.A : msg.Role;
        if (position.GroupOnly || position.ID == session.Position && (position.Symmetric || session.RoleOf(actor) == role))
            return;

        if ((ArrangementLock(session) ?? PostureConflict(session, position, role, actor)
             ?? PositionBlocked(position, role, actor, target)) is { } blocked)
        {
            PopupTo(blocked, actor, actor, PopupType.SmallCaution);
            return;
        }

        session.Pending = new Proposal
        {
            Kind = IntimacyProposalKind.Position,
            Id = position.ID,
            From = actor,
            FromRole = role,
            Expires = _timing.CurTime + ProposalLifetime,
        };

        if (AutoAccepts(target))
        {
            TellAutoAccepted(target, Loc.GetString(position.Name));
            AcceptPending(session, target);
            return;
        }

        PopupTo(Loc.GetString("intimacy-proposal-popup", ("user", Ident(actor)), ("what", Loc.GetString(position.Name))),
            target, target, PopupType.Medium);

        RefreshBoth(session);
    }

    private void OnProposeActivity(EntityUid target, IntimacyPanelComponent comp, IntimacyProposeActivityMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session)
            || !_proto.TryIndex(msg.Activity, out var activity)
            || !CanPropose(session, actor))
        {
            return;
        }

        var link = ActivityLink(session, activity);
        if (link == null)
            return;

        // A version for particular bodies has to be one these two can do.
        var variant = msg.Variant;
        if (variant != null && !ActivityVariants(activity, actor, target).Any(v => v.Key == variant))
            return;

        if ((ActivityGroupBlocked(session) ?? ActivityBlocked(session, link, actor, GetView(actor, target, session))) is { } blocked)
        {
            PopupTo(blocked, actor, actor, PopupType.SmallCaution);
            return;
        }

        session.Pending = new Proposal
        {
            Kind = IntimacyProposalKind.Activity,
            Id = activity.ID,
            From = actor,
            Variant = variant,
            Expires = _timing.CurTime + ProposalLifetime,
        };

        if (AutoAccepts(target))
        {
            TellAutoAccepted(target, Loc.GetString(activity.Name));
            AcceptPending(session, target);
            return;
        }

        PopupTo(Loc.GetString("intimacy-proposal-popup", ("user", Ident(actor)), ("what", Loc.GetString(activity.Name))),
            target, target, PopupType.Medium);

        RefreshBoth(session);
    }

    /// <summary>
    ///     One proposal at a time, and not too many in a row to the same partner. A click that can't do anything says
    ///     why instead of doing nothing.
    /// </summary>
    private bool CanPropose(Session session, EntityUid actor)
    {
        if (session.Pending is { } pending && pending.From != actor)
        {
            PopupTo(Loc.GetString("intimacy-proposal-answer-first"), actor, actor, PopupType.SmallCaution);
            return false;
        }

        var now = _timing.CurTime;
        if (session.NextProposal.TryGetValue(actor, out var next) && now < next)
        {
            PopupTo(Loc.GetString("intimacy-proposal-too-soon"), actor, actor, PopupType.SmallCaution);
            return false;
        }

        session.NextProposal[actor] = now + ProposalCooldown;
        return true;
    }

    private void OnRespond(EntityUid target, IntimacyPanelComponent comp, IntimacyRespondMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session) || session.Pending is not { } pending)
            return;

        // The proposer can only take it back.
        if (pending.From == actor)
        {
            if (!msg.Accept)
            {
                session.Pending = null;
                RefreshBoth(session);
            }

            return;
        }

        if (!msg.Accept)
        {
            session.Pending = null;
            PopupTo(Loc.GetString("intimacy-proposal-declined", ("target", Ident(actor))),
                pending.From, pending.From, PopupType.Medium);
            RefreshBoth(session);
            return;
        }

        AcceptPending(session, actor, msg.Finish);
    }

    /// <summary>
    ///     <paramref name="actor"/> says yes to what their partner suggested (by answering, or ahead of time with
    ///     auto-accept on). Saying yes to coming together can pick how they finish (<paramref name="finish"/>).
    /// </summary>
    private void AcceptPending(Session session, EntityUid actor, ProtoId<IntimacyFinishPrototype>? finish = null)
    {
        if (session.Pending is not { } pending || pending.From == actor)
            return;

        session.Pending = null;

        switch (pending.Kind)
        {
            case IntimacyProposalKind.Position when _proto.TryIndex<IntimacyPositionPrototype>(pending.Id, out var position):
                // Things may have changed while the proposal waited (someone stood up from their chair).
                if ((ArrangementLock(session) ?? PostureConflict(session, position, pending.FromRole, pending.From)
                     ?? PositionBlocked(position, pending.FromRole, pending.From, actor)) is { } blocked)
                {
                    PopupTo(blocked, actor, actor, PopupType.SmallCaution);
                    PopupTo(blocked, pending.From, pending.From, PopupType.SmallCaution);
                    break;
                }

                var roleA = pending.FromRole == IntimacyRoleSlot.A ? pending.From : actor;
                ApplyPosition(session, position, roleA);
                break;

            case IntimacyProposalKind.Activity when _proto.TryIndex<IntimacyActivityPrototype>(pending.Id, out var activity):
                var link = ActivityLink(session, activity);
                if (link == null)
                    break;

                // Things may have changed while the proposal waited (clothes went back on).
                if ((ActivityGroupBlocked(session)
                     ?? ActivityBlocked(session, link, pending.From, GetView(pending.From, actor, session))) is { } activityBlocked)
                {
                    PopupTo(activityBlocked, pending.From, pending.From, PopupType.SmallCaution);
                    break;
                }

                StartActivity(session, activity, pending.From, pending.Variant);
                break;

            case IntimacyProposalKind.ClimaxTogether:
                ClimaxTogether(session, pending.From, actor, pending.Id, finish);
                break;
        }

        RefreshBoth(session);
    }

    private void OnLeavePosition(EntityUid target, IntimacyPanelComponent comp, IntimacyLeavePositionMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session))
            return;

        // In a group arrangement, easing out means the whole group does.
        if (ArrangementLock(session) != null)
        {
            LeaveArrangement(actor);
            return;
        }

        if (session.Position == DefaultPosition())
            return;

        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        if (now < me.NextProposal)
            return;

        me.NextProposal = now + ProposalCooldown;

        // Easing out of a position needs nobody's permission.
        ApplyPosition(session, _proto.Index(DefaultPosition()), actor);
        RefreshBoth(session);
    }

    private void ApplyPosition(Session session, IntimacyPositionPrototype position, EntityUid roleA)
    {
        var roleB = session.Other(roleA);
        session.Position = position.ID;
        session.RoleA = roleA;

        var posA = XformSystem.GetWorldPosition(roleA);
        var posB = XformSystem.GetWorldPosition(roleB);
        var aToB = posB - posA;
        if (aToB.LengthSquared() > 0.0001f)
        {
            switch (position.Facing)
            {
                case IntimacyFacing.FaceEachOther:
                    _rotate.TryFaceAngle(roleA, Angle.FromWorldVec(aToB));
                    _rotate.TryFaceAngle(roleB, Angle.FromWorldVec(-aToB));
                    break;
                case IntimacyFacing.ABehindB:
                    _rotate.TryFaceAngle(roleA, Angle.FromWorldVec(aToB));
                    _rotate.TryFaceAngle(roleB, Angle.FromWorldVec(aToB));
                    break;
            }
        }

        SetPosture(session, roleA, position.GetRole(IntimacyRoleSlot.A).Posture);
        SetPosture(session, roleB, position.GetRole(IntimacyRoleSlot.B).Posture);

        // How side A compares to side B decides how it plays out: scooped up or climbed into, pinned or perched.
        var posKey = $"intimacy-pos-{Key(position.ID)}";
        var keys = new List<string>(8);
        var sizeWords = SizeWords(roleA, roleB, position.SizeBy, BothStanding(session));
        if (RollSize(sizeWords, SizePositionChance))
            keys.AddRange(SizeKeys(posKey, sizeWords));

        keys.Add(posKey);
        Narrate(session, roleA, PickLine(keys, PositionArgs(roleA, roleB)));

        // What they were doing carries on if it still works here (oral wherever a mouth still reaches); otherwise it
        // ends, and says so.
        if (session.Activity is { Group: null } running && !ActivityStillFits(session, running))
            StopActivity(session, null);

        ApplyEffects(position.Effects, roleA, roleB);
        var changedA = new IntimacyPositionChangedEvent(roleB, position.ID, IntimacyRoleSlot.A);
        RaiseLocalEvent(roleA, ref changedA);
        var changedB = new IntimacyPositionChangedEvent(roleA, position.ID, IntimacyRoleSlot.B);
        RaiseLocalEvent(roleB, ref changedB);

        _adminLog.Add(LogType.Intimacy, LogImpact.Low,
            $"{ToPrettyString(roleA):player} and {ToPrettyString(roleB):player} moved into {position.ID}");
    }

    /// <summary>
    ///     Whether a running activity can go on in the session's current position: the position offers it, or it goes
    ///     wherever the reach is right and the lead still has that reach.
    /// </summary>
    private bool ActivityStillFits(Session session, RunningActivity running)
    {
        if (!_proto.TryIndex(running.Id, out var activity))
            return false;

        if (_proto.Index(session.Position).Activities.Any(l => l.Activity == running.Id))
            return true;

        return activity.AnyPosition is { } need && ReachesForActivity(session, running.Lead, session.Other(running.Lead), need);
    }

    /// <summary>
    ///     Lies a partner down for lying positions, and stands them back up afterwards if this session laid them
    ///     down. Anyone knocked down for another reason stays down.
    /// </summary>
    private void SetPosture(Session session, EntityUid uid, IntimacyPosture posture)
    {
        if (posture == IntimacyPosture.Lying)
        {
            if (_standing.IsDown(uid))
                return;

            if (_standing.Down(uid, playSound: false, dropHeldItems: false))
                session.LaidDown.Add(uid);

            return;
        }

        if (session.LaidDown.Remove(uid))
            _standing.Stand(uid);
    }

    private void StartActivity(
        Session session,
        IntimacyActivityPrototype activity,
        EntityUid lead,
        string? variant = null,
        GroupRunning? group = null)
    {
        var now = _timing.CurTime;
        var running = new RunningActivity
        {
            Id = activity.ID,
            Lead = lead,
            Pace = activity.Paces.Count > 0 ? activity.Paces[0] : IntimacyPace.Slow,
            NextLine = now + FirstActivityLine,
            NextBeat = now + TimeSpan.FromSeconds(0.8),
            Variant = variant,
            Group = group,
        };

        if (group != null)
            running.Pace = FitPace(activity, group.Pace);

        session.Activity = running;

        var partner = session.Other(lead);

        // A group activity narrates its own start, for everyone at once.
        if (group == null)
        {
            var startKey = $"intimacy-activity-{Key(activity.ID)}-start";
            var keys = new List<string>(8);

            // Lines for these two bodies first ("intimacy-activity-oral-penis-start").
            if (AnatomyFor(session, running) is { } anatomy)
                keys.Add($"intimacy-activity-{Key(activity.ID)}-{anatomy.Key}-start");

            var sizeWords = SizeWords(lead, partner, activity.SizeBy, BothStanding(session));
            if (RollSize(sizeWords, SizeActivityStartChance))
                keys.AddRange(SizeKeys(startKey, sizeWords));

            keys.Add(startKey);
            Narrate(session, lead, PickLine(keys, ActivityArgs(lead, partner)));
        }

        var startedLead = new IntimacyActivityStartedEvent(partner, activity.ID, true);
        RaiseLocalEvent(lead, ref startedLead);
        var startedPartner = new IntimacyActivityStartedEvent(lead, activity.ID, false);
        RaiseLocalEvent(partner, ref startedPartner);

        _adminLog.Add(LogType.Intimacy, LogImpact.Low,
            $"{ToPrettyString(lead):player} started {activity.ID} with {ToPrettyString(partner):player}");
    }

    private void StopActivity(Session session, EntityUid? by, bool silent = false)
    {
        if (session.Activity is not { } running)
            return;

        session.Activity = null;

        // One link of a group activity dropping out: the group decides whether the rest goes on.
        if (running.Group is { } group)
            OnGroupLinkStopped(group, session);

        foreach (var uid in new[] { session.First, session.Second })
        {
            if (TerminatingOrDeleted(uid))
                continue;

            var stopped = new IntimacyActivityStoppedEvent(session.Other(uid), running.Id);
            RaiseLocalEvent(uid, ref stopped);
        }

        if (silent)
            return;

        var user = by ?? running.Lead;
        var stopKeys = new List<string>(3);
        if (AnatomyFor(session, running) is { } anatomy)
        {
            stopKeys.Add($"intimacy-activity-{Key(running.Id.Id)}-{anatomy.Key}-stop");
        }

        stopKeys.Add($"intimacy-activity-{Key(running.Id.Id)}-stop");
        stopKeys.Add("intimacy-activity-stop");
        Narrate(session, user, PickLine(stopKeys, ActivityArgs(user, session.Other(user))));
    }

    private void OnStopActivity(EntityUid target, IntimacyPanelComponent comp, IntimacyStopActivityMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session) || session.Activity is not { } running)
            return;

        // Part of something the whole group does: stopping it stops it for everyone.
        if (running.Group is { } group && _groupOf.TryGetValue(actor, out var actorGroup))
        {
            StopGroupActivity(actorGroup, actor, group);
            return;
        }

        StopActivity(session, actor);
        RefreshBoth(session);
    }

    private void OnSetPace(EntityUid target, IntimacyPanelComponent comp, IntimacySetPaceMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session)
            || session.Activity is not { } running
            || running.Pace == msg.Pace
            || !_proto.TryIndex(running.Id, out var activity)
            || !activity.Paces.Contains(msg.Pace))
        {
            return;
        }

        if (running.Group != null)
        {
            SetGroupPace(actor, msg.Pace);
            return;
        }

        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        if (now < me.NextProposal)
            return;

        me.NextProposal = now + TimeSpan.FromSeconds(1);

        var faster = msg.Pace > running.Pace;
        running.Pace = msg.Pace;
        running.NextLine = now + TimeSpan.FromSeconds(3);

        Narrate(session, actor, PickLine(new[] { $"intimacy-pace-{Key(msg.Pace)}", faster ? "intimacy-pace-faster" : "intimacy-pace-slower" },
            PairArgs(actor, target)));

        RefreshBoth(session);
    }

    private void TickActivity(Session session, RunningActivity running, TimeSpan now)
    {
        if (!_proto.TryIndex(running.Id, out var activity))
        {
            session.Activity = null;
            return;
        }

        var lead = running.Lead;
        var partner = session.Other(lead);

        // Several beats at once in a group would drown each other out: they play a little quieter.
        if (activity.BeatSound != null && now >= running.NextBeat)
        {
            var volume = activity.Pick(activity.BeatVolumes, running.Pace, -8f) - (running.Group != null ? 3f : 0f);
            _audio.PlayPvs(activity.BeatSound, partner,
                AudioParams.Default.WithVolume(volume).WithMaxDistance(9f).WithVariation(0.06f));

            var interval = activity.Pick(activity.BeatIntervals, running.Pace, 1f);
            running.NextBeat = now + TimeSpan.FromSeconds(interval * _random.NextFloat(0.9f, 1.1f));
        }

        if (now < running.NextLine)
            return;

        // Several activities at once (a group, or someone with two partners) take turns talking, so the chat isn't
        // flooded: each one speaks less often the more there are.
        var concurrent = Math.Max(1, ConcurrentActivities(session));
        var lineInterval = activity.Pick(activity.LineIntervals, running.Pace, 8f) * concurrent;
        running.NextLine = now + TimeSpan.FromSeconds(lineInterval * _random.NextFloat(0.85f, 1.2f));

        // Clothes went back on, or a body changed: it can't go on like this.
        if (ActivityRequirementsBlocked(activity, lead, partner, lead) is { } gone)
        {
            PopupTo(gone, lead, lead, PopupType.SmallCaution);
            PopupTo(ActivityRequirementsBlocked(activity, lead, partner, partner) ?? gone, partner, partner, PopupType.SmallCaution);
            StopActivity(session, null);
            RefreshBoth(session);
            return;
        }

        // In a group activity the group decides when each link speaks (TickGroupActivity).
        if (running.Group != null)
            return;

        ActivityLine(session, running, activity);
    }

    /// <summary>
    ///     One narrated beat of a running activity: a line from the lead or a reaction from the partner, reactions
    ///     and tick effects.
    /// </summary>
    private void ActivityLine(Session session, RunningActivity running, IntimacyActivityPrototype activity)
    {
        var lead = running.Lead;
        var partner = session.Other(lead);
        var id = Key(activity.ID);
        var anatomy = AnatomyFor(session, running);
        var anatomyId = anatomy != null ? $"{id}-{anatomy.Key}" : null;
        var keys = new List<string>(12);
        var speaker = lead;
        var other = partner;
        var partnerLine = false;

        var roll = _random.NextFloat();
        if (roll < 0.22f && StanceKey(lead) is { } stance
            && (anatomyId != null && HasLines($"intimacy-activity-{anatomyId}-{stance}") || HasLines($"intimacy-activity-{id}-{stance}")))
        {
            if (anatomyId != null)
                keys.Add($"intimacy-activity-{anatomyId}-{stance}");

            keys.Add($"intimacy-activity-{id}-{stance}");
        }
        else if (roll < 0.47f
                 && (anatomyId != null && HasLines($"intimacy-activity-{anatomyId}-partner") || HasLines($"intimacy-activity-{id}-partner")))
        {
            partnerLine = true;
            speaker = partner;
            other = lead;
        }
        else if (anatomy != null && _random.Prob(GenitalActivityLineChance))
        {
            // The genitals it's all about: a knot, a sheath, how big.
            foreach (var featureKey in AnatomyFeatureKeys($"intimacy-activity-{anatomyId}", anatomy, lead, partner))
            {
                if (HasLines(featureKey))
                    keys.Add(featureKey);
            }
        }
        else if (_random.Prob(SpeciesActivityChance))
        {
            // The body it's all about: the partner's footpaws for a foot rub, the lead's own for footplay.
            var body = activity.AnatomyOf == IntimacyActivitySide.Lead ? lead : partner;
            foreach (var tagKey in TagKeys($"intimacy-activity-{id}", AnatomyTags(body)))
            {
                if (HasLines(tagKey))
                    keys.Add(tagKey);
            }
        }

        // How the one the line is about compares to the other.
        if (keys.Count == 0)
        {
            var sizeWords = SizeWords(speaker, other, activity.SizeBy, BothStanding(session));
            if (RollSize(sizeWords, SizeActivityChance, cap: 0.85f))
                keys.AddRange(SizeKeys(partnerLine ? $"intimacy-activity-{id}-partner" : $"intimacy-activity-{id}", sizeWords));
        }

        if (partnerLine)
        {
            if (anatomyId != null)
            {
                // How it feels at this depth, now and then ("intimacy-activity-ride-vaginal-hilt-partner").
                keys.AddRange(DepthLineKeys(session, running, anatomyId, partnerLine: true));
                keys.Add($"intimacy-activity-{anatomyId}-partner");
            }

            keys.Add($"intimacy-activity-{id}-partner");
        }
        else
        {
            if (anatomyId != null)
            {
                // About half the time it's about how deep it goes ("intimacy-activity-anal-penis-hilt").
                if (keys.Count == 0)
                    keys.AddRange(DepthLineKeys(session, running, anatomyId, partnerLine: false));

                keys.Add($"intimacy-activity-{anatomyId}-{Key(running.Pace)}");
                keys.Add($"intimacy-activity-{anatomyId}");
            }

            keys.Add($"intimacy-activity-{id}-{Key(running.Pace)}");
            keys.Add($"intimacy-activity-{id}");
        }

        Narrate(session, speaker, PickLine(keys, ActivityArgs(speaker, other)));

        if (activity.LineSound != null && _random.Prob(activity.LineSoundChance))
            _audio.PlayPvs(activity.LineSound, partner, ActionSoundParams);

        ApplyEffects(activity.TickEffects, lead, partner);
        var tickLead = new IntimacyActivityTickEvent(partner, activity.ID, running.Pace, true);
        RaiseLocalEvent(lead, ref tickLead);
        var tickPartner = new IntimacyActivityTickEvent(lead, activity.ID, running.Pace, false);
        RaiseLocalEvent(partner, ref tickPartner);

        // A hook may have ended the session or stopped the activity.
        if (session.Ended || session.Activity != running)
            return;

        // Deeper runs hotter: reactions come a little more often, and stronger.
        var depthHeat = DepthHeat(session, running);
        var chance = activity.Pick(activity.ReactionChances, running.Pace, 0.4f) + depthHeat * 0.5f;
        var heat = 0.3f + 0.15f * (int) running.Pace + depthHeat;

        if (_random.Prob(chance))
        {
            React(session, partner, lead, PickFeeling(partner, null, IntimacyFirmness.Firm, activity.Feeling), heat,
                null, _random.Prob(0.3f));
        }

        if (_random.Prob(chance * (activity.Mutual ? 1f : 0.55f)))
        {
            React(session, lead, partner, PickFeeling(lead, null, IntimacyFirmness.Firm, activity.Feeling), heat,
                null, _random.Prob(0.2f));
        }
    }
}
