// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._ClawCommand.Lewd;
using Content.Shared._ClawCommand.CCVar;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.Chemistry.Components;
using Content.Shared.Database;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Climaxing, and where it goes. The ways to finish (<see cref="IntimacyFinishPrototype"/>) on offer depend on
///     what the two are doing, who leads it, their bodies and what the position lets the one finishing reach. How
///     much there is comes from the character's own reservoir (<see cref="LewdReservoirSystem"/>), and it goes where
///     the finish says: inside the partner (where it stays and slowly leaks), in their mouth (swallowed, the rest
///     spilling over), over them (marking them for a while, dripping to the floor when there's a lot) or on oneself.
/// </summary>
public sealed partial class IntimacySystem
{
    [Dependency] private LewdMessSystem _mess = default!;

    /// <summary>
    ///     Only against double clicks and chat spam: clicks this soon after a climax are ignored, silently. The finish
    ///     buttons stay where they are.
    /// </summary>
    private static readonly TimeSpan ClimaxClickGuard = TimeSpan.FromSeconds(1.5);

    /// <summary>
    ///     What a mouth takes before the rest spills over.
    /// </summary>
    private const float SwallowLimit = 5f;

    /// <summary>
    ///     From this much on, a mouthful can make them sputter.
    /// </summary>
    private const float GagAmount = 8f;

    /// <summary>
    ///     From this much on, some of what lands on someone runs down onto the floor.
    /// </summary>
    private const float DripAmount = 5f;

    /// <summary>
    ///     From this much on, it drenches them and most of it ends up on the floor.
    /// </summary>
    private const float DrenchAmount = 12f;

    private List<IntimacyFinishPrototype>? _finishes;

    private List<IntimacyFinishPrototype> Finishes =>
        _finishes ??= _proto.EnumeratePrototypes<IntimacyFinishPrototype>().OrderBy(f => f.Order).ThenBy(f => f.ID).ToList();

