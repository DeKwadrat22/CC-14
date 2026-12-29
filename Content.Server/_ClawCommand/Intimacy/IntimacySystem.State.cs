// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._ClawCommand.Intimacy;
using Content.Server.Atmos.Components;
using Content.Shared.Body;
using Content.Shared.Buckle.Components;
using Content.Shared.Chat.Prototypes;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Speech.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._ClawCommand.Intimacy;

public sealed partial class IntimacySystem
{
    private static readonly HumanoidVisualLayers[] TailLayers =
    {
        HumanoidVisualLayers.Tail,
        HumanoidVisualLayers.TailBehind,
        HumanoidVisualLayers.TailOversuit,
    };

    private static readonly TimeSpan LayerCacheLifetime = TimeSpan.FromSeconds(5);

    private List<IntimacyZonePrototype>? _zones;
    private List<IntimacyActionPrototype>? _actions;
    private List<IntimacyPositionPrototype>? _positions;
    private List<IntimacyActivityPrototype>? _activities;
    private List<IntimacyVoicePrototype>? _voices;
    private HashSet<HumanoidVisualLayers>? _layersOfInterest;

    /// <summary>
    ///     Which marking layers each character has, cached briefly: gathering markings isn't cheap and panels
    ///     refresh several times a second.
    /// </summary>
    private readonly Dictionary<EntityUid, (TimeSpan Expires, HashSet<HumanoidVisualLayers> Layers)> _layerCache = new();

    private void ClearCaches()
    {
        _zones = null;
        _actions = null;
        _positions = null;
        _activities = null;
        _voices = null;
        _layersOfInterest = null;
        _moods = null;
        _anatomies = null;
        _genitalsByMarking = null;
        _layerCache.Clear();
        _arrangements = null;
        _finishes = null;
        _castingCache.Clear();
        _genitalCache.Clear();
        _variantCounts.Clear();
        ClearClothingCaches();
    }

    private List<IntimacyZonePrototype> Zones =>
        _zones ??= _proto.EnumeratePrototypes<IntimacyZonePrototype>().OrderBy(z => z.Order).ThenBy(z => z.ID).ToList();

    private List<IntimacyActionPrototype> Actions =>
        _actions ??= _proto.EnumeratePrototypes<IntimacyActionPrototype>().OrderBy(a => a.Order).ThenBy(a => a.ID).ToList();

    private List<IntimacyPositionPrototype> Positions =>
        _positions ??= _proto.EnumeratePrototypes<IntimacyPositionPrototype>().OrderBy(p => p.Order).ThenBy(p => p.ID).ToList();

    private List<IntimacyActivityPrototype> Activities =>
        _activities ??= _proto.EnumeratePrototypes<IntimacyActivityPrototype>().OrderBy(a => a.Order).ThenBy(a => a.ID).ToList();

    private List<IntimacyVoicePrototype> Voices =>
        _voices ??= _proto.EnumeratePrototypes<IntimacyVoicePrototype>().OrderBy(v => v.Order).ThenBy(v => v.ID).ToList();

    private ProtoId<IntimacyPositionPrototype> DefaultPosition()
    {
        foreach (var position in Positions)
        {
            if (position.Default)
                return position.ID;
        }

        return Positions[0].ID;
    }

    private HashSet<HumanoidVisualLayers> LayersOfInterest()
    {
        if (_layersOfInterest != null)
            return _layersOfInterest;

        var set = new HashSet<HumanoidVisualLayers>(TailLayers);
        foreach (var zone in Zones)
        {
            set.UnionWith(zone.RequiresAnyLayer);
            foreach (var variant in zone.NameVariants)
                set.Add(variant.Layer);
        }

        return _layersOfInterest = set;
    }

    /// <summary>
    ///     The marking layers (of those any zone cares about) this character has something on.
    /// </summary>
    private HashSet<HumanoidVisualLayers> MarkedLayers(EntityUid uid)
    {
        var now = _timing.CurTime;
        if (_layerCache.TryGetValue(uid, out var cached) && cached.Expires > now)
            return cached.Layers;

        var layers = new HashSet<HumanoidVisualLayers>();
        if (TryGetMarkings(uid, LayersOfInterest(), false, out var applied))
        {
            foreach (var perOrgan in applied.Values)
            {
                foreach (var (layer, markings) in perOrgan)
                {
                    if (markings.Count > 0)
                        layers.Add(layer);
                }
            }
        }

        _layerCache[uid] = (now + LayerCacheLifetime, layers);

        // Keep the cache from growing with characters long gone.
        if (_layerCache.Count > 256)
        {
            foreach (var (key, value) in _layerCache.ToArray())
            {
                if (value.Expires <= now)
                    _layerCache.Remove(key);
            }
        }

        return layers;
    }

