// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server._ClawCommand.Lewd;
using Content.Shared._ClawCommand.Silicons.StationAi;
using Content.Shared._ClawCommand.CCVar;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.ActionBlocker;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.SSDIndicator;
using Content.Shared.Standing;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - runs the intimacy panel. See <see cref="SharedIntimacySystem"/>.
/// </summary>
/// <remarks>
///     A panel is a bound interface on the partner, opened by the one looking at them. Once both partners have it
///     open on each other they share a <see cref="Session"/>, which holds the position they agreed on, a proposal
///     waiting for an answer and the activity running. Everything a client asks for is checked again here.
/// </remarks>
public sealed partial class IntimacySystem : SharedIntimacySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private ILocalizationManager _loc = default!;
    [Dependency] private INetConfigurationManager _netCfg = default!;
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private IngestionSystem _ingestion = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private RotateToFaceSystem _rotate = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHideableHumanoidLayersSystem _hideable = default!;
    [Dependency] private LewdReservoirSystem _reservoir = default!;
    [Dependency] private SharedVisualBodySystem _visualBody = default!;
    [Dependency] private SharedStationAiHologramSystem _hologram = default!;

    // Claw Command - once a second: every open panel rebuilds its whole state on each poll. Anything a player does
    // already refreshes the panels it touches at once, so this only catches changes like distance and clothing.
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ProposalLifetime = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan SessionGrace = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     The most people one group can hold, and so the most panels one person can have open at once (minus one).
    /// </summary>
    public const int MaxGroupSize = 4;

    /// <summary>
    ///     Who has the panel open on whom. One person can have it open on up to three others at once; their client
    ///     shows all of them in one window.
    /// </summary>
    private readonly Dictionary<EntityUid, List<EntityUid>> _openOn = new();

    /// <summary>
    ///     Every pair session someone is in. Both partners of a session point at the same session.
    /// </summary>
    private readonly Dictionary<EntityUid, List<Session>> _sessionsOf = new();

    private readonly List<Session> _sessionList = new();
    private readonly Dictionary<(EntityUid Actor, EntityUid Target), string> _lastSignature = new();
    private readonly Dictionary<(EntityUid From, EntityUid To), TimeSpan> _lastInvite = new();
    private TimeSpan _nextRefresh;

    public override void Initialize()
    {
        base.Initialize();

        Subs.BuiEvents<IntimacyPanelComponent>(IntimacyUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnPanelOpened);
            subs.Event<BoundUIClosedEvent>(OnPanelClosed);
            // Claw Command - a station AI acts through its character hologram: messages from its player act as the hologram.
            subs.Event(AsBody<IntimacyActMessage>(OnAct));
            subs.Event(AsBody<IntimacyProposePositionMessage>(OnProposePosition));
            subs.Event(AsBody<IntimacyProposeActivityMessage>(OnProposeActivity));
            subs.Event(AsBody<IntimacyRespondMessage>(OnRespond));
            subs.Event(AsBody<IntimacySetPaceMessage>(OnSetPace));
            subs.Event(AsBody<IntimacySetDepthMessage>(OnSetDepth));
            subs.Event(AsBody<IntimacyStopActivityMessage>(OnStopActivity));
            subs.Event(AsBody<IntimacyLeavePositionMessage>(OnLeavePosition));
            subs.Event(AsBody<IntimacySetStatusMessage>(OnSetStatus));
            subs.Event(AsBody<IntimacyVoiceMessage>(OnVoice));
            subs.Event(AsBody<IntimacyTurnPartnerMessage>(OnTurnPartner));
            subs.Event(AsBody<IntimacyClimaxMessage>(OnClimax));
            subs.Event(AsBody<IntimacyLinkMessage>(OnLink));
            subs.Event(AsBody<IntimacyArrangeMessage>(OnArrange));
            subs.Event(AsBody<IntimacyGroupActivityMessage>(OnGroupActivity));
            subs.Event(AsBody<IntimacyGroupRespondMessage>(OnGroupRespond));
            subs.Event(AsBody<IntimacyGroupPaceMessage>(OnGroupPace));
            subs.Event(AsBody<IntimacyGroupStopMessage>(OnGroupStop));
            subs.Event(AsBody<IntimacyGroupLeaveMessage>(OnGroupLeave));
        });

        SubscribeLocalEvent<IntimacyParticipantComponent, EntityTerminatingEvent>(OnParticipantTerminating);

        _proto.PrototypesReloaded += OnPrototypesReloaded;
        ValidatePrototypes();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _proto.PrototypesReloaded -= OnPrototypesReloaded;
    }

    #region Bodies and players

    /// <summary>
    ///     The body <paramref name="uid"/> takes part as. Everyone is their own body, except a station AI, which takes
    ///     part through the character hologram it's projecting. Sessions, panels and every rule work with bodies.
    /// </summary>
    private EntityUid Body(EntityUid uid)
    {
        return _hologram.BodyOf(uid);
    }

    /// <summary>
    ///     The player-controlled entity behind a body: the AI behind its hologram, else the body itself. Panels, popups,
    ///     settings and presence checks go to this one.
    /// </summary>
    private EntityUid Player(EntityUid body)
    {
        return _hologram.ControllerOf(body);
    }

    private ComponentEventHandler<IntimacyPanelComponent, T> AsBody<T>(ComponentEventHandler<IntimacyPanelComponent, T> handler)
        where T : BoundUserInterfaceMessage
    {
        return (uid, comp, msg) =>
        {
            msg.Actor = Body(msg.Actor);
            handler(uid, comp, msg);
        };
    }

    /// <summary>
    ///     A popup at <paramref name="at"/>'s body for <paramref name="to"/>'s player.
    /// </summary>
    private void PopupTo(string message, EntityUid at, EntityUid to, PopupType type = PopupType.Small)
    {
        _popup.PopupEntity(message, Body(at), Player(to), type);
    }

    #endregion

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<IntimacyPositionPrototype>() || args.WasModified<IntimacyActionPrototype>()
            || args.WasModified<IntimacyZonePrototype>() || args.WasModified<IntimacyActivityPrototype>()
            || args.WasModified<IntimacyVoicePrototype>() || args.WasModified<IntimacyMoodPrototype>()
            || args.WasModified<IntimacyAnatomyPrototype>() || args.WasModified<IntimacyGenitalPrototype>()
            || args.WasModified<IntimacyGarmentPrototype>() || args.WasModified<IntimacyClothingWordPrototype>()
            || args.WasModified<IntimacyArrangementPrototype>() || args.WasModified<IntimacyGroupActivityPrototype>()
            || args.WasModified<IntimacyFinishPrototype>())
        {
            ClearCaches();
            ValidatePrototypes();
        }
    }

    #region Sessions

    /// <summary>
    ///     Two people with the panel open on each other. In a group, every linked pair has its own session: its own
    ///     position, proposal and activity, exactly as for a couple.
    /// </summary>
    private sealed class Session
    {
        public EntityUid First;
        public EntityUid Second;

        public ProtoId<IntimacyPositionPrototype> Position;

        /// <summary>
        ///     Who has side A of the position.
        /// </summary>
        public EntityUid RoleA;

        public Proposal? Pending;
        public RunningActivity? Activity;

        /// <summary>
        ///     When each of them can suggest something to the other again. Per pair, so suggesting something to one
        ///     partner never swallows a click meant for another.
        /// </summary>
        public readonly Dictionary<EntityUid, TimeSpan> NextProposal = new(2);

        /// <summary>
        ///     Partners this session laid down, to stand back up when it ends.
        /// </summary>
        public readonly HashSet<EntityUid> LaidDown = new();

        public bool Ended;

        /// <summary>
        ///     Claw Command - what each of them last did on the Touch tab, for the panel's "right now" summary.
        /// </summary>
        public readonly Dictionary<EntityUid, LastTouch> Touches = new();

        /// <summary>
        ///     Claw Command - the last climax (or holding back at the edge), for the "right now" summary.
        /// </summary>
        public LastClimax? Climax;

        /// <summary>
        ///     When it stopped being valid (too far apart, someone can't take part), if it isn't right now. A blip
        ///     shorter than <see cref="SessionGrace"/> (a shove, a stumble) doesn't end it.
        /// </summary>
        public TimeSpan? InvalidSince;

        public bool Has(EntityUid uid) => uid == First || uid == Second;

        public EntityUid Other(EntityUid uid) => uid == First ? Second : First;

        public IntimacyRoleSlot RoleOf(EntityUid uid) => uid == RoleA ? IntimacyRoleSlot.A : IntimacyRoleSlot.B;

        public EntityUid InRole(IntimacyRoleSlot slot) => slot == IntimacyRoleSlot.A ? RoleA : Other(RoleA);
    }

    private readonly record struct LastTouch(
        ProtoId<IntimacyActionPrototype> Action,
        ProtoId<IntimacyZonePrototype> Zone,
        IntimacyFirmness Firmness,
        TimeSpan At);

    private readonly record struct LastClimax(EntityUid Who, ProtoId<IntimacyFinishPrototype> Finish, TimeSpan At);

    private sealed class Proposal
    {
        public IntimacyProposalKind Kind;
        public string Id = string.Empty;
        public EntityUid From;

        /// <summary>
        ///     The side the proposer would take (positions).
        /// </summary>
        public IntimacyRoleSlot FromRole;

        /// <summary>
        ///     Which bodies' version of an activity (see <see cref="IntimacyActivityOption.Variant"/>).
        /// </summary>
        public string? Variant;

        public TimeSpan Expires;
    }

    private sealed class RunningActivity
    {
        public ProtoId<IntimacyActivityPrototype> Id;
        public EntityUid Lead;
        public IntimacyPace Pace;
        public TimeSpan NextLine;
        public TimeSpan NextBeat;

        /// <summary>
        ///     The anatomy lines picked for it, when the bodies fit more than one.
        /// </summary>
        public string? Variant;

        /// <summary>
        ///     Part of a group activity: the group narrates it and sets its pace.
        /// </summary>
        public GroupRunning? Group;

        /// <summary>
        ///     How deep, while a cock is inside one of them (see <see cref="DepthOf"/>).
        /// </summary>
        public IntimacyDepth Depth = IntimacyDepth.Shallow;
    }

    protected override void OpenPanel(EntityUid user, EntityUid target)
    {
        if (!CanPair(Body(user), target, out var reason))
        {
            PopupTo(reason, user, user, PopupType.SmallCaution);
            return;
        }

        EnsureComp<IntimacyPanelComponent>(target);
        if (!_ui.HasUi(target, IntimacyUiKey.Key))
        {
            // A little more than a group's reach, so standing right at the edge doesn't flicker it shut. The server
            // checks the real distance itself: a couple has to stay closer than this.
            _ui.SetUi(target, IntimacyUiKey.Key,
                new InterfaceData("IntimacyBoundUserInterface", GroupRange + 0.3f, requireInputValidation: false));
        }

        _ui.OpenUi(target, IntimacyUiKey.Key, user);
    }

    private void OnPanelOpened(EntityUid target, IntimacyPanelComponent comp, BoundUIOpenedEvent args)
    {
        var actor = Body(args.Actor);
        if (!CanPair(actor, target, out var reason))
        {
            PopupTo(reason, actor, actor, PopupType.SmallCaution);
            _ui.CloseUi(target, IntimacyUiKey.Key, args.Actor);
            return;
        }

        var mine = OpenList(actor);
        if (!mine.Contains(target))
            mine.Add(target);

        _lastSignature.Remove((actor, target));
        EnsureComp<IntimacyParticipantComponent>(actor);

        if (IsOpenOn(target, actor))
            StartSession(target, actor);
        else
            Invite(actor, target);

        RefreshPanel(actor, force: true);

        // That first state goes out in the same tick the panel opens, and a client can get it before it knows about the
        // panel and drop it. Forget it was sent, so the next refresh sends it once more.
        _lastSignature.Remove((actor, target));

        // They show up as someone waiting for an answer in the target's panels.
        RefreshPanel(target, force: true);
    }

    private void OnPanelClosed(EntityUid target, IntimacyPanelComponent comp, BoundUIClosedEvent args)
    {
        var actor = Body(args.Actor);
        if (_openOn.TryGetValue(actor, out var list))
        {
            list.Remove(target);
            if (list.Count == 0)
                _openOn.Remove(actor);
        }

        _lastSignature.Remove((actor, target));

        if (!TryGetSession(actor, target, out var session))
        {
            RefreshPanel(target, force: true);
            return;
        }

        // The panel only reaches so far, so walking off closes it as well: that's drifting apart, and nobody is told
        // the other one drew back (whoever's panel happened to close first isn't the one who left).
        var drifted = !TerminatingOrDeleted(actor) && !TerminatingOrDeleted(target) && !InLinkRange(session);
        EndSession(session, drifted ? null : actor, drifted ? Loc.GetString("intimacy-ended-too-far") : null);

        // Letting go is for both: the other side's panel on them closes too, so nobody is left waiting for someone who
        // isn't coming back (or sees them as someone asking to join). Either can open it again.
        if (IsOpenOn(target, actor) && !TerminatingOrDeleted(actor) && !TerminatingOrDeleted(target))
            _ui.CloseUi(actor, IntimacyUiKey.Key, Player(target));
    }

    private void OnParticipantTerminating(Entity<IntimacyParticipantComponent> ent, ref EntityTerminatingEvent args)
    {
        foreach (var session in SessionsOf(ent).ToArray())
        {
            EndSession(session, null);
        }

        if (_openOn.Remove(ent, out var targets))
        {
            foreach (var target in targets)
            {
                if (!TerminatingOrDeleted(target))
                    _ui.CloseUi(target, IntimacyUiKey.Key, Player(ent.Owner));
            }
        }

        foreach (var (actor, on) in _openOn.ToArray())
        {
            if (on.Remove(ent.Owner) && on.Count == 0)
                _openOn.Remove(actor);
        }

        foreach (var key in _lastSignature.Keys.ToArray())
        {
            if (key.Actor == ent.Owner || key.Target == ent.Owner)
                _lastSignature.Remove(key);
        }
    }

    private List<EntityUid> OpenList(EntityUid actor)
    {
        if (!_openOn.TryGetValue(actor, out var list))
        {
            list = new List<EntityUid>(MaxGroupSize - 1);
            _openOn[actor] = list;
        }

        return list;
    }

    private bool IsOpenOn(EntityUid actor, EntityUid target)
    {
        return _openOn.TryGetValue(actor, out var list) && list.Contains(target);
    }

    private IReadOnlyList<Session> SessionsOf(EntityUid uid)
    {
        return _sessionsOf.TryGetValue(uid, out var list) ? list : Array.Empty<Session>();
    }

    private void StartSession(EntityUid first, EntityUid second)
    {
        if (TryGetSession(first, second, out _))
            return;

        var session = new Session
        {
            First = first,
            Second = second,
            Position = DefaultPosition(),
            RoleA = first,
        };

        AddSessionOf(first, session);
        AddSessionOf(second, session);
        _sessionList.Add(session);

        EnsureComp<IntimacyParticipantComponent>(first);
        EnsureComp<IntimacyParticipantComponent>(second);

        // Anyone already with one of them hears that someone new joined.
        var before = GroupMembers(first).Concat(GroupMembers(second)).Where(u => u != first && u != second).Distinct().ToList();

        RebuildGroups(first, second);

        foreach (var uid in new[] { first, second })
        {
            var partner = session.Other(uid);
            var started = new IntimacySessionStartedEvent(partner);
            RaiseLocalEvent(uid, ref started);
            PopupTo(Loc.GetString("intimacy-connected", ("partner", Identity.Entity(partner, EntityManager))),
                uid, uid, PopupType.Medium);
        }

        foreach (var other in before)
        {
            var newcomer = SessionsOf(other).Any(s => s.Has(first)) ? second : first;
            PopupTo(Loc.GetString("intimacy-group-joined", ("user", Ident(newcomer))), other, other, PopupType.Medium);
        }

        RefreshGroupOf(first);
        NarrateMeeting(session);

        _adminLog.Add(LogType.Intimacy, LogImpact.Low,
            $"{ToPrettyString(Player(first)):player} and {ToPrettyString(Player(second)):player} opened the intimacy panel on each other");
    }

    private void AddSessionOf(EntityUid uid, Session session)
    {
        if (!_sessionsOf.TryGetValue(uid, out var list))
        {
            list = new List<Session>(MaxGroupSize - 1);
            _sessionsOf[uid] = list;
        }

        list.Add(session);
    }

    private void RemoveSessionOf(EntityUid uid, Session session)
    {
        if (!_sessionsOf.TryGetValue(uid, out var list))
            return;

        list.Remove(session);
        if (list.Count == 0)
            _sessionsOf.Remove(uid);
    }

    /// <summary>
    ///     Ends a session. <paramref name="closedBy"/> is the partner who closed their panel, if that's why.
    /// </summary>
    private void EndSession(Session session, EntityUid? closedBy, string? reason = null)
    {
        if (session.Ended)
            return;

        // Whoever else was with them, to refresh afterwards.
        var group = GroupMembers(session.First).ToList();

        session.Ended = true;
        if (session.Activity != null)
            StopActivity(session, null, silent: true);

        RemoveSessionOf(session.First, session);
        RemoveSessionOf(session.Second, session);
        _sessionList.Remove(session);

        foreach (var uid in session.LaidDown)
        {
            if (!TerminatingOrDeleted(uid) && !LaidDownElsewhere(uid, session))
                _standing.Stand(uid);
        }

        RebuildGroups(session.First, session.Second);

        // The others hear who isn't with them any more; the two themselves get their own line below.
        foreach (var uid in group)
        {
            if (session.Has(uid) || TerminatingOrDeleted(uid))
                continue;

            foreach (var gone in new[] { session.First, session.Second })
            {
                if (!TerminatingOrDeleted(gone) && !GroupMembers(uid).Contains(gone))
                    PopupTo(Loc.GetString("intimacy-group-left", ("user", Ident(gone))), uid, uid, PopupType.Medium);
            }
        }

        foreach (var uid in new[] { session.First, session.Second })
        {
            if (TerminatingOrDeleted(uid))
                continue;

            var ended = new IntimacySessionEndedEvent(session.Other(uid));
            RaiseLocalEvent(uid, ref ended);

            if (closedBy != null && uid != closedBy)
            {
                PopupTo(Loc.GetString("intimacy-ended-by-partner",
                    ("partner", Identity.Entity(closedBy.Value, EntityManager))), uid, uid, PopupType.Medium);
            }
            else if (closedBy == null && reason != null)
            {
                // Never silently: say why it ended.
                PopupTo(Loc.GetString("intimacy-ended-reason",
                    ("partner", Identity.Entity(session.Other(uid), EntityManager)), ("reason", reason)), uid, uid, PopupType.Medium);
            }
        }

        foreach (var uid in group)
        {
            if (!TerminatingOrDeleted(uid))
                RefreshPanel(uid, force: true);
        }

        _adminLog.Add(LogType.Intimacy, LogImpact.Low,
            $"Intimate session between {ToPrettyString(Player(session.First)):player} and {ToPrettyString(Player(session.Second)):player} ended");
    }

    /// <summary>
    ///     Whether something other than <paramref name="except"/> still holds <paramref name="uid"/> down.
    /// </summary>
    private bool LaidDownElsewhere(EntityUid uid, Session? except)
    {
        foreach (var other in SessionsOf(uid))
        {
            if (other != except && other.LaidDown.Contains(uid))
                return true;
        }

        return _groupOf.TryGetValue(uid, out var group) && group.Arrangement is { } arrangement && arrangement.LaidDown.Contains(uid);
    }

    /// <summary>
    ///     Tells <paramref name="target"/> that <paramref name="actor"/> opened the panel on them, unless they turned
    ///     invitations off or were told recently.
    /// </summary>
    private void Invite(EntityUid actor, EntityUid target)
    {
        if (!TryComp<ActorComponent>(Player(target), out var targetActor) || !InvitesEnabled(target))
            return;

        var now = _timing.CurTime;
        var key = (actor, target);
        var cooldown = TimeSpan.FromSeconds(Math.Max(0f, Cfg.GetCVar(ClawCCVars.IntimacyInviteCooldown)));
        if (_lastInvite.TryGetValue(key, out var last) && now - last < cooldown)
            return;

        _lastInvite[key] = now;

        var who = Identity.Entity(actor, EntityManager);

        // Someone already sharing a moment gets told it'd make it a group, and that it shows up in their panel.
        var busy = SessionsOf(target).Count > 0;
        PopupTo(Loc.GetString(busy ? "intimacy-invite-popup-group" : "intimacy-invite-popup", ("user", who)),
            target, target, PopupType.Medium);

        var message = Loc.GetString(busy ? "intimacy-invite-chat-group" : "intimacy-invite-chat", ("user", who));
        var wrapped = Loc.GetString("intimacy-narration-wrap", ("message", FormattedMessage.EscapeText(message)));
        _chatManager.ChatMessageToOne(ChatChannel.Subtle, message, wrapped, EntityUid.Invalid, false,
            targetActor.PlayerSession.Channel);
    }

    private bool InvitesEnabled(EntityUid uid)
    {
        return !TryComp<ActorComponent>(Player(uid), out var actor)
               || _netCfg.GetClientCVar(actor.PlayerSession.Channel, ClawCCVars.IntimacyInvites);
    }

    /// <summary>
    ///     Whether the lines <paramref name="uid"/> causes can be read from emote range, or only from right beside
    ///     them (their own panel setting).
    /// </summary>
    private bool NarratesFar(EntityUid uid)
    {
        return !TryComp<ActorComponent>(Player(uid), out var actor)
               || _netCfg.GetClientCVar(actor.PlayerSession.Channel, ClawCCVars.IntimacyNarrationFar);
    }

    /// <summary>
    ///     The player said yes in advance to whatever their partners suggest (<see cref="ClawCCVars.IntimacyAutoAccept"/>).
    /// </summary>
    private bool AutoAccepts(EntityUid uid)
    {
        return TryComp<ActorComponent>(Player(uid), out var actor)
               && _netCfg.GetClientCVar(actor.PlayerSession.Channel, ClawCCVars.IntimacyAutoAccept);
    }

    /// <summary>
    ///     Tells someone who says yes to everything what was just said yes to for them, so nothing happens to them
    ///     unannounced.
    /// </summary>
    private void TellAutoAccepted(EntityUid uid, string what)
    {
        PopupTo(Loc.GetString("intimacy-auto-accepted", ("what", what)), uid, uid, PopupType.Medium);
    }

    private bool AutoReacts(EntityUid uid)
    {
        return TryComp<ActorComponent>(Player(uid), out var actor)
               && _netCfg.GetClientCVar(actor.PlayerSession.Channel, ClawCCVars.IntimacyAutoReact);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> can take part at all: an adult player character, awake and conscious.
    /// </summary>
    private bool CanTakePart(EntityUid uid, out string reason)
    {
        reason = string.Empty;
        var who = Identity.Entity(uid, EntityManager);

        if (!Cfg.GetCVar(ClawCCVars.IntimacyEnabled))
        {
            reason = Loc.GetString("intimacy-disabled");
            return false;
        }

        // A station AI takes part through its character hologram: the body is the hologram, the player the AI. Only the
        // hologram walking with the AI counts, not the copies a broadcast puts on other pads.
        var player = Player(uid);
        if (!TryComp<HumanoidProfileComponent>(uid, out var profile) || !IsOldEnough(profile)
            || player != uid && Body(player) != uid)
        {
            reason = Loc.GetString("intimacy-not-eligible", ("target", who));
            return false;
        }

        if (!HasComp<ActorComponent>(player) || TryComp<SSDIndicatorComponent>(player, out var ssd) && ssd.IsSSD)
        {
            reason = Loc.GetString("intimacy-not-present", ("target", who));
            return false;
        }

        if (!_mobStateSystem.IsAlive(player) || HasComp<SleepingComponent>(player))
        {
            reason = Loc.GetString("intimacy-not-awake", ("target", who));
            return false;
        }

        if (_container.IsEntityInContainer(uid))
        {
            reason = Loc.GetString("intimacy-inside-something", ("target", who));
            return false;
        }

        var eligibility = new IntimacyEligibilityEvent();
        RaiseLocalEvent(uid, ref eligibility);
        if (eligibility.DenyReason is { } denied)
        {
            reason = denied;
            return false;
        }

        return true;
    }

    private bool CanPair(EntityUid user, EntityUid target, out string reason)
    {
        if (user == target)
        {
            reason = Loc.GetString("intimacy-not-eligible", ("target", Identity.Entity(target, EntityManager)));
            return false;
        }

        if (!CanTakePart(user, out reason) || !CanTakePart(target, out reason))
            return false;

        // Already together: nothing more to check but that they're still close.
        if (TryGetSession(user, target, out var existing))
        {
            if (!InLinkRange(existing))
            {
                reason = Loc.GetString("intimacy-verb-too-far");
                return false;
            }

            return true;
        }

        if (!InIntimacyRange(user, target))
        {
            reason = Loc.GetString("intimacy-verb-too-far");
            return false;
        }

        if (!IsOpenOn(user, target) && _openOn.TryGetValue(user, out var mine) && mine.Count >= MaxGroupSize - 1)
        {
            reason = Loc.GetString("intimacy-too-many-panels");
            return false;
        }

        // Linking them would make one group out of both of theirs: it has to stay small enough.
        var joined = new HashSet<EntityUid>(GroupMembers(user));
        joined.Add(user);
        joined.UnionWith(GroupMembers(target));
        joined.Add(target);
        if (joined.Count > MaxGroupSize)
        {
            reason = Loc.GetString("intimacy-group-full", ("max", MaxGroupSize));
            return false;
        }

        return true;
    }

    /// <summary>
    ///     How far apart the two can be and stay together: a couple within arm's reach, people with places in the same
    ///     group arrangement a little further (in front and behind someone between them).
    /// </summary>
    private bool InLinkRange(Session session)
    {
        if (InIntimacyRange(session.First, session.Second))
            return true;

        return _groupOf.TryGetValue(session.First, out var group)
               && group.Arrangement is { } arrangement
               && arrangement.Cast.ContainsValue(session.First)
               && arrangement.Cast.ContainsValue(session.Second)
               && InIntimacyRange(session.First, session.Second, GroupRange);
    }

    /// <summary>
    ///     Why a session that isn't valid any more ended, for the popup.
    /// </summary>
    private string? EndReason(Session session)
    {
        var (a, b) = (session.First, session.Second);
        if (TerminatingOrDeleted(a) || TerminatingOrDeleted(b))
            return null;

        if (!CanTakePart(a, out var reason) || !CanTakePart(b, out reason))
            return reason;

        return InLinkRange(session) ? null : Loc.GetString("intimacy-ended-too-far");
    }

    private bool SessionStillValid(Session session)
    {
        var (a, b) = (session.First, session.Second);
        if (TerminatingOrDeleted(a) || TerminatingOrDeleted(b))
            return false;

        if (!IsOpenOn(a, b) || !IsOpenOn(b, a))
            return false;

        return CanTakePart(a, out _) && CanTakePart(b, out _) && InLinkRange(session);
    }

    /// <summary>
    ///     The session <paramref name="actor"/> is in with <paramref name="target"/>, if both have the panel open
    ///     on each other.
    /// </summary>
    private bool TryGetSession(EntityUid actor, EntityUid target, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Session? session)
    {
        foreach (var candidate in SessionsOf(actor))
        {
            if (!candidate.Ended && candidate.Other(actor) == target)
            {
                session = candidate;
                return true;
            }
        }

        session = null;
        return false;
    }

    /// <summary>
    ///     The session to use when an outside system asks about "the" partner of someone in a group: the one with a
    ///     running activity, else the first.
    /// </summary>
    private Session? MainSession(EntityUid uid)
    {
        Session? first = null;
        foreach (var session in SessionsOf(uid))
        {
            if (session.Ended)
                continue;

            if (session.Activity != null)
                return session;

            first ??= session;
        }

        return first;
    }

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        foreach (var session in _sessionList.ToArray())
        {
            if (session.Ended)
                continue;

            if (session.Pending is { } pending && now > pending.Expires)
            {
                session.Pending = null;
                if (!TerminatingOrDeleted(pending.From))
                {
                    PopupTo(Loc.GetString("intimacy-proposal-expired", ("target", Ident(session.Other(pending.From)))),
                        pending.From, pending.From);
                }

                RefreshBoth(session);
            }

            if (session.Activity is { } activity)
                TickActivity(session, activity, now);
        }

        UpdateGroups(now);

        if (now < _nextRefresh)
            return;

        _nextRefresh = now + RefreshInterval;

        // Claw Command - invite cooldowns only matter for a while; drop old ones so the table doesn't grow forever.
        if (_lastInvite.Count > 0)
        {
            var keep = TimeSpan.FromSeconds(Math.Max(0f, Cfg.GetCVar(ClawCCVars.IntimacyInviteCooldown)));
            foreach (var (key, time) in _lastInvite)
            {
                if (now - time >= keep)
                    _lastInvite.Remove(key);
            }
        }

        foreach (var session in _sessionList.ToArray())
        {
            if (session.Ended)
                continue;

            if (SessionStillValid(session))
            {
                session.InvalidSince = null;
                continue;
            }

            session.InvalidSince ??= now;
            if (now - session.InvalidSince.Value >= SessionGrace || TerminatingOrDeleted(session.First) || TerminatingOrDeleted(session.Second))
                EndSession(session, null, EndReason(session));
        }

        // Panels stay open a little past arm's reach (a group spreads out). Two who stepped apart with them still open
        // on each other pick up again as soon as they're close enough.
        foreach (var (actor, targets) in _openOn.ToArray())
        {
            foreach (var target in targets.ToArray())
            {
                if (actor.Id < target.Id
                    && IsOpenOn(target, actor)
                    && !TryGetSession(actor, target, out _)
                    && CanPair(actor, target, out _))
                {
                    StartSession(actor, target);
                }
            }
        }

        foreach (var actor in _openOn.Keys.ToArray())
        {
            RefreshPanel(actor);
        }
    }

    /// <summary>
    ///     Refreshes every panel of everyone in the session's group: the group part of each panel shows them all.
    /// </summary>
    private void RefreshBoth(Session session)
    {
        RefreshGroupOf(session.First);
        if (!GroupMembers(session.First).Contains(session.Second))
            RefreshPanel(session.Second, force: true);
    }

    private void RefreshGroupOf(EntityUid uid)
    {
        RefreshPanel(uid, force: true);
        foreach (var member in GroupMembers(uid).ToArray())
        {
            if (member != uid)
                RefreshPanel(member, force: true);
        }
    }

    /// <summary>
    ///     Sends <paramref name="actor"/> the state of each of their open panels, if anything in it changed.
    /// </summary>
    private void RefreshPanel(EntityUid actor, bool force = false)
    {
        if (!_openOn.TryGetValue(actor, out var targets) || targets.Count == 0)
            return;

        var group = BuildGroupState(actor);
        foreach (var target in targets.ToArray())
        {
            if (TerminatingOrDeleted(target))
                continue;

            var state = BuildState(actor, target);
            state.Group = group;
            var signature = state.Signature();
            if (!force && _lastSignature.TryGetValue((actor, target), out var last) && last == signature)
                continue;

            _lastSignature[(actor, target)] = signature;
            _ui.ServerSendUiMessage(target, IntimacyUiKey.Key, new IntimacyStateMessage(state), Player(actor));
        }
    }

    /// <summary>
    ///     Sends a line to the panel log of <paramref name="uid"/>: one log for all their panels, so through any one.
    /// </summary>
    private void SendLog(EntityUid uid, string text)
    {
        if (!_openOn.TryGetValue(uid, out var targets))
            return;

        foreach (var target in targets)
        {
            if (TerminatingOrDeleted(target))
                continue;

            _ui.ServerSendUiMessage(target, IntimacyUiKey.Key, new IntimacyLogMessage(text), Player(uid));
            return;
        }
    }
}
