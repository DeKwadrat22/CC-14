// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Logs;
using Content.Server.Afk;
using Content.Server.Ghost;
using Content.Server.Silicons.StationAi;
using Content.Server.Station.Systems;
using Content.Shared._ClawCommand.CCVar;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Roles;
using Content.Shared.Silicons.StationAi;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ClawCommand.Silicons.StationAi;

/// <summary>
/// Claw Command - frees a station AI nobody is playing: after <see cref="ClawCCVars.StationAiVacateMinutes"/> with its
/// player ghosted, disconnected or not touching anything, the player is ghosted, the core emptied and the StationAi
/// job slot reopened, so someone else can join as the AI from the lobby (with their own name and character).
/// A player who leaves the AI for good (ghosting out, being respawned, moving into another body) frees it right away.
/// Moderators can do the same at once with <c>clearai</c>.
/// </summary>
public sealed partial class StationAiVacancySystem : EntitySystem
{
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private IAfkManager _afk = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private ISharedChatManager _chat = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private GhostSystem _ghost = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private ServerStationJobsSystem _jobs = default!;
    [Dependency] private ServerStationSystem _station = default!;
    [Dependency] private StationAiSystem _stationAi = default!;

    public static readonly ProtoId<JobPrototype> AiJob = "StationAi";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    private TimeSpan _nextCheck;

    /// <summary>
    /// When each AI brain was first seen without a player in it.
    /// </summary>
    private readonly Dictionary<EntityUid, TimeSpan> _unattendedSince = new();

    /// <summary>
    /// When each player last did anything (input, chat, commands), in real time like the AFK manager.
    /// </summary>
    private readonly Dictionary<NetUserId, TimeSpan> _lastAction = new();

    /// <summary>
    /// AI brains whose player just left them for good, with who it was; freed on the next update.
    /// </summary>
    private readonly Dictionary<EntityUid, NetUserId?> _left = new();

    /// <summary>
    /// Brains being freed right now, so the mind leaving them during that isn't taken as the player leaving.
    /// </summary>
    private readonly HashSet<EntityUid> _vacating = new();

    public override void Initialize()
    {
        base.Initialize();

        _afk.PlayerDidActionEvent += OnPlayerDidAction;
        SubscribeLocalEvent<PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<StationAiHeldComponent, MindRemovedMessage>(OnMindRemoved);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _afk.PlayerDidActionEvent -= OnPlayerDidAction;
    }

