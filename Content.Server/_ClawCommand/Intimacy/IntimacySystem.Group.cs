// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Text.RegularExpressions;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.Popups;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Groups of three or four. Consent stays between pairs: everyone links with whoever they want to by opening the
///     panel on them, and every linked pair has its own session as usual. A group is everyone connected that way.
///     On top of the pairs a group can agree on an arrangement (<see cref="IntimacyArrangementPrototype"/>), which
///     puts each pair of places into a fitting two-person position at once, and then on group activities
///     (<see cref="IntimacyGroupActivityPrototype"/>), which run one ordinary activity per link at a shared pace.
///     Arrangements and group activities need a yes from everyone with a place in them.
/// </summary>
public sealed partial class IntimacySystem
{
    private static readonly TimeSpan GroupProposalLifetime = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CastingCacheLifetime = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How many ways of placing the group each arrangement offers: enough for every place the viewer could take,
    ///     with a choice of where the others go.
    /// </summary>
    private const int MaxCastingsShown = 8;
    private static readonly Regex SlotIdPattern = new("^[a-z]+$", RegexOptions.Compiled);

    private sealed class Group
    {
        public readonly List<EntityUid> Members = new();
        public Arrangement? Arrangement;
        public GroupProposal? Pending;
        public GroupRunning? Activity;

        /// <summary>
        ///     When each member can suggest something to the whole group again (apart from what they suggest to one
        ///     partner, so neither swallows the other's click).
        /// </summary>
        public readonly Dictionary<EntityUid, TimeSpan> NextProposal = new();
    }

    private sealed class Arrangement
    {
        public ProtoId<IntimacyArrangementPrototype> Id;

        /// <summary>
        ///     Place id to who has it.
        /// </summary>
        public Dictionary<string, EntityUid> Cast = new();

        /// <summary>
        ///     People the arrangement laid down, to stand back up when it ends.
        /// </summary>
        public readonly HashSet<EntityUid> LaidDown = new();
    }

    private sealed class GroupProposal
    {
        public IntimacyProposalKind Kind;
        public string Id = string.Empty;
        public EntityUid From;
        public Dictionary<string, EntityUid> Cast = new();

        /// <summary>
        ///     Who still has to say yes.
        /// </summary>
        public readonly HashSet<EntityUid> Waiting = new();

        public TimeSpan Expires;
    }

    private sealed class GroupRunning
    {
        public ProtoId<IntimacyGroupActivityPrototype> Id;
        public Group Owner = default!;
        public IntimacyPace Pace;
        public TimeSpan NextLine;
        public readonly List<Session> Links = new();

        /// <summary>
        ///     The links that can't drop out without ending it.
        /// </summary>
        public readonly HashSet<Session> Required = new();

        public string? AnatomyKey;
        public bool Ended;
    }

    private readonly Dictionary<EntityUid, Group> _groupOf = new();
    private readonly HashSet<Group> _groups = new();
    private readonly Dictionary<EntityUid, (TimeSpan Expires, List<IntimacyArrangementOption> Options)> _castingCache = new();

    private List<IntimacyArrangementPrototype>? _arrangements;

    private List<IntimacyArrangementPrototype> Arrangements =>
        _arrangements ??= _proto.EnumeratePrototypes<IntimacyArrangementPrototype>().OrderBy(a => a.Order).ThenBy(a => a.ID).ToList();

    /// <summary>
    ///     Everyone in <paramref name="uid"/>'s group, them included. Empty outside a group.
    /// </summary>
    private IReadOnlyList<EntityUid> GroupMembers(EntityUid uid)
    {
        return _groupOf.TryGetValue(uid, out var group) ? group.Members : Array.Empty<EntityUid>();
    }

    #region Membership

    /// <summary>
    ///     Works out the groups again after a link started or ended between <paramref name="a"/> and
    ///     <paramref name="b"/>. An arrangement survives as long as everyone with a place in it is still in one group
    ///     and still linked where it needs them to be.
    /// </summary>
    private void RebuildGroups(EntityUid a, EntityUid b)
    {
        var oldGroups = new List<Group>(2);
        foreach (var seed in new[] { a, b })
        {
            if (_groupOf.TryGetValue(seed, out var old) && !oldGroups.Contains(old))
                oldGroups.Add(old);
        }

        var touched = new HashSet<EntityUid> { a, b };
        foreach (var old in oldGroups)
        {
            touched.UnionWith(old.Members);
            _groups.Remove(old);
        }

        foreach (var uid in touched)
        {
            _groupOf.Remove(uid);
            _castingCache.Remove(uid);
        }

        var newGroups = new List<Group>(2);
        var seen = new HashSet<EntityUid>();
        foreach (var uid in touched)
        {
            if (!seen.Add(uid))
                continue;

            var members = new List<EntityUid> { uid };
            for (var i = 0; i < members.Count; i++)
            {
                foreach (var session in SessionsOf(members[i]))
                {
                    var other = session.Other(members[i]);
                    if (!session.Ended && seen.Add(other))
                        members.Add(other);
                }
            }

            if (members.Count < 2)
                continue;

            var group = new Group();
            group.Members.AddRange(members);
            foreach (var member in members)
            {
                _groupOf[member] = group;
            }

            _groups.Add(group);
            newGroups.Add(group);
        }

        foreach (var old in oldGroups)
        {
            var heir = old.Arrangement is { } arrangement
                ? newGroups.FirstOrDefault(g => g.Arrangement == null
                                                && arrangement.Cast.Values.All(g.Members.Contains)
                                                && ArrangementLinksIntact(arrangement))
                : null;

            if (heir != null)
            {
                heir.Arrangement = old.Arrangement;
                if (old.Activity is { Ended: false } running)
                {
                    heir.Activity = running;
                    running.Owner = heir;
                }

                FitLinksToArrangement(heir);
                continue;
            }

            // Whatever the group was doing is over: everyone who was in it hears so, not just the pair that changed.
            var ended = new List<string>(2);
            if (old.Activity is { Ended: false } orphaned)
            {
                if (_proto.TryIndex(orphaned.Id, out var orphanedProto))
                    ended.Add(Loc.GetString(orphanedProto.Name));

                EndGroupActivity(old, orphaned, null, silent: true);
            }

            if (old.Arrangement is { } broken)
            {
                if (_proto.TryIndex(broken.Id, out var brokenProto))
                    ended.Add(Loc.GetString(brokenProto.Name));

                EndArrangement(old, broken, null);
            }

            foreach (var what in ended)
            {
                foreach (var uid in old.Members)
                {
                    if (!TerminatingOrDeleted(uid))
                        PopupTo(Loc.GetString("intimacy-group-ended", ("what", what)), uid, uid, PopupType.Medium);
                }
            }
        }

        // A question still waiting for answers goes on in whichever group still holds everyone it's about; otherwise
        // whoever asked hears it lapsed, instead of it vanishing.
        foreach (var old in oldGroups)
        {
            if (old.Pending is not { } pending || newGroups.Any(g => g.Pending == pending))
                continue;

            var home = pending.Kind == IntimacyProposalKind.Arrangement
                ? newGroups.FirstOrDefault(g => g.Pending == null
                                                && g.Members.Contains(pending.From)
                                                && pending.Cast.Values.All(g.Members.Contains))
                : newGroups.FirstOrDefault(g => g.Pending == null
                                                && g.Members.Contains(pending.From)
                                                && g.Arrangement != null
                                                && g.Arrangement == old.Arrangement);

            if (home != null)
            {
                home.Pending = pending;
                continue;
            }

            if (TerminatingOrDeleted(pending.From))
                continue;

            var name = GroupProposalName(pending);
            foreach (var uid in pending.Waiting.Append(pending.From))
            {
                if (!TerminatingOrDeleted(uid))
                    PopupTo(Loc.GetString("intimacy-group-proposal-dropped", ("what", name)), uid, uid, PopupType.Medium);
            }
        }
    }