    private bool HasTail(EntityUid uid)
    {
        var layers = MarkedLayers(uid);
        return TailLayers.Any(layers.Contains);
    }

    private bool ZonePresent(IntimacyZonePrototype zone, EntityUid uid)
    {
        if (zone.RequiresGenital.Count > 0)
        {
            var genitals = GenitalsOf(uid);
            if (!zone.RequiresGenital.Any(genitals.ContainsKey))
                return false;
        }

        if (zone.RequiresAnyLayer.Count == 0)
            return true;

        var layers = MarkedLayers(uid);
        return zone.RequiresAnyLayer.Any(layers.Contains);
    }

    /// <summary>
    ///     What stops <paramref name="actor"/> from using their hands, mouth, tail or feet at all, worked out once
    ///     per state.
    /// </summary>
    private readonly record struct Abilities(string? Hands, string? Mouth, string? Tail, string? Feet);

    private Abilities GetAbilities(EntityUid actor)
    {
        string? hands = null;
        if (!_actionBlocker.CanInteract(actor, null))
            hands = Loc.GetString("intimacy-blocked-hands-bound");
        else if (_hands.CountFreeHands(actor) <= 0 && !_hologram.IsCharacterHologram(actor)) // Claw Command - a hologram's hands are always free
            hands = Loc.GetString("intimacy-blocked-hands-full");

        var mouth = _ingestion.HasMouthAvailable(actor) ? null : Loc.GetString("intimacy-blocked-own-mouth");
        var tail = HasTail(actor) ? null : Loc.GetString("intimacy-blocked-no-tail");

        // Feet need to be bare for footplay; socks and stockings are part of the fun.
        var feet = _inventory.TryGetSlotEntity(actor, "shoes", out var shoes)
            ? Loc.GetString("intimacy-blocked-own-shoes", ("shoes", Name(shoes.Value)))
            : null;

        return new Abilities(hands, mouth, tail, feet);
    }

    private IntimacyRole GetRole(Session session, EntityUid uid)
    {
        return _proto.Index(session.Position).GetRole(session.RoleOf(uid));
    }

    /// <summary>
    ///     How <paramref name="viewer"/> sees their partner: fixed by the position, or going by where they actually
    ///     stand and face.
    /// </summary>
    private IntimacyView GetView(EntityUid viewer, EntityUid partner, Session? session)
    {
        if (session != null && GetRole(session, viewer).View is { } fixedView)
            return fixedView;

        return GetLiveView(viewer, partner);
    }

    private static IntimacyReach? GetReach(IntimacyRole role, IntimacyView view)
    {
        if (role.Reach.TryGetValue(GetAngle(view), out var reach))
            return reach;

        // Fixed views only define their own angle.
        return role.View != null ? role.Reach.Values.FirstOrDefault() : null;
    }

    /// <summary>
    ///     Why <paramref name="actor"/> can't do <paramref name="action"/> to <paramref name="zone"/> right now, or
    ///     null if they can.
    /// </summary>
    private string? ActionBlocked(
        EntityUid actor,
        IntimacyActionPrototype action,
        IntimacyZonePrototype zone,
        IntimacyReach? reach,
        List<CoverLayer> cover,
        Abilities abilities,
        EntityUid partner,
        int standingHeightTier)
    {
        if (reach == null || !Reaches(reach, action.Means, zone, standingHeightTier))
            return Loc.GetString($"intimacy-blocked-reach-{action.Means.ToString().ToLowerInvariant()}");

        if (MeansBlocked(action.Means, abilities, action.IgnoresMouthCover) is { } own)
            return own;

        if (cover.Count == 0)
            return null;

        if (zone.Mouth && action.Means == IntimacyMeans.Mouth && !action.IgnoresMouthCover)
        {
            return Loc.GetString("intimacy-blocked-partner-mouth",
                ("target", Identity.Entity(partner, EntityManager)), ("clothing", cover[0].Phrase));
        }

        // Hardsuits, armour, sealed helmets: nothing gets through but pressing up against them.
        if (action.Means != IntimacyMeans.Body && SealedLayer(cover) is { } sealedLayer)
        {
            return Loc.GetString("intimacy-blocked-sealed",
                ("target", Identity.Entity(partner, EntityManager)), ("clothing", sealedLayer.Phrase));
        }

        if (action.RequiresBare && BlockingLayer(cover) is { } blocking)
            return Loc.GetString("intimacy-blocked-covered", ("clothing", blocking.Phrase));

        return null;
    }