    private void OnPlayerDidAction(ICommonSession session)
    {
        _lastAction[session.UserId] = _timing.RealTime;
    }

    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        // Taking over a body counts as activity: a player stepping into an AI starts with a full allowance.
        _lastAction[args.Player.UserId] = _timing.RealTime;
        _unattendedSince.Remove(args.Entity);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _unattendedSince.Clear();
        _left.Clear();
    }

    private void OnMindRemoved(Entity<StationAiHeldComponent> ent, ref MindRemovedMessage args)
    {
        // Ghosting with a way back (admin ghosts, observing) keeps the mind in the brain and never gets here; ghosting
        // out, a respawn or being moved into another body does.
        if (_vacating.Contains(ent) || TerminatingOrDeleted(ent) || !_stationAi.TryGetCore(ent.Owner, out _))
            return;

        _left[ent] = args.Mind.Comp.UserId;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_left.Count > 0)
        {
            foreach (var (brain, user) in new Dictionary<EntityUid, NetUserId?>(_left))
            {
                _left.Remove(brain);

                // Someone took it over in the meantime (a ghost role, an admin): keep it.
                if (TerminatingOrDeleted(brain) || _mind.TryGetMind(brain, out _, out _))
                    continue;

                var name = Name(brain);
                if (Vacate(brain, null, user))
                    _chat.SendAdminAlert(Loc.GetString("station-ai-vacated-left-admin", ("name", name)));
            }
        }

        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;

        var minutes = _cfg.GetCVar(ClawCCVars.StationAiVacateMinutes);
        if (minutes <= 0)
        {
            _unattendedSince.Clear();
            return;
        }

        var limit = TimeSpan.FromMinutes(minutes);
        var now = _timing.RealTime;
        var seen = new HashSet<EntityUid>();
        var toFree = new List<(EntityUid Brain, string Reason)>();

        var query = EntityQueryEnumerator<StationAiCoreComponent>();
        while (query.MoveNext(out var core, out var coreComp))
        {
            if (!_stationAi.TryGetHeld((core, coreComp), out var held))
                continue;

            var brain = held.Value;
            seen.Add(brain);

            string reason;
            TimeSpan since;
            if (TryComp<ActorComponent>(brain, out var actor))
            {
                _unattendedSince.Remove(brain);
                if (!_lastAction.TryGetValue(actor.PlayerSession.UserId, out since))
                {
                    _lastAction[actor.PlayerSession.UserId] = now;
                    continue;
                }

                reason = "afk";
            }
            else
            {
                // Nobody in it: the player ghosted out or disconnected.
                if (!_unattendedSince.TryGetValue(brain, out since))
                {
                    _unattendedSince[brain] = now;
                    continue;
                }

                reason = "absent";
            }

            if (now - since >= limit)
                toFree.Add((brain, reason));
        }

        foreach (var brain in new List<EntityUid>(_unattendedSince.Keys))
        {
            if (!seen.Contains(brain))
                _unattendedSince.Remove(brain);
        }

        foreach (var (brain, reason) in toFree)
        {
            var name = Name(brain);
            if (!Vacate(brain, null))
                continue;

            _chat.SendAdminAlert(Loc.GetString($"station-ai-vacated-{reason}-admin", ("name", name), ("minutes", minutes)));
        }
    }

    /// <summary>
    /// Ghosts whoever plays <paramref name="brain"/> (they can't go back), empties its core and reopens a StationAi
    /// job slot on its station. The next AI joins into the empty core like at round start.
    /// </summary>
    /// <param name="admin">Who did it, for the admin log; null when it was the timer.</param>
    /// <param name="leftBy">The player who already left it (their mind is gone from the brain).</param>
    /// <returns>False if <paramref name="brain"/> isn't an AI in a core.</returns>
    public bool Vacate(EntityUid brain, ICommonSession? admin, NetUserId? leftBy = null)
    {
        if (!HasComp<StationAiHeldComponent>(brain) || !_stationAi.TryGetCore(brain, out var core) || core.Comp == null)
            return false;

        var station = _station.GetOwningStation(core.Owner);
        var name = Name(brain);

        _vacating.Add(brain);
        NetUserId? userId = leftBy;
        if (_mind.TryGetMind(brain, out var mindId, out var mind))
        {
            userId = mind.UserId;
            _ghost.OnGhostAttempt(mindId, canReturnGlobal: false, viaCommand: true, forced: true, mind: mind);
        }

        // The player held the job; give the slot back to the station.
        if (station != null)
        {
            if (userId is { } user && _jobs.TryGetPlayerJobs(station.Value, user, out var jobs) && jobs.Remove(AiJob) && jobs.Count == 0)
                _jobs.TryRemovePlayerJobs(station.Value, user);

            _jobs.TryAdjustJobSlot(station.Value, AiJob, 1);
        }

        _unattendedSince.Remove(brain);

        _adminLog.Add(LogType.Mind,
            LogImpact.Medium,
            $"Station AI {ToPrettyString(brain):entity} ({name}) was freed {(admin != null ? $"by {admin.Name}" : leftBy != null ? "after its player left it" : "after being left unplayed")}; its core {ToPrettyString(core.Owner):entity} is open for a new AI");

        // Deleting the brain takes it out of the core, which tears down its eye, holograms and core visuals.
        Del(brain);
        _vacating.Remove(brain);
        _left.Remove(brain);
        return true;
    }
}