    /// <summary>
    ///     The name of what a group question is about ("Spit-roast").
    /// </summary>
    private string GroupProposalName(GroupProposal pending)
    {
        if (pending.Kind == IntimacyProposalKind.Arrangement && _proto.TryIndex<IntimacyArrangementPrototype>(pending.Id, out var arrangement))
            return Loc.GetString(arrangement.Name);

        return _proto.TryIndex<IntimacyGroupActivityPrototype>(pending.Id, out var activity)
            ? Loc.GetString(activity.Name)
            : pending.Id;
    }

    /// <summary>
    ///     Every pair of places the arrangement lists still has its two people linked.
    /// </summary>
    private bool ArrangementLinksIntact(Arrangement arrangement)
    {
        if (!_proto.TryIndex(arrangement.Id, out var proto))
            return false;

        foreach (var pair in proto.Pairs)
        {
            if (!pair.Optional
                && arrangement.Cast.TryGetValue(pair.A, out var a)
                && arrangement.Cast.TryGetValue(pair.B, out var b)
                && !TryGetSession(a, b, out _))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Why the pair can't change position on their own: they're placed by the group's arrangement.
    /// </summary>
    private string? ArrangementLock(Session session)
    {
        if (!_groupOf.TryGetValue(session.First, out var group)
            || group.Arrangement is not { } arrangement
            || !arrangement.Cast.ContainsValue(session.First) && !arrangement.Cast.ContainsValue(session.Second)
            || !_proto.TryIndex(arrangement.Id, out var proto))
        {
            return null;
        }

        return Loc.GetString("intimacy-blocked-arrangement", ("arrangement", Loc.GetString(proto.Name)));
    }

    /// <summary>
    ///     Why the pair can't start something of their own: this link is part of what the whole group is doing.
    /// </summary>
    private string? ActivityGroupBlocked(Session session)
    {
        return session.Activity?.Group != null ? Loc.GetString("intimacy-blocked-group-activity") : null;
    }

    /// <summary>
    ///     Why one of the two can't take their side of <paramref name="position"/> while they're in another position
    ///     with someone else that has them in a different posture (lying with one partner, standing with another).
    /// </summary>
    private string? PostureConflict(Session session, IntimacyPositionPrototype position, IntimacyRoleSlot actorSlot, EntityUid actor)
    {
        if (position.Default)
            return null;

        var partner = session.Other(actor);
        foreach (var (uid, slot) in new[] { (actor, actorSlot), (partner, Opposite(actorSlot)) })
        {
            var posture = position.GetRole(slot).Posture;
            foreach (var other in SessionsOf(uid))
            {
                if (other == session || other.Ended || !_proto.TryIndex(other.Position, out var otherPosition) || otherPosition.Default)
                    continue;

                if (otherPosition.GetRole(other.RoleOf(uid)).Posture == posture)
                    continue;

                var with = Ident(other.Other(uid));
                return uid == actor
                    ? Loc.GetString("intimacy-blocked-posture-self", ("other", with), ("position", Loc.GetString(otherPosition.Name)))
                    : Loc.GetString("intimacy-blocked-posture-partner", ("target", Ident(uid)), ("other", with),
                        ("position", Loc.GetString(otherPosition.Name)));
            }
        }

        return null;
    }

    #endregion

    #region Arrangements

    private void OnLink(EntityUid target, IntimacyPanelComponent comp, IntimacyLinkMessage msg)
    {
        var actor = msg.Actor;
        if (!IsOpenOn(actor, target) || !TryGetEntity(msg.Target, out var other) || other == actor || IsOpenOn(actor, other.Value))
            return;

        // Only people already around them: their group, or someone who opened the panel on them.
        if (!GroupMembers(actor).Contains(other.Value) && !IsOpenOn(other.Value, actor))
            return;

        OpenPanel(actor, other.Value);
    }

    private void OnArrange(EntityUid target, IntimacyPanelComponent comp, IntimacyArrangeMessage msg)
    {
        var actor = msg.Actor;
        if (!IsOpenOn(actor, target)
            || !_groupOf.TryGetValue(actor, out var group)
            || !_proto.TryIndex(msg.Arrangement, out var proto)
            || msg.Cast.Count != proto.Slots.Count
            || !CanProposeToGroup(group, actor))
        {
            return;
        }

        var cast = new Dictionary<string, EntityUid>();
        for (var i = 0; i < proto.Slots.Count; i++)
        {
            var slot = proto.Slots[i];
            if (!msg.Cast[i].IsValid())
            {
                if (!slot.Optional)
                    return;

                continue;
            }

            if (!TryGetEntity(msg.Cast[i], out var uid) || !group.Members.Contains(uid.Value) || cast.ContainsValue(uid.Value))
                return;

            cast[slot.Id] = uid.Value;
        }

        if (!cast.ContainsValue(actor))
            return;

        if (ArrangementBlocked(proto, cast, actor, null) is { } blocked)
        {
            PopupTo(blocked, actor, actor, PopupType.SmallCaution);
            return;
        }

        var proposal = new GroupProposal
        {
            Kind = IntimacyProposalKind.Arrangement,
            Id = proto.ID,
            From = actor,
            Cast = cast,
            Expires = _timing.CurTime + GroupProposalLifetime,
        };

        foreach (var uid in cast.Values)
        {
            if (uid == actor)
                continue;

            if (AutoAccepts(uid))
                TellAutoAccepted(uid, Loc.GetString(proto.Name));
            else
                proposal.Waiting.Add(uid);
        }

        // Everyone in it says yes to everything: nothing to wait for.
        if (proposal.Waiting.Count == 0)
        {
            CompleteGroupProposal(group, proposal);
            return;
        }

        group.Pending = proposal;
        foreach (var uid in proposal.Waiting)
        {
            PopupTo(Loc.GetString("intimacy-proposal-popup", ("user", Ident(actor)), ("what", Loc.GetString(proto.Name))),
                uid, uid, PopupType.Medium);
        }

        RefreshGroup(group);
    }

    /// <summary>
    ///     One group proposal at a time, and not too many in a row. A click that can't do anything says why.
    /// </summary>
    private bool CanProposeToGroup(Group group, EntityUid actor)
    {
        if (group.Pending is { } pending && pending.From != actor)
        {
            PopupTo(pending.Waiting.Contains(actor)
                    ? Loc.GetString("intimacy-proposal-answer-first")
                    : Loc.GetString("intimacy-group-proposal-wait", ("user", Ident(pending.From))),
                actor, actor, PopupType.SmallCaution);
            return false;
        }

        var now = _timing.CurTime;
        if (group.NextProposal.TryGetValue(actor, out var next) && now < next)
        {
            PopupTo(Loc.GetString("intimacy-proposal-too-soon"), actor, actor, PopupType.SmallCaution);
            return false;
        }

        group.NextProposal[actor] = now + ProposalCooldown;
        return true;
    }

    private void OnGroupRespond(EntityUid target, IntimacyPanelComponent comp, IntimacyGroupRespondMessage msg)
    {
        var actor = msg.Actor;
        if (!IsOpenOn(actor, target) || !_groupOf.TryGetValue(actor, out var group) || group.Pending is not { } pending)
            return;

        if (pending.From == actor)
        {
            if (!msg.Accept)
            {
                group.Pending = null;
                RefreshGroup(group);
            }

            return;
        }

        if (!pending.Waiting.Contains(actor))
            return;

        if (!msg.Accept)
        {
            group.Pending = null;
            PopupTo(Loc.GetString("intimacy-proposal-declined", ("target", Ident(actor))),
                pending.From, pending.From, PopupType.Medium);

            var what = GroupProposalName(pending);
            foreach (var uid in group.Members)
            {
                if (uid != actor && uid != pending.From && !TerminatingOrDeleted(uid))
                {
                    PopupTo(Loc.GetString("intimacy-group-proposal-declined", ("target", Ident(actor)), ("what", what)),
                        uid, uid, PopupType.Medium);
                }
            }

            RefreshGroup(group);
            return;
        }

        pending.Waiting.Remove(actor);
        if (pending.Waiting.Count > 0)
        {
            RefreshGroup(group);
            return;
        }

        CompleteGroupProposal(group, pending);
    }

    /// <summary>
    ///     Everyone asked said yes: do it, if it still can be done.
    /// </summary>
    private void CompleteGroupProposal(Group group, GroupProposal pending)
    {
        group.Pending = null;
        switch (pending.Kind)
        {
            case IntimacyProposalKind.Arrangement when _proto.TryIndex<IntimacyArrangementPrototype>(pending.Id, out var proto):
                // Things may have changed while everyone answered.
                if (pending.Cast.Values.Any(uid => !group.Members.Contains(uid))
                    || ArrangementBlocked(proto, pending.Cast, pending.From, null) is { } blocked)
                {
                    var reason = ArrangementBlocked(proto, pending.Cast, pending.From, null) ?? Loc.GetString("intimacy-arr-blocked-changed");
                    foreach (var uid in pending.Cast.Values)
                        PopupTo(reason, uid, uid, PopupType.SmallCaution);
                    break;
                }

                ApplyArrangement(group, proto, pending.Cast, pending.From);
                break;

            case IntimacyProposalKind.GroupActivity when _proto.TryIndex<IntimacyGroupActivityPrototype>(pending.Id, out var activity):
                if (GroupActivityBlocked(group, activity, pending.From) is { } activityBlocked)
                {
                    PopupTo(activityBlocked, pending.From, pending.From, PopupType.SmallCaution);
                    break;
                }

                StartGroupActivity(group, activity, pending.From);
                break;
        }

        RefreshGroup(group);
    }

    private void OnGroupLeave(EntityUid target, IntimacyPanelComponent comp, IntimacyGroupLeaveMessage msg)
    {
        if (IsOpenOn(msg.Actor, target))
            LeaveArrangement(msg.Actor);
    }

    /// <summary>
    ///     Easing out of the group's arrangement needs nobody's permission; everyone goes back to just being close.
    /// </summary>
    private void LeaveArrangement(EntityUid actor)
    {
        if (!_groupOf.TryGetValue(actor, out var group) || group.Arrangement is not { } arrangement)
            return;

        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        if (now < me.NextProposal)
            return;

        me.NextProposal = now + ProposalCooldown;

        NarrateGroup(group, actor, PickLine(new[] { $"intimacy-arr-{Key(arrangement.Id.Id)}-leave", "intimacy-arr-leave" },
            ("user", Ident(actor))));
        EndArrangement(group, arrangement, actor);
        RefreshGroup(group);
    }

    /// <summary>
    ///     Why the arrangement can't be taken with this casting, as <paramref name="viewer"/> reads it, or null.
    ///     <paramref name="cache"/> remembers position checks while many castings are tried.
    /// </summary>
    private string? ArrangementBlocked(
        IntimacyArrangementPrototype proto,
        Dictionary<string, EntityUid> cast,
        EntityUid viewer,
        Dictionary<(string, EntityUid, EntityUid, EntityUid), string?>? cache)
    {
        foreach (var slot in proto.Slots)
        {
            if (!slot.Optional && !cast.ContainsKey(slot.Id))
                return Loc.GetString("intimacy-arr-blocked-size", ("count", proto.RequiredSlots));
        }

        foreach (var pair in proto.Pairs)
        {
            if (!cast.TryGetValue(pair.A, out var a) || !cast.TryGetValue(pair.B, out var b))
                continue;

            if (!TryGetSession(a, b, out _))
            {
                if (pair.Optional)
                    continue;

                if (viewer == a || viewer == b)
                    return Loc.GetString("intimacy-arr-blocked-link-you", ("target", Ident(viewer == a ? b : a)));

                return Loc.GetString("intimacy-arr-blocked-link", ("a", Ident(a)), ("b", Ident(b)));
            }

            if (!_proto.TryIndex(pair.Position, out var position))
                return Loc.GetString("intimacy-arr-blocked-changed");

            var key = (pair.Position.Id, a, b, viewer);
            if (cache == null || !cache.TryGetValue(key, out var reason))
            {
                if (viewer == a)
                    reason = PositionBlocked(position, IntimacyRoleSlot.A, a, b);
                else if (viewer == b)
                    reason = PositionBlocked(position, IntimacyRoleSlot.B, b, a);
                else if (PositionBlocked(position, IntimacyRoleSlot.A, a, b) != null)
                    reason = Loc.GetString("intimacy-arr-blocked-pair", ("a", Ident(a)), ("b", Ident(b)));
                else
                    reason = null;

                cache?.TryAdd(key, reason);
            }

            if (reason != null)
                return reason;
        }

        return null;
    }

    private void ApplyArrangement(Group group, IntimacyArrangementPrototype proto, Dictionary<string, EntityUid> cast, EntityUid by)
    {
        if (group.Activity is { } running)
            EndGroupActivity(group, running, null, silent: true);

        var old = group.Arrangement;
        var arrangement = new Arrangement { Id = proto.ID, Cast = new Dictionary<string, EntityUid>(cast) };
        group.Arrangement = arrangement;

        // Each listed pair of places goes into its position.
        var postures = new Dictionary<EntityUid, IntimacyPosture>();
        var placed = new HashSet<Session>();
        foreach (var pair in proto.Pairs)
        {
            if (!cast.TryGetValue(pair.A, out var a)
                || !cast.TryGetValue(pair.B, out var b)
                || !TryGetSession(a, b, out var session)
                || !_proto.TryIndex(pair.Position, out var position))
            {
                continue;
            }

            SetLinkPosition(session, position, a, pair.Turn);
            placed.Add(session);
            postures.TryAdd(a, position.A.Posture);
            postures.TryAdd(b, position.GetRole(IntimacyRoleSlot.B).Posture);
        }

        FitLinksToArrangement(group, placed);

        foreach (var uid in cast.Values)
        {
            var posture = postures.GetValueOrDefault(uid, IntimacyPosture.Standing);
            if (posture == IntimacyPosture.Lying)
            {
                if (!_standing.IsDown(uid) && _standing.Down(uid, playSound: false, dropHeldItems: false))
                    arrangement.LaidDown.Add(uid);
                else if (old?.LaidDown.Contains(uid) == true)
                    arrangement.LaidDown.Add(uid);

                continue;
            }

            // Up again if a position or the last arrangement laid them down.
            var stand = old?.LaidDown.Remove(uid) == true;
            foreach (var session in SessionsOf(uid))
            {
                stand |= session.LaidDown.Remove(uid);
            }

            if (stand)
                _standing.Stand(uid);
        }

        if (old != null)
        {
            foreach (var uid in old.LaidDown)
            {
                if (!arrangement.LaidDown.Contains(uid) && !TerminatingOrDeleted(uid) && !LaidDownElsewhere(uid, null))
                    _standing.Stand(uid);
            }
        }

        NarrateGroup(group, by, PickLine(SlotKeys($"intimacy-arr-{Key(proto.ID)}", proto, cast, null), CastArgs(cast)));
        ClearCastingCache(group);

        _adminLog.Add(LogType.Intimacy, LogImpact.Low,
            $"{ToPrettyString(by):player} arranged {string.Join(", ", cast.Select(c => $"{ToPrettyString(c.Value)} ({c.Key})"))} into {proto.ID}");
    }

    /// <summary>
    ///     Puts a link into a position for an arrangement: no narration of its own, the arrangement narrates.
    /// </summary>
    private void SetLinkPosition(Session session, IntimacyPositionPrototype position, EntityUid roleA, bool turn)
    {
        session.Position = position.ID;
        session.RoleA = roleA;
        var roleB = session.Other(roleA);

        if (turn)
        {
            var aToB = XformSystem.GetWorldPosition(roleB) - XformSystem.GetWorldPosition(roleA);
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
        }

        if (session.Activity is { Group: null } running && !ActivityStillFits(session, running))
            StopActivity(session, null);

        ApplyEffects(position.Effects, roleA, roleB);
        var changedA = new IntimacyPositionChangedEvent(roleB, position.ID, IntimacyRoleSlot.A);
        RaiseLocalEvent(roleA, ref changedA);
        var changedB = new IntimacyPositionChangedEvent(roleA, position.ID, IntimacyRoleSlot.B);
        RaiseLocalEvent(roleB, ref changedB);
    }

    /// <summary>
    ///     Links of people with a place that the arrangement doesn't list (across from each other, or with someone
    ///     watching) get its fallback position.
    /// </summary>
    private void FitLinksToArrangement(Group group, HashSet<Session>? placed = null)
    {
        if (group.Arrangement is not { } arrangement || !_proto.TryIndex(arrangement.Id, out var proto))
            return;

        if (placed == null)
        {
            placed = new HashSet<Session>();
            foreach (var pair in proto.Pairs)
            {
                if (arrangement.Cast.TryGetValue(pair.A, out var a)
                    && arrangement.Cast.TryGetValue(pair.B, out var b)
                    && TryGetSession(a, b, out var session))
                {
                    placed.Add(session);
                }
            }
        }

        if (!_proto.TryIndex(proto.Fallback, out var fallback))
            return;

        foreach (var member in group.Members)
        {
            foreach (var session in SessionsOf(member))
            {
                if (session.Ended || placed.Contains(session) || session.Position == fallback.ID)
                    continue;

                if (!arrangement.Cast.ContainsValue(session.First) && !arrangement.Cast.ContainsValue(session.Second))
                    continue;

                SetLinkPosition(session, fallback, session.First, turn: false);
            }
        }
    }

    /// <summary>
    ///     Everyone eases out: links back to just being close, anyone laid down stands up.
    /// </summary>
    private void EndArrangement(Group group, Arrangement arrangement, EntityUid? by)
    {
        if (group.Arrangement == arrangement)
            group.Arrangement = null;

        if (group.Activity is { } running)
            EndGroupActivity(group, running, by, silent: true);

        var defaultPosition = _proto.Index(DefaultPosition());
        var people = arrangement.Cast.Values.ToList();
        foreach (var uid in people)
        {
            foreach (var session in SessionsOf(uid).ToArray())
            {
                if (session.Ended || session.Position == defaultPosition.ID)
                    continue;

                SetLinkPosition(session, defaultPosition, session.First, turn: false);
                foreach (var laid in session.LaidDown.ToArray())
                {
                    session.LaidDown.Remove(laid);
                    if (!TerminatingOrDeleted(laid) && !LaidDownElsewhere(laid, null))
                        _standing.Stand(laid);
                }
            }
        }

        foreach (var uid in arrangement.LaidDown)
        {
            if (!TerminatingOrDeleted(uid) && !LaidDownElsewhere(uid, null))
                _standing.Stand(uid);
        }

        arrangement.LaidDown.Clear();
        ClearCastingCache(group);
    }

    /// <summary>
    ///     The ways the group could take each arrangement with <paramref name="viewer"/> in it. Worked out at most
    ///     once a second per viewer: it tries every way of placing everyone.
    /// </summary>
    private List<IntimacyArrangementOption> ArrangementOptions(Group group, EntityUid viewer)
    {
        var now = _timing.CurTime;
        if (_castingCache.TryGetValue(viewer, out var cached) && cached.Expires > now)
            return cached.Options;

        var options = new List<IntimacyArrangementOption>();
        var cache = new Dictionary<(string, EntityUid, EntityUid, EntityUid), string?>();
        foreach (var proto in Arrangements)
        {
            var option = new IntimacyArrangementOption { Arrangement = proto.ID };
            options.Add(option);

            if (group.Members.Count < proto.RequiredSlots)
            {
                option.Blocked = Loc.GetString("intimacy-arr-blocked-size", ("count", proto.RequiredSlots));
                continue;
            }

            // Required places first, then optional ones while there are people for them.
            var slots = proto.Slots.Where(s => !s.Optional).Concat(proto.Slots.Where(s => s.Optional)).ToList();
            var fill = Math.Min(slots.Count, group.Members.Count);
            string? firstReason = null;

            // Every way that works, by the place the viewer would take.
            var byPlace = new Dictionary<int, List<IntimacyCasting>>();
            foreach (var order in Permutations(group.Members, fill))
            {
                if (!order.Contains(viewer))
                    continue;

                var cast = new Dictionary<string, EntityUid>();
                for (var i = 0; i < fill; i++)
                    cast[slots[i].Id] = order[i];

                if (ArrangementBlocked(proto, cast, viewer, cache) is { } reason)
                {
                    firstReason ??= reason;
                    continue;
                }

                var mySlot = cast.First(c => c.Value == viewer).Key;
                var place = proto.Slots.FindIndex(s => s.Id == mySlot);
                if (!byPlace.TryGetValue(place, out var list))
                {
                    list = new List<IntimacyCasting>();
                    byPlace[place] = list;
                }

                list.Add(new IntimacyCasting
                {
                    Cast = proto.Slots.Select(s => cast.TryGetValue(s.Id, out var uid) ? GetNetEntity(uid) : NetEntity.Invalid).ToList(),
                    Text = CastingText(proto, cast, group, viewer),
                    MyPlace = Loc.GetString(proto.Slots[place].Name),
                });
            }

            // One way for each place first, in the arrangement's order, then second ways, and so on: the list always
            // shows every place the viewer could have, not many ways of the same one.
            var places = byPlace.Keys.OrderBy(k => k).ToList();
            for (var round = 0; option.Castings.Count < MaxCastingsShown; round++)
            {
                var added = false;
                foreach (var place in places)
                {
                    if (round >= byPlace[place].Count || option.Castings.Count >= MaxCastingsShown)
                        continue;

                    option.Castings.Add(byPlace[place][round]);
                    added = true;
                }

                if (!added)
                    break;
            }

            if (option.Castings.Count == 0)
                option.Blocked = firstReason ?? Loc.GetString("intimacy-arr-blocked-changed");
        }

        _castingCache[viewer] = (now + CastingCacheLifetime, options);
        return options;
    }

    private void ClearCastingCache(Group group)
    {
        foreach (var member in group.Members)
        {
            _castingCache.Remove(member);
        }
    }

    /// <summary>
    ///     Every ordered choice of <paramref name="count"/> people out of <paramref name="people"/> (at most 24).
    /// </summary>
    private static IEnumerable<List<EntityUid>> Permutations(IReadOnlyList<EntityUid> people, int count)
    {
        var current = new List<EntityUid>(count);
        var used = new bool[people.Count];
        foreach (var result in Recurse())
            yield return result;

        IEnumerable<List<EntityUid>> Recurse()
        {
            if (current.Count == count)
            {
                yield return new List<EntityUid>(current);
                yield break;
            }

            for (var i = 0; i < people.Count; i++)
            {
                if (used[i])
                    continue;

                used[i] = true;
                current.Add(people[i]);
                foreach (var result in Recurse())
                    yield return result;

                current.RemoveAt(current.Count - 1);
                used[i] = false;
            }
        }
    }

    /// <summary>
    ///     "you: in the middle · Sam: behind · Alex watches".
    /// </summary>
    private string CastingText(IntimacyArrangementPrototype proto, Dictionary<string, EntityUid> cast, Group group, EntityUid viewer)
    {
        var parts = new List<string>(group.Members.Count);
        foreach (var slot in proto.Slots)
        {
            if (!cast.TryGetValue(slot.Id, out var uid))
                continue;

            parts.Add(uid == viewer
                ? Loc.GetString("intimacy-ui-casting-you", ("slot", Loc.GetString(slot.Name)))
                : Loc.GetString("intimacy-ui-casting-other", ("name", Identity.Name(uid, EntityManager, viewer)),
                    ("slot", Loc.GetString(slot.Name))));
        }

        foreach (var member in group.Members)
        {
            if (cast.ContainsValue(member))
                continue;

            parts.Add(member == viewer
                ? Loc.GetString("intimacy-ui-casting-you-watch")
                : Loc.GetString("intimacy-ui-casting-watch", ("name", Identity.Name(member, EntityManager, viewer))));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    ///     Arguments for group lines: each place's id ($front, $middle...) is whoever has it.
    /// </summary>
    private (string, object)[] CastArgs(Dictionary<string, EntityUid> cast, EntityUid? user = null)
    {
        var args = new List<(string, object)>(cast.Count + 1);
        foreach (var (slot, uid) in cast)
        {
            args.Add((slot, Ident(uid)));
        }

        if (user != null)
            args.Add(("user", Ident(user.Value)));

        return args.ToArray();
    }

    /// <summary>
    ///     Keys for a group line: now and then one written for an optional place that's filled
    ///     ("[prefix]-[place]-[suffix]"), then the plain one.
    /// </summary>
    private List<string> SlotKeys(string prefix, IntimacyArrangementPrototype? proto, Dictionary<string, EntityUid> cast, string? suffix)
    {
        var keys = new List<string>(4);
        var tail = suffix == null ? string.Empty : $"-{suffix}";
        if (proto != null && _random.Prob(0.5f))
        {
            foreach (var slot in proto.Slots)
            {
                if (slot.Optional && cast.ContainsKey(slot.Id))
                    keys.Add($"{prefix}-{slot.Id}{tail}");
            }
        }

        keys.Add($"{prefix}{tail}");
        return keys;
    }

    #endregion

    #region Group activities

    private void OnGroupActivity(EntityUid target, IntimacyPanelComponent comp, IntimacyGroupActivityMessage msg)
    {
        var actor = msg.Actor;
        if (!IsOpenOn(actor, target)
            || !_groupOf.TryGetValue(actor, out var group)
            || group.Arrangement is not { } arrangement
            || !_proto.TryIndex(arrangement.Id, out var arrangementProto)
            || !arrangementProto.Activities.Contains(msg.Activity)
            || !_proto.TryIndex(msg.Activity, out var activity)
            || !CanProposeToGroup(group, actor))
        {
            return;
        }

        if (GroupActivityBlocked(group, activity, actor) is { } blocked)
        {
            PopupTo(blocked, actor, actor, PopupType.SmallCaution);
            return;
        }

        var proposal = new GroupProposal
        {
            Kind = IntimacyProposalKind.GroupActivity,
            Id = activity.ID,
            From = actor,
            Cast = new Dictionary<string, EntityUid>(arrangement.Cast),
            Expires = _timing.CurTime + GroupProposalLifetime,
        };

        foreach (var uid in Participants(activity, arrangement.Cast))
        {
            if (uid == actor)
                continue;

            if (AutoAccepts(uid))
                TellAutoAccepted(uid, Loc.GetString(activity.Name));
            else
                proposal.Waiting.Add(uid);
        }

        // Nobody else in it, or everyone in it says yes to everything: nothing to ask.
        if (proposal.Waiting.Count == 0)
        {
            StartGroupActivity(group, activity, actor);
            RefreshGroup(group);
            return;
        }

        group.Pending = proposal;
        foreach (var uid in proposal.Waiting)
        {
            PopupTo(Loc.GetString("intimacy-proposal-popup", ("user", Ident(actor)), ("what", Loc.GetString(activity.Name))),
                uid, uid, PopupType.Medium);
        }

        RefreshGroup(group);
    }

    /// <summary>
    ///     Everyone a group activity would involve.
    /// </summary>
    private static HashSet<EntityUid> Participants(IntimacyGroupActivityPrototype activity, Dictionary<string, EntityUid> cast)
    {
        var people = new HashSet<EntityUid>();
        foreach (var link in activity.Links)
        {
            if (cast.TryGetValue(link.Lead, out var lead) && cast.TryGetValue(link.Partner, out var partner))
            {
                people.Add(lead);
                people.Add(partner);
            }
        }

        return people;
    }

    /// <summary>
    ///     The activity a link would do: the first of its list the two bodies and their clothes allow. Null if none.
    /// </summary>
    private IntimacyActivityPrototype? LinkActivity(IntimacyGroupLink link, EntityUid lead, EntityUid partner, EntityUid viewer, out string? reason)
    {
        reason = null;
        foreach (var id in link.Activities)
        {
            if (!_proto.TryIndex(id, out var activity))
                continue;

            if (ActivityRequirementsBlocked(activity, lead, partner, viewer) is { } blocked)
            {
                reason ??= blocked;
                continue;
            }

            return activity;
        }

        return null;
    }

    private string? GroupActivityBlocked(Group group, IntimacyGroupActivityPrototype activity, EntityUid viewer)
    {
        if (group.Arrangement is not { } arrangement)
            return Loc.GetString("intimacy-gact-blocked-arrangement");

        if (!arrangement.Cast.ContainsValue(viewer))
            return Loc.GetString("intimacy-gact-blocked-watcher");

        if (group.Activity?.Id == activity.ID)
            return Loc.GetString("intimacy-blocked-activity-running");

        var any = false;
        foreach (var link in activity.Links)
        {
            if (!arrangement.Cast.TryGetValue(link.Lead, out var lead) || !arrangement.Cast.TryGetValue(link.Partner, out var partner))
            {
                if (link.Optional)
                    continue;

                return Loc.GetString("intimacy-gact-blocked-place");
            }

            if (!TryGetSession(lead, partner, out _))
            {
                if (link.Optional)
                    continue;

                return Loc.GetString("intimacy-arr-blocked-link", ("a", Ident(lead)), ("b", Ident(partner)));
            }

            if (LinkActivity(link, lead, partner, viewer, out var reason) == null)
            {
                if (link.Optional)
                    continue;

                return reason ?? Loc.GetString("intimacy-gact-blocked-place");
            }

            any = true;
        }

        return any ? null : Loc.GetString("intimacy-gact-blocked-place");
    }

    private void StartGroupActivity(Group group, IntimacyGroupActivityPrototype proto, EntityUid by)
    {
        if (group.Arrangement is not { } arrangement)
            return;

        if (group.Activity is { } previous)
            EndGroupActivity(group, previous, null, silent: true);

        var running = new GroupRunning
        {
            Id = proto.ID,
            Owner = group,
            Pace = proto.Paces.Count > 0 ? proto.Paces[0] : IntimacyPace.Slow,
            NextLine = _timing.CurTime + TimeSpan.FromSeconds(4),
            AnatomyKey = GroupAnatomy(proto, arrangement.Cast)?.Key,
        };

        group.Activity = running;
        foreach (var link in proto.Links)
        {
            if (!arrangement.Cast.TryGetValue(link.Lead, out var lead)
                || !arrangement.Cast.TryGetValue(link.Partner, out var partner)
                || !TryGetSession(lead, partner, out var session)
                || LinkActivity(link, lead, partner, lead, out _) is not { } activity)
            {
                continue;
            }

            if (session.Activity != null)
                StopActivity(session, null, silent: true);

            // Go for the version this link asks for when the bodies allow it (one mouth each on someone with both).
            var variant = link.Variant != null && ActivityVariants(activity, lead, partner).Any(v => v.Key == link.Variant)
                ? link.Variant
                : null;

            StartActivity(session, activity, lead, variant, running);
            running.Links.Add(session);
            if (!link.Optional)
                running.Required.Add(session);
        }

        NarrateGroup(group, by, PickLine(GroupLineKeys(running, arrangement, "start"), CastArgs(arrangement.Cast, by)));

        _adminLog.Add(LogType.Intimacy, LogImpact.Low,
            $"{ToPrettyString(by):player} started group activity {proto.ID} with {string.Join(", ", group.Members.Select(m => ToPrettyString(m).ToString()))}");
    }

    private IntimacyGroupAnatomyLines? GroupAnatomy(IntimacyGroupActivityPrototype proto, Dictionary<string, EntityUid> cast)
    {
        foreach (var lines in proto.AnatomyLines)
        {
            var fits = true;
            foreach (var (slot, parts) in lines.Parts)
            {
                if (!cast.TryGetValue(slot, out var uid) || !HasAllGenitals(uid, parts))
                {
                    fits = false;
                    break;
                }
            }

            if (fits)
                return lines;
        }

        return null;
    }

    /// <summary>
    ///     Group line keys, most specific first: these bodies at this stage, an optional place, this stage.
    /// </summary>
    private List<string> GroupLineKeys(GroupRunning running, Arrangement arrangement, string stage)
    {
        var prefix = $"intimacy-gact-{Key(running.Id.Id)}";
        _proto.TryIndex(arrangement.Id, out var arrangementProto);
        var keys = new List<string>(6);
        if (running.AnatomyKey != null)
            keys.AddRange(SlotKeys($"{prefix}-{running.AnatomyKey}", arrangementProto, arrangement.Cast, stage));

        keys.AddRange(SlotKeys(prefix, arrangementProto, arrangement.Cast, stage));
        return keys;
    }

    private void OnGroupStop(EntityUid target, IntimacyPanelComponent comp, IntimacyGroupStopMessage msg)
    {
        var actor = msg.Actor;
        if (!IsOpenOn(actor, target) || !_groupOf.TryGetValue(actor, out var group) || group.Activity is not { } running)
            return;

        StopGroupActivity(group, actor, running);
    }

    private void StopGroupActivity(Group group, EntityUid by, GroupRunning running)
    {
        // Anyone taking part, or with a place, can stop it.
        if (group.Arrangement is not { } arrangement || !arrangement.Cast.ContainsValue(by) || running.Ended)
            return;

        EndGroupActivity(group, running, by, silent: false);
        RefreshGroup(group);
    }

    private void EndGroupActivity(Group group, GroupRunning running, EntityUid? by, bool silent)
    {
        if (running.Ended)
            return;

        running.Ended = true;
        if (group.Activity == running)
            group.Activity = null;

        foreach (var session in running.Links.ToArray())
        {
            if (session.Activity?.Group == running)
                StopActivity(session, null, silent: true);
        }

        running.Links.Clear();

        if (silent || group.Arrangement is not { } arrangement)
            return;

        var speaker = by ?? group.Members.FirstOrDefault();
        if (speaker.IsValid())
            NarrateGroup(group, speaker, PickLine(GroupLineKeys(running, arrangement, "stop").Append("intimacy-gact-stop"), CastArgs(arrangement.Cast, speaker)));
    }

    /// <summary>
    ///     A link's activity stopped (clothes went back on, the link ended): the rest goes on without it unless it was
    ///     a link the group activity can't do without.
    /// </summary>
    private void OnGroupLinkStopped(GroupRunning running, Session session)
    {
        if (running.Ended)
            return;

        running.Links.Remove(session);
        if (!running.Required.Contains(session) && running.Links.Count > 0)
            return;

        EndGroupActivity(running.Owner, running, null, silent: false);
        RefreshGroup(running.Owner);
    }

    private void OnGroupPace(EntityUid target, IntimacyPanelComponent comp, IntimacyGroupPaceMessage msg)
    {
        if (IsOpenOn(msg.Actor, target))
            SetGroupPace(msg.Actor, msg.Pace);
    }

    private void SetGroupPace(EntityUid actor, IntimacyPace pace)
    {
        if (!_groupOf.TryGetValue(actor, out var group)
            || group.Activity is not { } running
            || running.Pace == pace
            || group.Arrangement is not { } arrangement
            || !arrangement.Cast.ContainsValue(actor)
            || !_proto.TryIndex(running.Id, out var proto)
            || !proto.Paces.Contains(pace))
        {
            return;
        }

        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        if (now < me.NextProposal)
            return;

        me.NextProposal = now + TimeSpan.FromSeconds(1);

        var faster = pace > running.Pace;
        running.Pace = pace;
        running.NextLine = now + TimeSpan.FromSeconds(3);
        foreach (var session in running.Links)
        {
            if (session.Activity is { } link && _proto.TryIndex(link.Id, out var linkProto))
                link.Pace = FitPace(linkProto, pace);
        }

        NarrateGroup(group, actor, PickLine(new[] { $"intimacy-group-pace-{Key(pace)}", faster ? "intimacy-group-pace-faster" : "intimacy-group-pace-slower" },
            ("user", Ident(actor))));
        RefreshGroup(group);
    }

    /// <summary>
    ///     The pace a link's own activity takes for the group's: the same, or the closest it has below.
    /// </summary>
    private static IntimacyPace FitPace(IntimacyActivityPrototype activity, IntimacyPace pace)
    {
        if (activity.Paces.Count == 0 || activity.Paces.Contains(pace))
            return pace;

        var best = activity.Paces[0];
        foreach (var candidate in activity.Paces)
        {
            if (candidate <= pace && candidate > best)
                best = candidate;
        }

        return best;
    }

    /// <summary>
    ///     How many activities run around this session's people at once, for spacing out their lines.
    /// </summary>
    private int ConcurrentActivities(Session session)
    {
        var count = 0;
        var seen = new HashSet<Session>();
        foreach (var uid in new[] { session.First, session.Second })
        {
            foreach (var other in SessionsOf(uid))
            {
                if (other.Activity != null && seen.Add(other))
                    count++;
            }
        }

        return count;
    }

    private void UpdateGroups(TimeSpan now)
    {
        if (_groups.Count == 0)
            return;

        foreach (var group in _groups.ToArray())
        {
            if (group.Pending is { } pending && now > pending.Expires)
            {
                group.Pending = null;
                if (!TerminatingOrDeleted(pending.From))
                {
                    PopupTo(Loc.GetString("intimacy-group-proposal-expired", ("what", GroupProposalName(pending))),
                        pending.From, pending.From, PopupType.Medium);
                }

                RefreshGroup(group);
            }

            if (group.Activity is { Ended: false } running)
                TickGroupActivity(group, running, now);
        }
    }

    private void TickGroupActivity(Group group, GroupRunning running, TimeSpan now)
    {
        if (now < running.NextLine || !_proto.TryIndex(running.Id, out var proto) || group.Arrangement is not { } arrangement)
            return;

        var interval = proto.Pick(proto.LineIntervals, running.Pace, 7f);
        running.NextLine = now + TimeSpan.FromSeconds(interval * _random.NextFloat(0.85f, 1.2f));

        // A line about everyone, or one of the links speaks for itself.
        if (running.Links.Count == 0 || _random.Prob(proto.GroupLineChance))
        {
            var speaker = _random.Pick(arrangement.Cast.Values.ToList());
            NarrateGroup(group, speaker, PickLine(GroupLineKeys(running, arrangement, Key(running.Pace)), CastArgs(arrangement.Cast, speaker)));
            return;
        }

        var session = _random.Pick(running.Links);
        if (session.Activity is { } link && link.Group == running && _proto.TryIndex(link.Id, out var linkProto))
            ActivityLine(session, link, linkProto);
    }

    /// <summary>
    ///     A line about climaxing in the middle of the group ("intimacy-gact-[id]-climax-[place]-N").
    /// </summary>
    private string? GroupClimaxLine(Group group, GroupRunning running, EntityUid actor)
    {
        if (group.Arrangement is not { } arrangement)
            return null;

        var slot = arrangement.Cast.FirstOrDefault(c => c.Value == actor).Key;
        var prefix = $"intimacy-gact-{Key(running.Id.Id)}";
        var keys = new List<string>(4);
        if (slot != null)
        {
            if (running.AnatomyKey != null)
                keys.Add($"{prefix}-{running.AnatomyKey}-climax-{slot}");

            keys.Add($"{prefix}-climax-{slot}");
        }

        keys.Add($"{prefix}-climax");
        return PickLine(keys, CastArgs(arrangement.Cast, actor));
    }

    #endregion

    #region State

    private void RefreshGroup(Group group)
    {
        foreach (var member in group.Members.ToArray())
        {
            RefreshPanel(member, force: true);
        }
    }

    /// <summary>
    ///     The group part of <paramref name="actor"/>'s panels: the same in each of them. Null when there's nothing to
    ///     show (no group and nobody waiting on them).
    /// </summary>
    private IntimacyGroupState? BuildGroupState(EntityUid actor)
    {
        var state = new IntimacyGroupState();

        foreach (var (other, targets) in _openOn)
        {
            if (other != actor && targets.Contains(actor) && !IsOpenOn(actor, other) && !TerminatingOrDeleted(other))
            {
                state.Invites.Add(new IntimacyGroupMember
                {
                    Entity = GetNetEntity(other),
                    Name = Identity.Name(other, EntityManager, actor),
                });
            }
        }

        if (!_groupOf.TryGetValue(actor, out var group))
            return state.Invites.Count > 0 ? state : null;

        var arrangement = group.Arrangement;
        IntimacyArrangementPrototype? arrangementProto = null;
        if (arrangement != null)
            _proto.TryIndex(arrangement.Id, out arrangementProto);

        foreach (var member in group.Members)
        {
            if (member == actor)
                continue;

            string? status = null;
            if (arrangement != null && arrangementProto != null)
            {
                var slot = arrangement.Cast.FirstOrDefault(c => c.Value == member).Key;
                status = slot != null && arrangementProto.GetSlot(slot) is { } place
                    ? Loc.GetString(place.Name)
                    : Loc.GetString("intimacy-ui-group-watching");
            }

            state.Members.Add(new IntimacyGroupMember
            {
                Entity = GetNetEntity(member),
                Name = Identity.Name(member, EntityManager, actor),
                Linked = TryGetSession(actor, member, out _),
                Status = status,
            });
        }

        // Arrangements are for three or more.
        if (group.Members.Count < 3)
            return state;

        state.Arrangements = ArrangementOptions(group, actor);

        if (arrangement != null && arrangementProto != null)
        {
            state.Arrangement = arrangement.Id;
            state.ArrangementText = Loc.GetString("intimacy-ui-arrangement-current", ("arrangement", Loc.GetString(arrangementProto.Name)),
                ("cast", CastingText(arrangementProto, arrangement.Cast, group, actor)));

            foreach (var id in arrangementProto.Activities)
            {
                if (!_proto.TryIndex(id, out var activity))
                    continue;

                state.Activities.Add(new IntimacyGroupActivityOption
                {
                    Activity = id,
                    Blocked = GroupActivityBlocked(group, activity, actor),
                });
            }
        }

        if (group.Activity is { } running && _proto.TryIndex(running.Id, out var runningProto))
        {
            var links = new List<string>(running.Links.Count);
            foreach (var session in running.Links)
            {
                if (session.Activity is not { } link || !_proto.TryIndex(link.Id, out var linkProto))
                    continue;

                var partner = session.Other(link.Lead);
                links.Add(Loc.GetString("intimacy-ui-group-link",
                    ("lead", link.Lead == actor ? Loc.GetString("intimacy-ui-you") : Identity.Name(link.Lead, EntityManager, actor)),
                    ("partner", partner == actor ? Loc.GetString("intimacy-ui-you") : Identity.Name(partner, EntityManager, actor)),
                    ("activity", Loc.GetString(linkProto.Name))));
            }

            state.Running = new IntimacyGroupRunning
            {
                Activity = running.Id,
                Pace = running.Pace,
                Paces = runningProto.Paces,
                Text = string.Join("\n", links),
                Mine = arrangement?.Cast.ContainsValue(actor) == true,
            };
        }

        if (group.Pending is { } pending)
        {
            var name = GroupProposalName(pending);

            // What saying yes would mean: who goes where, or what each pair would do.
            string? details = null;
            if (pending.Kind == IntimacyProposalKind.Arrangement
                && _proto.TryIndex<IntimacyArrangementPrototype>(pending.Id, out var castProto))
            {
                details = CastingText(castProto, pending.Cast, group, actor);
            }
            else if (_proto.TryIndex<IntimacyGroupActivityPrototype>(pending.Id, out var proposedActivity))
            {
                details = GroupActivityPreview(proposedActivity, pending.Cast, actor);
            }

            var waiting = string.Join(", ", pending.Waiting.Select(uid => uid == actor
                ? Loc.GetString("intimacy-ui-you")
                : Identity.Name(uid, EntityManager, actor)));

            state.Proposal = new IntimacyGroupProposalState
            {
                FromMe = pending.From == actor,
                NeedsMyAnswer = pending.Waiting.Contains(actor),
                Text = Loc.GetString(pending.From == actor ? "intimacy-group-proposal-mine" : "intimacy-group-proposal-theirs",
                    ("user", Identity.Name(pending.From, EntityManager, actor)), ("what", name)),
                Details = details,
                Waiting = pending.Waiting.Count == 0 ? string.Empty : Loc.GetString("intimacy-group-proposal-waiting", ("waiting", waiting)),
            };
        }

        return state;
    }

    /// <summary>
    ///     What each pair would do in a group activity, one line each ("Sam with you: Make love"), as
    ///     <paramref name="viewer"/> reads it.
    /// </summary>
    private string? GroupActivityPreview(IntimacyGroupActivityPrototype activity, Dictionary<string, EntityUid> cast, EntityUid viewer)
    {
        string Who(EntityUid uid) => uid == viewer ? Loc.GetString("intimacy-ui-you") : Identity.Name(uid, EntityManager, viewer);

        var lines = new List<string>(activity.Links.Count);
        foreach (var link in activity.Links)
        {
            if (!cast.TryGetValue(link.Lead, out var lead)
                || !cast.TryGetValue(link.Partner, out var partner)
                || !TryGetSession(lead, partner, out _)
                || LinkActivity(link, lead, partner, viewer, out _) is not { } linkActivity)
            {
                continue;
            }

            lines.Add(Loc.GetString("intimacy-ui-group-link", ("lead", Who(lead)), ("partner", Who(partner)),
                ("activity", Loc.GetString(linkActivity.Name))));
        }

        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    #endregion

    /// <summary>
    ///     Mistakes in arrangements and group activities the YAML linter can't see.
    /// </summary>
    private void ValidateGroupPrototypes()
    {
        foreach (var arrangement in Arrangements)
        {
            var slotIds = new HashSet<string>();
            foreach (var slot in arrangement.Slots)
            {
                if (!SlotIdPattern.IsMatch(slot.Id) || slot.Id == "user" || !slotIds.Add(slot.Id))
                    Log.Error($"intimacyArrangement {arrangement.ID}: place '{slot.Id}' must be unique, lower case letters only, and not 'user'.");
            }

            if (arrangement.Slots.Count > MaxGroupSize || arrangement.RequiredSlots < 3)
                Log.Error($"intimacyArrangement {arrangement.ID} needs 3 to {MaxGroupSize} places, at least 3 of them required.");

            var postures = new Dictionary<string, IntimacyPosture>();
            foreach (var pair in arrangement.Pairs)
            {
                if (!slotIds.Contains(pair.A) || !slotIds.Contains(pair.B) || pair.A == pair.B)
                {
                    Log.Error($"intimacyArrangement {arrangement.ID}: pair {pair.A}/{pair.B} names a place it doesn't have.");
                    continue;
                }

                if (!_proto.TryIndex(pair.Position, out var position))
                {
                    Log.Error($"intimacyArrangement {arrangement.ID}: no intimacyPosition {pair.Position}.");
                    continue;
                }

                foreach (var (slot, posture) in new[] { (pair.A, position.A.Posture), (pair.B, position.GetRole(IntimacyRoleSlot.B).Posture) })
                {
                    if (postures.TryGetValue(slot, out var existing) && existing != posture)
                        Log.Warning($"intimacyArrangement {arrangement.ID}: place '{slot}' is {existing} in one pair and {posture} in {position.ID}.");
                    else
                        postures.TryAdd(slot, posture);
                }
            }

            if (!_proto.HasIndex(arrangement.Fallback))
                Log.Error($"intimacyArrangement {arrangement.ID}: no fallback intimacyPosition {arrangement.Fallback}.");

            if (!HasLines($"intimacy-arr-{Key(arrangement.ID)}"))
                Log.Warning($"intimacyArrangement {arrangement.ID} has no narration (intimacy-arr-{Key(arrangement.ID)}-1).");

            foreach (var id in arrangement.Activities)
            {
                if (!_proto.TryIndex(id, out var activity))
                {
                    Log.Error($"intimacyArrangement {arrangement.ID}: no intimacyGroupActivity {id}.");
                    continue;
                }

                foreach (var link in activity.Links)
                {
                    if (!slotIds.Contains(link.Lead) || !slotIds.Contains(link.Partner))
                        Log.Error($"intimacyGroupActivity {activity.ID}: link {link.Lead}/{link.Partner} names a place {arrangement.ID} doesn't have.");
                }
            }
        }

        foreach (var activity in _proto.EnumeratePrototypes<IntimacyGroupActivityPrototype>())
        {
            var id = $"intimacy-gact-{Key(activity.ID)}";
            if (!HasLines($"{id}-start") || !activity.Paces.Any(p => HasLines($"{id}-{Key(p)}")))
                Log.Warning($"intimacyGroupActivity {activity.ID} is missing start or pace narration ({id}-start-1, {id}-slow-1).");
        }

        foreach (var finish in Finishes)
        {
            if (!HasLines($"intimacy-finish-{Key(finish.ID)}"))
                Log.Warning($"intimacyFinish {finish.ID} has no narration (intimacy-finish-{Key(finish.ID)}-1).");
        }
    }
}