    /// <summary>
    ///     Why the actor can't use <paramref name="means"/> at all right now, or null.
    /// </summary>
    private static string? MeansBlocked(IntimacyMeans means, Abilities abilities, bool ignoresMouthCover = false)
    {
        return means switch
        {
            IntimacyMeans.Hands => abilities.Hands,
            IntimacyMeans.Mouth when !ignoresMouthCover => abilities.Mouth,
            IntimacyMeans.Tail => abilities.Tail,
            IntimacyMeans.Feet => abilities.Feet,
            _ => null,
        };
    }

    /// <summary>
    ///     Whether <paramref name="means"/> reaches <paramref name="zone"/> in a position. Zones with
    ///     <see cref="IntimacyZonePrototype.ReachAs"/> are reached wherever that zone is (genitals wherever the groin
    ///     is). Standing face to face, height changes what a mouth gets to: someone much shorter is right at the
    ///     partner's chest and shoulders, someone much taller can kiss the top of their head. Only zones their hands
    ///     already reach.
    /// </summary>
    private static bool Reaches(IntimacyReach reach, IntimacyMeans means, IntimacyZonePrototype zone, int standingHeightTier)
    {
        if (Listed(reach.Get(means), zone))
            return true;

        if (means != IntimacyMeans.Mouth || !Listed(reach.Hands, zone))
            return false;

        return standingHeightTier <= -2 && zone.Level == IntimacyZoneLevel.Upper
               || standingHeightTier >= 2 && zone.Level == IntimacyZoneLevel.High;
    }

    private static bool Listed(List<ProtoId<IntimacyZonePrototype>> zones, IntimacyZonePrototype zone)
    {
        return zones.Contains(zone.ID) || zone.ReachAs is { } parent && zones.Contains(parent);
    }

    /// <summary>
    ///     The actor's height tier against the partner while both stand (see <see cref="Reaches"/>), else 0.
    /// </summary>
    private int StandingHeightTier(Session session, EntityUid actor, EntityUid partner)
    {
        return BothStanding(session) ? IntimacySize.Tier(CompareSize(actor, partner), IntimacySizeAxis.Height) : 0;
    }

    /// <summary>
    ///     Lets other systems block an action (<see cref="IntimacyActionAttemptEvent"/>), after the built-in checks.
    /// </summary>
    private string? ActionDenied(EntityUid actor, EntityUid partner, IntimacyActionPrototype action, IntimacyZonePrototype zone)
    {
        var attempt = new IntimacyActionAttemptEvent(actor, partner, action.ID, zone.ID);
        RaiseLocalEvent(actor, ref attempt);
        if (attempt.DenyReason == null)
            RaiseLocalEvent(partner, ref attempt);

        return attempt.DenyReason;
    }