    private void OnClimax(EntityUid target, IntimacyPanelComponent comp, IntimacyClimaxMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session))
            return;

        if (ClimaxBlocked(session, actor) is { } blocked)
        {
            PopupTo(blocked, actor, actor, PopupType.SmallCaution);
            return;
        }

        if (TryComp<IntimacyParticipantComponent>(actor, out var participant) && participant.NextClimax > _timing.CurTime)
            return;

        var finish = msg.Finish is { } id && _proto.TryIndex(id, out var chosen) ? chosen : DefaultFinish(session, actor);
        if (finish == null || !AvailableFinishes(session, actor).Contains(finish))
            return;

        if (!msg.Together)
        {
            DoClimax(session, actor, finish);
            RefreshBoth(session);
            return;
        }

        if (!CanPropose(session, actor))
            return;

        if (ClimaxBlocked(session, target) is { } theirs)
        {
            PopupTo(theirs, actor, actor, PopupType.SmallCaution);
            return;
        }

        session.Pending = new Proposal
        {
            Kind = IntimacyProposalKind.ClimaxTogether,
            Id = finish.ID,
            From = actor,
            Expires = _timing.CurTime + TimeSpan.FromSeconds(20),
        };

        if (AutoAccepts(target))
        {
            TellAutoAccepted(target, Loc.GetString("intimacy-auto-accepted-together", ("user", Ident(actor))));
            AcceptPending(session, target);
            return;
        }

        PopupTo(Loc.GetString("intimacy-together-popup", ("user", Ident(actor))), target, target, PopupType.Medium);
        RefreshBoth(session);
    }

    /// <summary>
    ///     The partner said yes to coming together: both finish at once, the proposer the way they chose, the partner
    ///     the way they picked when saying yes (<paramref name="partnerFinish"/>), else the first way open to them.
    /// </summary>
    private void ClimaxTogether(Session session, EntityUid proposer, EntityUid partner, string finishId,
        ProtoId<IntimacyFinishPrototype>? partnerFinish = null)
    {
        if (ClimaxBlocked(session, proposer) is { } blocked || ClimaxBlocked(session, partner) is { } theirs)
            return;

        var available = AvailableFinishes(session, proposer);
        var mine = _proto.TryIndex<IntimacyFinishPrototype>(finishId, out var chosen) && available.Contains(chosen)
            ? chosen
            : DefaultFinish(session, proposer);

        // Coming together means letting go: holding back at the edge isn't one of the choices.
        var other = partnerFinish is { } picked
                    && _proto.TryIndex(picked, out var pickedProto)
                    && pickedProto.Release != IntimacyRelease.None
                    && AvailableFinishes(session, partner).Contains(pickedProto)
            ? pickedProto
            : DefaultFinish(session, partner);
        if (mine == null || other == null)
            return;

        Narrate(session, proposer, PickLine(new[] { "intimacy-climax-together" }, PairArgs(proposer, partner)));
        DoClimax(session, proposer, mine, together: true);
        DoClimax(session, partner, other, together: true);
    }

    /// <summary>
    ///     Why <paramref name="uid"/> can't climax right now, or null.
    /// </summary>
    private string? ClimaxBlocked(Session session, EntityUid uid)
    {
        if (session.Activity is not { } running
            || !_proto.TryIndex(running.Id, out var activity)
            || !activity.Climax)
        {
            return Loc.GetString("intimacy-blocked-climax-activity");
        }

        // A server can still set a real recovery time (ic.intimacy_climax_cooldown); by default there is none.
        if (Cfg.GetCVar(ClawCCVars.IntimacyClimaxCooldown) > 0f
            && TryComp<IntimacyParticipantComponent>(uid, out var participant)
            && participant.NextClimax > _timing.CurTime)
        {
            return Loc.GetString("intimacy-blocked-climax-recovering");
        }

        return null;
    }

    /// <summary>
    ///     The ways <paramref name="uid"/> can finish with their partner in this session right now.
    /// </summary>
    private List<IntimacyFinishPrototype> AvailableFinishes(Session session, EntityUid uid)
    {
        var result = new List<IntimacyFinishPrototype>();
        if (session.Activity is not { } running || !_proto.TryIndex(running.Id, out var activity))
            return result;

        var partner = session.Other(uid);
        var leading = running.Lead == uid || activity.Mutual;
        var following = running.Lead != uid || activity.Mutual;
        var anatomy = AnatomyFor(session, running)?.Key;
        var reach = GetReach(GetRole(session, uid), GetView(uid, partner, session));
        var tier = StandingHeightTier(session, uid, partner);

        foreach (var finish in Finishes)
        {
            if (!HasAllGenitals(uid, finish.Own) || !HasAllGenitals(partner, finish.PartnerParts)
                || finish.PartnerLacks.Any(part => HasGenital(partner, part)))
            {
                continue;
            }

            if (finish.Tags.Count > 0
                && (finish.Own.Count == 0 || !finish.Tags.All(GenitalTags(uid, finish.Own[0]).Contains)))
            {
                continue;
            }

            if (finish.Activities.Count > 0 && !finish.Activities.Contains(running.Id))
                continue;

            if (finish.Anatomy.Count > 0 && (anatomy == null || !finish.Anatomy.Contains(anatomy)))
                continue;

            if (finish.Role == IntimacyFinishRole.Lead && !leading || finish.Role == IntimacyFinishRole.Partner && !following)
                continue;

            if (finish.Zone is { } zoneId)
            {
                if (!_proto.TryIndex(zoneId, out var zone) || !ZonePresent(zone, partner))
                    continue;

                // It has to be somewhere they can reach from where they are: over a back from behind, over a chest
                // from on top, a face from above it.
                if (finish.NeedsReach && (reach == null || !ReachesAny(reach, zone, tier)))
                    continue;
            }

            result.Add(finish);
        }

        return result;
    }

    private static bool ReachesAny(IntimacyReach reach, IntimacyZonePrototype zone, int tier)
    {
        foreach (var means in Enum.GetValues<IntimacyMeans>())
        {
            if (Reaches(reach, means, zone, tier))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The first way to finish that lets go (holding back doesn't count), for coming together.
    /// </summary>
    private IntimacyFinishPrototype? DefaultFinish(Session session, EntityUid uid)
    {
        return AvailableFinishes(session, uid).FirstOrDefault(f => f.Release != IntimacyRelease.None);
    }

    private void DoClimax(Session session, EntityUid actor, IntimacyFinishPrototype finish, bool together = false)
    {
        var target = session.Other(actor);
        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        session.Climax = new LastClimax(actor, finish.ID, now);

        // Holding back: right at the edge and no further. Nothing comes out, and they're ready again soon.
        if (finish.Release == IntimacyRelease.None)
        {
            me.NextClimax = now + ClimaxClickGuard;
            Narrate(session, actor, PickLine(FinishKeys(finish, session, actor, null), FinishArgs(actor, target, finish, null)));
            React(session, target, actor, IntimacyFeeling.Needy, 0.6f, null, _random.Prob(0.4f));
            _adminLog.Add(LogType.Intimacy, LogImpact.Low,
                $"{ToPrettyString(actor):player} held back at the edge with {ToPrettyString(target):player}");
            return;
        }

        var cooldown = TimeSpan.FromSeconds(Math.Max(0f, Cfg.GetCVar(ClawCCVars.IntimacyClimaxCooldown)));
        me.NextClimax = now + (cooldown > ClimaxClickGuard ? cooldown : ClimaxClickGuard);
        var stance = StanceKey(actor);
        if (AfterClimaxMood() is { } afterglow)
            me.Mood = afterglow.ID;

        if (_proto.TryIndex(MoanVoice, out var moan))
            PlayVoice(actor, moan, heated: true);

        // How it feels: the body and the act ("intimacy-climax-oral-penis-partner"), or the group around them.
        if (!together)
            Narrate(session, actor, ClimaxLine(session, actor, target, stance));

        if (session.Activity?.Group is { } groupRunning && _random.Prob(0.45f)
            && _groupOf.TryGetValue(actor, out var group) && group.Activity == groupRunning)
        {
            NarrateGroup(group, actor, GroupClimaxLine(group, groupRunning, actor));
        }

        // Where it goes.
        if (_hologram.IsCharacterHologram(actor))
        {
            // Claw Command - a station AI's hologram comes like anyone, told the same way; it's only light, so nothing
            // real is left behind.
            Release(session, actor, target, finish, HologramRelease(actor), physical: false);
        }
        else if (!_reservoir.TryTake(actor, out var released))
        {
            // Drained: everything but the release.
            Narrate(session, actor, PickLine(new[] { $"intimacy-finish-{Key(finish.ID)}-dry", "intimacy-finish-dry" },
                FinishArgs(actor, target, finish, null)));
        }
        else
        {
            Release(session, actor, target, finish, released);
        }

        React(session, target, actor, IntimacyFeeling.Pleasure, 0.8f, null, _random.Prob(0.5f));

        ProtoId<IntimacyActivityPrototype>? activityId = session.Activity?.Id;
        if (activityId is { } runningId && _proto.TryIndex(runningId, out var runningActivity))
            ApplyEffects(runningActivity.ClimaxEffects, actor, target);

        var climax = new IntimacyClimaxEvent(target, activityId);
        RaiseLocalEvent(actor, ref climax);

        _adminLog.Add(LogType.Intimacy, LogImpact.Low,
            $"{ToPrettyString(actor):player} climaxed with {ToPrettyString(target):player} ({finish.ID})");
    }

    /// <summary>
    ///     The line about climaxing itself: what they're doing and the bodies doing it, the size difference, their own
    ///     body, their stance.
    /// </summary>
    private string? ClimaxLine(Session session, EntityUid actor, EntityUid target, string? stance)
    {
        var keys = new List<string>(12);

        // Coming while it's this deep, either side of it.
        AddDepthClimaxKeys(keys, session, actor);

        if (session.Activity is { } climaxActivity && _random.Prob(0.85f))
        {
            var activityKey = Key(climaxActivity.Id.Id);
            var role = actor == climaxActivity.Lead ? "lead" : "partner";
            if (AnatomyFor(session, climaxActivity) is { } anatomy)
                keys.Add($"intimacy-climax-{activityKey}-{anatomy.Key}-{role}");

            keys.Add($"intimacy-climax-{activityKey}-{role}");
        }

        var sizeWords = SizeWords(actor, target, IntimacySizeAxis.Overall, standing: false);
        if (RollSize(sizeWords, SizeClimaxChance))
            keys.AddRange(SizeKeys("intimacy-climax", sizeWords));

        // Their own body: how a penis or a pussy finishes.
        var ownParts = new List<string>(2);
        var genitals = GenitalsOf(actor);
        if (genitals.ContainsKey(IntimacyGenitalPart.Penis))
            ownParts.Add("intimacy-climax-penis");

        if (genitals.ContainsKey(IntimacyGenitalPart.Vagina))
            ownParts.Add("intimacy-climax-vagina");

        _random.Shuffle(ownParts);
        if (_random.Prob(0.7f))
            keys.AddRange(ownParts);

        if (stance != null)
            keys.Add($"intimacy-climax-{stance}");

        keys.Add("intimacy-climax");
        return PickLine(keys, PairArgs(actor, target));
    }

    /// <summary>
    ///     Puts what came out where the finish says, and narrates it, by how much there was.
    /// </summary>
    private void Release(Session session, EntityUid actor, EntityUid target, IntimacyFinishPrototype finish, Solution released, bool physical = true)
    {
        var amount = released.Volume.Float();
        var fluid = physical ? _reservoir.FluidKey(actor) : HologramFluidKey(actor);
        IntimacyZonePrototype? zone = finish.Zone is { } zoneId ? _proto.Index(zoneId) : null;

        // Landing on clothes says so: "all over her black jumpsuit".
        string? clothing = null;
        if (finish.Release == IntimacyRelease.On && zone != null && Outermost(CoverLayers(zone, target)) is { } outer)
            clothing = outer;

        var args = FinishArgs(actor, target, finish, clothing);
        Narrate(session, actor, PickLine(FinishKeys(finish, session, actor, AmountKey(amount), clothing != null), args));

        // Claw Command - nothing to put anywhere.
        if (!physical)
            return;

        switch (finish.Release)
        {
            case IntimacyRelease.Inside:
            {
                // Claw Command - a hologram holds nothing: it goes straight through, onto the floor.
                if (_hologram.IsCharacterHologram(target))
                {
                    _reservoir.Spill(target, released);
                    break;
                }

                var overflow = _mess.Fill(target, released);
                if (overflow.Volume > FixedPoint2.Zero)
                {
                    _reservoir.Spill(target, overflow);
                    Narrate(session, actor, PickLine(new[] { $"intimacy-finish-overflow-inside-{fluid}", "intimacy-finish-overflow-inside" }, args));
                }

                break;
            }

            case IntimacyRelease.Mouth:
            {
                // Claw Command - a hologram holds nothing: it goes straight through, onto the floor.
                if (_hologram.IsCharacterHologram(target))
                {
                    _reservoir.Spill(target, released);
                    break;
                }

                // They swallow what they can; the rest spills over their lips, and a big load can make them sputter.
                if (amount > SwallowLimit)
                {
                    var spill = released.SplitSolution(FixedPoint2.New(amount - SwallowLimit));
                    _reservoir.Spill(target, spill);
                    _mess.AddMess(target, PartName(target, LipsZone), fluid, spill.Volume.Float());

                    if (amount >= GagAmount && _random.Prob(0.65f))
                    {
                        Narrate(session, target, PickLine(new[] { $"intimacy-finish-gag-{fluid}", "intimacy-finish-gag" }, PairArgs(target, actor)));
                        _chat.TryEmoteWithoutChat(target, "Cough", ignoreActionBlocker: true);
                    }
                    else
                    {
                        Narrate(session, target, PickLine(new[] { $"intimacy-finish-overflow-mouth-{fluid}", "intimacy-finish-overflow-mouth" }, PairArgs(target, actor)));
                    }
                }
                else
                {
                    Narrate(session, target, PickLine(new[] { $"intimacy-finish-swallow-{fluid}", "intimacy-finish-swallow" }, PairArgs(target, actor)));
                }

                break;
            }

            case IntimacyRelease.On:
            {
                var part = clothing ?? (zone != null ? NarrationName(zone, target) : PartName(target, BellyZone));
                OnBody(session, actor, target, released, part, fluid, args);
                break;
            }

            case IntimacyRelease.Self:
            {
                OnBody(session, actor, actor, released, PartName(actor, BellyZone), fluid, args);
                break;
            }
        }
    }

    /// <summary>
    ///     It lands on someone: it marks them; past a point it runs down onto the floor, and a flood drenches them.
    /// </summary>
    private void OnBody(Session session, EntityUid actor, EntityUid on, Solution released, string part, string fluid, (string, object)[] args)
    {
        // Claw Command - nothing sticks to a hologram: it all lands on the floor.
        if (_hologram.IsCharacterHologram(on))
        {
            _reservoir.Spill(on, released);
            return;
        }

        var amount = released.Volume.Float();
        if (amount >= DrenchAmount)
        {
            var floor = released.SplitSolution(released.Volume * 0.6f);
            _reservoir.Spill(on, floor);
            Narrate(session, actor, PickLine(new[] { $"intimacy-finish-drench-{fluid}", "intimacy-finish-drench" }, args));
        }
        else if (amount >= DripAmount)
        {
            var floor = released.SplitSolution(released.Volume * 0.35f);
            _reservoir.Spill(on, floor);
            if (_random.Prob(0.6f))
                Narrate(session, actor, PickLine(new[] { $"intimacy-finish-drip-{fluid}", "intimacy-finish-drip" }, args));
        }

        _mess.AddMess(on, part, fluid, released.Volume.Float());
    }

    /// <summary>
    ///     Claw Command - what a station AI's hologram "releases" for the narration: what its character's body would,
    ///     in an ordinary amount. It's never put anywhere.
    /// </summary>
    private Solution HologramRelease(EntityUid hologram)
    {
        var reagent = GenitalsOf(hologram).ContainsKey(IntimacyGenitalPart.Penis) ? "Cum" : "NaturalLubricant";
        return new Solution(reagent, FixedPoint2.New(_random.NextFloat(3f, 9f)));
    }

    private string HologramFluidKey(EntityUid hologram)
    {
        return GenitalsOf(hologram).ContainsKey(IntimacyGenitalPart.Penis) ? "cum" : "slick";
    }

    private static string AmountKey(float amount)
    {
        return amount switch
        {
            < 2f => "small",
            < 6f => "normal",
            < 12f => "large",
            _ => "huge",
        };
    }

    /// <summary>
    ///     Most specific first: these bodies at this amount, these bodies, this amount, any.
    /// </summary>
    private List<string> FinishKeys(IntimacyFinishPrototype finish, Session session, EntityUid actor, string? amount, bool clothed = false)
    {
        var id = $"intimacy-finish-{Key(finish.ID)}";
        var anatomy = session.Activity is { } running ? AnatomyFor(session, running)?.Key : null;
        var keys = new List<string>(12);

        if (clothed)
            keys.Add($"{id}-clothed");

        // Coming at the depth it's at: pumped deep at the hilt, locked in by a knot, just inside at the tip.
        AddDepthFinishKeys(keys, id, finish, session, actor, amount);

        if (anatomy != null && amount != null)
            keys.Add($"{id}-{anatomy}-{amount}");

        if (anatomy != null)
            keys.Add($"{id}-{anatomy}");

        if (amount != null)
            keys.Add($"{id}-{amount}");

        keys.Add(id);
        return keys;
    }

    private (string, object)[] FinishArgs(EntityUid actor, EntityUid target, IntimacyFinishPrototype finish, string? clothing)
    {
        var part = finish.Zone is { } zoneId && _proto.TryIndex(zoneId, out var zone) ? NarrationName(zone, target) : string.Empty;
        return PairArgs(actor, target, ("part", part), ("clothing", clothing ?? string.Empty));
    }
}