    private IntimacyUiState BuildState(EntityUid actor, EntityUid partner)
    {
        var state = new IntimacyUiState
        {
            PartnerName = Identity.Name(partner, EntityManager, actor),
            PartnerSize = DescribeSize(actor, partner),
        };

        if (TryComp<IntimacyParticipantComponent>(actor, out var mine))
        {
            state.MyStance = mine.Stance;
            state.MyMood = MoodOf(actor).ID;
        }

        if (TryComp<IntimacyParticipantComponent>(partner, out var theirs))
        {
            state.PartnerStance = theirs.Stance;
            state.PartnerMood = MoodOf(partner).ID;
        }

        TryGetSession(actor, partner, out var session);
        state.Connected = session != null;
        state.View = GetView(actor, partner, session);

        if (session == null)
        {
            state.Waiting = WaitingReason(actor, partner);
            foreach (var zone in Zones)
            {
                if (!ZonePresent(zone, partner))
                    continue;

                state.Zones.Add(new IntimacyZoneState
                {
                    Zone = zone.ID,
                    Name = ZoneName(zone, partner),
                    Visible = zone.Shapes.ContainsKey(GetAngle(state.View)),
                });
            }

            foreach (var voice in AvailableVoices(actor))
                state.Voices.Add(new IntimacyVoiceOption { Voice = voice.ID });

            return state;
        }

        var position = _proto.Index(session.Position);
        var role = position.GetRole(session.RoleOf(actor));
        state.Position = position.ID;
        state.MyRole = session.RoleOf(actor);
        state.CanTurnPartner = position.CanTurnPartner;
        state.Drifting = DriftText(session, actor, partner);

        var reach = GetReach(role, state.View);
        var abilities = GetAbilities(actor);
        var heightTier = StandingHeightTier(session, actor, partner);

        foreach (var zone in Zones)
        {
            if (!ZonePresent(zone, partner))
                continue;

            var cover = CoverLayers(zone, partner);
            var entry = new IntimacyZoneState
            {
                Zone = zone.ID,
                Name = ZoneName(zone, partner),
                Visible = zone.Shapes.ContainsKey(GetAngle(state.View)),
                Covered = Outermost(cover),
            };

            foreach (var action in Actions)
            {
                if (!action.Zones.Contains(zone.ID))
                    continue;

                var blocked = ActionBlocked(actor, action, zone, reach, cover, abilities, partner, heightTier)
                              ?? ActionDenied(actor, partner, action, zone);
                entry.Actions.Add(new IntimacyActionOption { Action = action.ID, Blocked = blocked });
                entry.Reachable |= blocked == null;
            }

            state.Zones.Add(entry);
        }

        // In a group arrangement the pair's position belongs to the group: nothing to pick here.
        var arrangementLock = ArrangementLock(session);
        state.GroupLocked = arrangementLock != null;
        foreach (var option in Positions)
        {
            if (option.GroupOnly || option.ID == position.ID && option.Symmetric)
                continue;

            state.Positions.Add(new IntimacyPositionOption
            {
                Position = option.ID,
                BlockedA = arrangementLock ?? PostureConflict(session, option, IntimacyRoleSlot.A, actor)
                           ?? PositionBlocked(option, IntimacyRoleSlot.A, actor, partner),
                BlockedB = option.Symmetric
                    ? null
                    : arrangementLock ?? PostureConflict(session, option, IntimacyRoleSlot.B, actor)
                      ?? PositionBlocked(option, IntimacyRoleSlot.B, actor, partner),
                SizePlay = option.DependsOnSize,
            });
        }

        var groupBlocked = ActivityGroupBlocked(session);
        foreach (var link in position.Activities)
        {
            AddActivityOptions(state, session, link, actor, partner, groupBlocked);
        }

        // Activities that go wherever the reach is right (oral, by hand), when either side has it here.
        foreach (var activity in Activities)
        {
            if (activity.AnyPosition is not { } need || position.Activities.Any(l => l.Activity == activity.ID))
                continue;

            if (!ReachesForActivity(session, actor, partner, need) && !ReachesForActivity(session, partner, actor, need))
                continue;

            AddActivityOptions(state, session, AnyPositionLink(activity), actor, partner, groupBlocked);
        }

        if (session.Activity is { } running && _proto.TryIndex(running.Id, out var runningProto))
        {
            state.Running = new IntimacyRunningActivity
            {
                Activity = running.Id,
                Pace = running.Pace,
                Paces = runningProto.Paces,
                ILead = running.Lead == actor,
                Grouped = running.Group != null,
                VariantName = running.Variant is { } variantKey && ActivityVariants(runningProto, running.Lead, session.Other(running.Lead)).Count > 0
                    ? VariantName(runningProto, variantKey)
                    : null,
            };

            FillDepthState(session, running, actor, state.Running);
        }

        if (session.Pending is { } pending)
            state.Proposal = DescribeProposal(session, pending, actor);

        foreach (var voice in AvailableVoices(actor))
            state.Voices.Add(new IntimacyVoiceOption { Voice = voice.ID });

        BuildNow(state, session, actor, partner);

        state.ClimaxBlocked = ClimaxBlocked(session, actor);
        state.CanClimax = state.ClimaxBlocked == null;
        if (state.CanClimax)
        {
            foreach (var finish in AvailableFinishes(session, actor))
            {
                state.Finishes.Add(new IntimacyFinishOption
                {
                    Finish = finish.ID,
                    Name = Loc.GetString(finish.Name, ("target", Ident(partner))),
                    Description = finish.Description is { } description ? Loc.GetString(description, ("target", Ident(partner))) : null,
                });
            }

            state.CanClimaxTogether = state.Finishes.Count > 0 && ClimaxBlocked(session, partner) == null
                                      && DefaultFinish(session, partner) != null;
        }

        return state;
    }

    /// <summary>
    ///     Adds an activity to the panel, once per version when the two bodies make it ambiguous (oral on someone
    ///     with both a cock and a pussy gets a button for each).
    /// </summary>
    private void AddActivityOptions(
        IntimacyUiState state,
        Session session,
        IntimacyPositionActivity link,
        EntityUid actor,
        EntityUid partner,
        string? groupBlocked)
    {
        var blocked = groupBlocked ?? ActivityBlocked(session, link, actor, state.View);
        if (!_proto.TryIndex(link.Activity, out var activity))
            return;

        var variants = ActivityVariants(activity, actor, partner);
        if (variants.Count == 0)
        {
            state.Activities.Add(new IntimacyActivityOption { Activity = link.Activity, Blocked = blocked });
            return;
        }

        foreach (var variant in variants)
        {
            state.Activities.Add(new IntimacyActivityOption
            {
                Activity = link.Activity,
                Variant = variant.Key,
                VariantName = VariantName(activity, variant.Key),
                Blocked = blocked,
            });
        }
    }

    /// <summary>
    ///     Why the two are about to lose each other (the few seconds before a link that stopped being valid ends),
    ///     worded as something to fix while there's still a moment. Null while all is well.
    /// </summary>
    private string? DriftText(Session session, EntityUid actor, EntityUid partner)
    {
        if (session.InvalidSince == null)
            return null;

        if (!CanTakePart(actor, out var reason) || !CanTakePart(partner, out reason))
            return reason;

        return InLinkRange(session) ? null : Loc.GetString("intimacy-ui-drifting", ("target", Ident(partner)));
    }

    private string WaitingReason(EntityUid actor, EntityUid partner)
    {
        var who = Identity.Entity(partner, EntityManager);

        if (IsOpenOn(partner, actor))
        {
            return CanPair(actor, partner, out var reason)
                ? Loc.GetString("intimacy-waiting", ("target", who))
                : reason;
        }

        if (!InvitesEnabled(partner))
            return Loc.GetString("intimacy-waiting-no-invites", ("target", who));

        return Loc.GetString("intimacy-waiting", ("target", who));
    }

    /// <summary>
    ///     Why the viewer can't propose taking side <paramref name="slot"/> of <paramref name="position"/>.
    /// </summary>
    private string? PositionBlocked(IntimacyPositionPrototype position, IntimacyRoleSlot slot, EntityUid viewer, EntityUid partner)
    {
        var mine = position.GetRole(slot);
        var theirs = position.GetRole(slot == IntimacyRoleSlot.A ? IntimacyRoleSlot.B : IntimacyRoleSlot.A);
        var who = Identity.Entity(partner, EntityManager);

        // Size first: no chair or wall fixes that. Whether the viewer's side suits them next to the partner, and the
        // partner's side suits the partner.
        if ((SizeBlocked(mine, viewer, partner, viewerHolds: true, viewerPartner: partner)
             ?? SizeBlocked(theirs, partner, viewer, viewerHolds: false, viewerPartner: partner)) is { } size)
        {
            return size;
        }

        if (mine.RequiresSeat && !IsSeated(viewer))
            return Loc.GetString("intimacy-blocked-seat-self");

        if (theirs.RequiresSeat && !IsSeated(partner))
            return Loc.GetString("intimacy-blocked-seat-partner", ("target", who));

        if (mine.RequiresWall && !NextToWall(viewer))
            return Loc.GetString("intimacy-blocked-wall-self");

        if (theirs.RequiresWall && !NextToWall(partner))
            return Loc.GetString("intimacy-blocked-wall-partner", ("target", who));

        // Some positions only make sense with clothes out of the way.
        return BareBlocked(mine.RequiresBare, viewer, viewer) ?? BareBlocked(theirs.RequiresBare, partner, viewer);
    }

    /// <summary>
    ///     Why one of <paramref name="zones"/> on <paramref name="uid"/> isn't bare enough, as
    ///     <paramref name="viewer"/> reads it, or null.
    /// </summary>
    private string? BareBlocked(List<ProtoId<IntimacyZonePrototype>> zones, EntityUid uid, EntityUid viewer)
    {
        foreach (var zoneId in zones)
        {
            if (_proto.TryIndex(zoneId, out var zone) && NotBare(zone, uid, viewer) is { } reason)
                return reason;
        }

        return null;
    }

    private bool IsSeated(EntityUid uid)
    {
        return TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled;
    }

    /// <summary>
    ///     Something solid to be pressed against right next to them: a wall, window or closed door.
    /// </summary>
    private bool NextToWall(EntityUid uid)
    {
        var coords = Transform(uid).Coordinates;
        foreach (var ent in _lookup.GetEntitiesInRange<AirtightComponent>(coords, 1.1f, LookupFlags.Static))
        {
            if (ent.Comp.AirBlocked)
                return true;
        }

        return false;
    }

    private string? ActivityBlocked(Session session, IntimacyPositionActivity link, EntityUid viewer, IntimacyView view)
    {
        var position = _proto.Index(session.Position);
        if (!link.Leads.Contains(session.RoleOf(viewer)))
        {
            var leader = position.GetRole(link.Leads.FirstOrDefault());
            return Loc.GetString("intimacy-blocked-activity-lead", ("role", Loc.GetString(leader.Name)));
        }

        if (link.RequiresAngle is { } angle && GetAngle(view) != angle)
            return Loc.GetString($"intimacy-blocked-activity-angle-{angle.ToString().ToLowerInvariant()}");

        if (session.Activity?.Id == link.Activity)
            return Loc.GetString("intimacy-blocked-activity-running");

        if (!_proto.TryIndex(link.Activity, out var activity))
            return null;

        var partner = session.Other(viewer);

        // Offered by reach rather than by the position: the one leading needs that reach.
        if (activity.AnyPosition is { } need
            && position.Activities.All(l => l.Activity != activity.ID)
            && !ReachesForActivity(session, viewer, partner, need))
        {
            return Loc.GetString($"intimacy-blocked-activity-reach-{Key(need.Means)}");
        }

        return ActivityRequirementsBlocked(activity, viewer, partner, viewer);
    }

    /// <summary>
    ///     Why <paramref name="lead"/> and <paramref name="partner"/> can't do <paramref name="activity"/> with their
    ///     bodies and clothes as they are (as <paramref name="viewer"/> reads it), or null. Checked again while it
    ///     runs: putting clothes back on ends it.
    /// </summary>
    private string? ActivityRequirementsBlocked(IntimacyActivityPrototype activity, EntityUid lead, EntityUid partner, EntityUid viewer)
    {
        foreach (var part in activity.LeadParts)
        {
            if (!HasGenital(lead, part))
                return NeedsPart(part, lead, viewer);
        }

        foreach (var part in activity.PartnerParts)
        {
            if (!HasGenital(partner, part))
                return NeedsPart(part, partner, viewer);
        }

        return BareBlocked(activity.LeadBare, lead, viewer) ?? BareBlocked(activity.PartnerBare, partner, viewer);
    }

    private string NeedsPart(IntimacyGenitalPart part, EntityUid who, EntityUid viewer)
    {
        var partName = Loc.GetString($"intimacy-needs-part-{Key(part)}");
        return who == viewer
            ? Loc.GetString("intimacy-blocked-needs-self", ("part", partName))
            : Loc.GetString("intimacy-blocked-needs-partner", ("target", Ident(who)), ("part", partName));
    }

    /// <summary>
    ///     Whether <paramref name="lead"/> reaches <paramref name="partner"/> the way an any-position activity needs,
    ///     with that means free to use.
    /// </summary>
    private bool ReachesForActivity(Session session, EntityUid lead, EntityUid partner, IntimacyActivityReach need)
    {
        if (MeansBlocked(need.Means, GetAbilities(lead)) != null)
            return false;

        if (GetReach(GetRole(session, lead), GetView(lead, partner, session)) is not { } reach)
            return false;

        var tier = StandingHeightTier(session, lead, partner);
        foreach (var zoneId in need.Zones)
        {
            if (_proto.TryIndex(zoneId, out var zone) && ZonePresent(zone, partner) && Reaches(reach, need.Means, zone, tier))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     How an any-position activity is led: by whichever side has the reach.
    /// </summary>
    private static IntimacyPositionActivity AnyPositionLink(IntimacyActivityPrototype activity)
    {
        return new IntimacyPositionActivity { Activity = activity.ID };
    }

    /// <summary>
    ///     The way <paramref name="activity"/> is offered in the session's position: its own entry, or the
    ///     any-position one. Null if it isn't offered there at all.
    /// </summary>
    private IntimacyPositionActivity? ActivityLink(Session session, IntimacyActivityPrototype activity)
    {
        var link = _proto.Index(session.Position).Activities.FirstOrDefault(l => l.Activity == activity.ID);
        if (link != null)
            return link;

        return activity.AnyPosition != null ? AnyPositionLink(activity) : null;
    }

    private IntimacyProposalState DescribeProposal(Session session, Proposal pending, EntityUid viewer)
    {
        var fromMe = pending.From == viewer;
        var proposer = Identity.Entity(pending.From, EntityManager);
        var state = new IntimacyProposalState
        {
            Kind = pending.Kind,
            Id = pending.Id,
            FromMe = fromMe,
        };

        if (pending.Kind == IntimacyProposalKind.Position && _proto.TryIndex<IntimacyPositionPrototype>(pending.Id, out var position))
        {
            var myRole = fromMe ? pending.FromRole : Opposite(pending.FromRole);
            state.MyRole = myRole;
            var name = Loc.GetString(position.Name);
            var roleName = Loc.GetString(position.GetRole(myRole).Name);
            var otherRole = Loc.GetString(position.GetRole(Opposite(myRole)).Name);
            var other = Ident(session.Other(viewer));
            state.Text = position.Symmetric
                ? Loc.GetString(fromMe ? "intimacy-proposal-position-mine-symmetric" : "intimacy-proposal-position-theirs-symmetric",
                    ("user", proposer), ("position", name))
                : Loc.GetString(fromMe ? "intimacy-proposal-position-mine" : "intimacy-proposal-position-theirs",
                    ("user", proposer), ("position", name), ("role", roleName), ("other", otherRole), ("target", other));
        }
        else if (pending.Kind == IntimacyProposalKind.ClimaxTogether)
        {
            var finish = _proto.TryIndex<IntimacyFinishPrototype>(pending.Id, out var finishProto)
                ? Loc.GetString(finishProto.Name, ("target", Ident(session.Other(pending.From))))
                : pending.Id;
            state.Text = Loc.GetString(fromMe ? "intimacy-proposal-together-mine" : "intimacy-proposal-together-theirs",
                ("user", proposer), ("finish", finish));
        }
        else if (_proto.TryIndex<IntimacyActivityPrototype>(pending.Id, out var activity))
        {
            state.Text = Loc.GetString(fromMe ? "intimacy-proposal-activity-mine" : "intimacy-proposal-activity-theirs",
                ("user", proposer), ("activity", Loc.GetString(activity.Name)));
        }

        return state;
    }

    private static IntimacyRoleSlot Opposite(IntimacyRoleSlot slot)
    {
        return slot == IntimacyRoleSlot.A ? IntimacyRoleSlot.B : IntimacyRoleSlot.A;
    }

    /// <summary>
    ///     The voices <paramref name="uid"/> can use: their own emote sounds, plus the sets every character has.
    /// </summary>
    private IEnumerable<IntimacyVoicePrototype> AvailableVoices(EntityUid uid)
    {
        EmoteSoundsPrototype? sounds = null;
        if (TryComp<VocalComponent>(uid, out var vocal) && vocal.EmoteSounds is { } soundsId)
            _proto.TryIndex(soundsId, out sounds);

        foreach (var voice in Voices)
        {
            if (voice.Emote is { } emote)
            {
                if (sounds != null && sounds.Sounds.ContainsKey(emote))
                    yield return voice;

                continue;
            }

            if (voice.Feminine != null || voice.Masculine != null)
                yield return voice;
        }
    }
}
