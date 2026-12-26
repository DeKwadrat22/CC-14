using System.Globalization;
using System.Linq;
using System.Numerics;
using Content.Server.Administration.Managers;
using Content.Server.Administration.Systems;
using Content.Server.GameTicking.Events;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mind;
using Content.Shared.Players;
using Content.Shared.Preferences;
using Content.Shared.Random;
using Content.Shared.Random.Helpers;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
using Content.Shared.Roles.Jobs;
using Content.Shared.Spawners.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using Content.Shared.Chat;
using Content.Shared.Shuttles.Components;

namespace Content.Server.GameTicking
{
    public sealed partial class ServerGameTicker
    {
        [Dependency] private IAdminManager _adminManager = default!;
        [Dependency] private SharedJobSystem _jobs = default!;
        [Dependency] private AdminSystem _admin = default!;
        [Dependency] private SharedCryostorageSystem _cryostorage = default!; // Claw Command

        public static readonly EntProtoId ObserverPrototypeName = "MobObserver";
        public static readonly EntProtoId AdminObserverPrototypeName = "AdminObserver";

        /// <summary>
        /// How many players have joined the round through normal methods.
        /// Useful for game rules to look at. Doesn't count observers, people in lobby, etc.
        /// </summary>
        public int PlayersJoinedRoundNormally;

        // Mainly to avoid allocations.
        private readonly List<EntityCoordinates> _possiblePositions = new();

        private List<EntityUid> GetSpawnableStations()
        {
            var spawnableStations = new List<EntityUid>();
            var query = EntityQueryEnumerator<StationJobsComponent, StationSpawningComponent>();
            while (query.MoveNext(out var uid, out _, out _))
            {
                spawnableStations.Add(uid);
            }

            return spawnableStations;
        }

        private void SpawnPlayers(List<ICommonSession> readyPlayers,
            Dictionary<NetUserId, HumanoidCharacterProfile> profiles,
            bool force)
        {
            // Allow game rules to spawn players by themselves if needed. (For example, nuke ops or wizard)
            RaiseLocalEvent(new RulePlayerSpawningEvent(readyPlayers, profiles, force));

            var playerNetIds = readyPlayers.Select(o => o.UserId).ToHashSet();

            // RulePlayerSpawning feeds a readonlydictionary of profiles.
            // We need to take these players out of the pool of players available as they've been used.
            if (readyPlayers.Count != profiles.Count)
            {
                var toRemove = new RemQueue<NetUserId>();

                foreach (var (player, _) in profiles)
                {
                    if (playerNetIds.Contains(player))
                        continue;

                    toRemove.Add(player);
                }

                foreach (var player in toRemove)
                {
                    profiles.Remove(player);
                }
            }

            var spawnableStations = GetSpawnableStations();
            var assignedJobs = _stationJobs.AssignJobs(profiles, spawnableStations);

            _stationJobs.AssignOverflowJobs(ref assignedJobs, playerNetIds, profiles, spawnableStations);

            // Calculate extended access for stations.
            var stationJobCounts = spawnableStations.ToDictionary(e => e, _ => 0);
            foreach (var (netUser, (job, station)) in assignedJobs)
            {
                if (job == null)
                {
                    var playerSession = _playerManager.GetSessionById(netUser);
                    var evNoJobs = new NoJobsAvailableSpawningEvent(playerSession); // Used by gamerules to wipe their antag slot, if they got one
                    RaiseLocalEvent(evNoJobs);

                    _chatManager.DispatchServerMessage(playerSession, Loc.GetString("job-not-available-wait-in-lobby"));
                }
                else
                {
                    stationJobCounts[station] += 1;
                }
            }

            _stationJobs.CalcExtendedAccess(stationJobCounts);

            // Spawn everybody in!
            foreach (var (player, (job, station)) in assignedJobs)
            {
                if (job == null)
                    continue;

                SpawnPlayer(_playerManager.GetSessionById(player), profiles[player], station, job, false);
            }

            RefreshLateJoinAllowed();

            // Allow rules to add roles to players who have been spawned in. (For example, on-station traitors)
            RaiseLocalEvent(new RulePlayerJobsAssignedEvent(
                assignedJobs.Keys.Select(x => _playerManager.GetSessionById(x)).ToArray(),
                profiles,
                force));
        }

        private void SpawnPlayer(ICommonSession player,
            EntityUid station,
            string? jobId = null,
            bool lateJoin = true,
            bool silent = false)
        {
            var character = GetPlayerProfile(player);

            var jobBans = _banManager.GetJobBans(player.UserId);
            if (jobBans == null || jobId != null && jobBans.Contains(jobId)) //TODO: use IsRoleBanned directly?
                return;

            if (jobId != null)
            {
                var jobs = new List<ProtoId<JobPrototype>> { jobId };
                var ev = new IsRoleAllowedEvent(player, jobs, null);
                RaiseLocalEvent(ref ev);
                if (ev.Cancelled)
                    return;
            }

            SpawnPlayer(player, character, station, jobId, lateJoin, silent);
        }

        private void SpawnPlayer(ICommonSession player,
            HumanoidCharacterProfile character,
            EntityUid station,
            string? jobId = null,
            bool lateJoin = true,
            bool silent = false)
        {
            // Can't spawn players with a dummy ticker!
            if (DummyTicker)
                return;

            if (station == EntityUid.Invalid)
            {
                var stations = GetSpawnableStations();
                Random.Shuffle(stations);
                if (stations.Count == 0)
                    station = EntityUid.Invalid;
                else
                    station = stations[0];
            }

            if (lateJoin && DisallowLateJoin)
            {
                JoinAsObserver(player);
                return;
            }

            //Claw Command Ghost system return to round, check for whether the character isn't the same.
            if (!Cfg.GetCVar(CCVars.GhostAllowSameCharacter) && lateJoin && !_adminManager.IsAdmin(player) && !CheckGhostReturnToRound(player, character, out var checkAvoid))
            {
                var message = checkAvoid
                    ? Loc.GetString("ghost-respawn-same-character-slightly-changed-name")
                    : Loc.GetString("ghost-respawn-same-character");
                var wrappedMessage = Loc.GetString("chat-manager-server-wrap-message", ("message", message));

                _chatManager.ChatMessageToOne(ChatChannel.Server, message, wrappedMessage,
                    default, false, player.Channel, Color.Red);

                return;
            }

            string speciesId;
            if (_randomizeCharacters)
            {
                var weightId = Cfg.GetCVar(CCVars.ICRandomSpeciesWeights);

                // If blank, choose a round start species.
                if (string.IsNullOrEmpty(weightId))
                {
                    var roundStart = new List<ProtoId<SpeciesPrototype>>();

                    var speciesPrototypes = ProtoMan.EnumeratePrototypes<SpeciesPrototype>();
                    foreach (var proto in speciesPrototypes)
                    {
                        if (proto.RoundStart)
                            roundStart.Add(proto.ID);
                    }

                    speciesId = roundStart.Count == 0
                        ? HumanoidCharacterProfile.DefaultSpecies
                        : Random.Pick(roundStart);
                }
                else
                {
                    var weights = ProtoMan.Index<WeightedRandomSpeciesPrototype>(weightId);
                    speciesId = weights.Pick(Random);
                }

                // The random profile must retain the job priorities set by the player
                var jobs = character.JobPriorities;
                character = HumanoidCharacterProfile.RandomWithSpecies(speciesId).WithJobPriorities(jobs);

                // This does not utilize overflow job slots, so if the character profile
                // had no available job priorities (ie Captain on Dev) set, then the player will spawn as a ghost
            }

            // We raise this event to allow other systems to handle spawning this player themselves. (e.g. late-join wizard, etc)
            var bev = new PlayerBeforeSpawnEvent(player, character, jobId, lateJoin, station);
            RaiseLocalEvent(bev);

            // Do nothing, something else has handled spawning this player for us!
            if (bev.Handled)
            {
                PlayerJoinGame(player, silent);
                return;
            }

            // Figure out job restrictions
            var restrictedRoles = new HashSet<ProtoId<JobPrototype>>();
            var ev = new GetDisallowedJobsEvent(player, restrictedRoles);
            RaiseLocalEvent(ref ev);

            var jobBans = _banManager.GetJobBans(player.UserId);
            if (jobBans != null)
                restrictedRoles.UnionWith(jobBans);

            // Pick best job best on prefs.
            jobId ??= _stationJobs.PickBestAvailableJobWithPriority(station,
                character.JobPriorities,
                true,
                restrictedRoles);
            // If no job available, stay in lobby, or if no lobby spawn as observer
            if (jobId is null)
            {
                if (!LobbyEnabled)
                {
                    JoinAsObserver(player);
                }

                var evNoJobs = new NoJobsAvailableSpawningEvent(player); // Used by gamerules to wipe their antag slot, if they got one
                RaiseLocalEvent(evNoJobs);

                _chatManager.DispatchServerMessage(player,
                    Loc.GetString("game-ticker-player-no-jobs-available-when-joining"));
                return;
            }

            DoSpawn(player, character, station, jobId, silent, out var mob, out var jobPrototype, out var jobName);

            // _ClawCommand: defer the latejoin "has arrived at the station" announcement until
            // the player actually steps off the arrivals shuttle onto the station grid. When
            // PendingClockInComponent is present, ArrivalsSystem owns the announcement and fires
            // it on EntParentChangedMessage. Players who bypass arrivals (direct spawn modes,
            // wizard, nukeops, etc.) still get the announcement immediately here.
            if (lateJoin && !silent && !HasComp<PendingClockInComponent>(mob) && jobPrototype.AnnounceArrival)
            {
                if (jobPrototype.JoinNotifyCrew)
                {
                    _chatSystem.DispatchStationAnnouncement(station,
                        Loc.GetString("latejoin-arrival-announcement-special",
                            ("character", MetaData(mob).EntityName),
                            ("entity", mob),
                            ("job", CultureInfo.CurrentCulture.TextInfo.ToTitleCase(jobName))),
                        Loc.GetString("latejoin-arrival-sender"),
                        playDefaultSound: false,
                        colorOverride: Color.Gold);
                }
                else
                {
                    _chatSystem.DispatchStationAnnouncement(station,
                        Loc.GetString("latejoin-arrival-announcement",
                            ("character", MetaData(mob).EntityName),
                            ("entity", mob),
                            ("job", CultureInfo.CurrentCulture.TextInfo.ToTitleCase(jobName))),
                        Loc.GetString("latejoin-arrival-sender"),
                        playDefaultSound: false);
                }
            }

            _stationJobs.TryAssignJob(station, jobPrototype, player.UserId);

            if (lateJoin)
            {
                Admin.Add(LogType.LateJoin,
                    LogImpact.Medium,
                    $"Player {player.Name} late joined as {character.Name:characterName} on station {Name(station):stationName} with {ToPrettyString(mob):entity} as a {jobName:jobName}.");
            }
            else
            {
                Admin.Add(LogType.RoundStartJoin,
                    LogImpact.Medium,
                    $"Player {player.Name} joined as {character.Name:characterName} on station {Name(station):stationName} with {ToPrettyString(mob):entity} as a {jobName:jobName}.");
            }

            // Make sure they're aware of extended access.
            if (Comp<StationJobsComponent>(station).ExtendedAccess
                && (jobPrototype.ExtendedAccess.Count > 0 || jobPrototype.ExtendedAccessGroups.Count > 0))
            {
                _chatManager.DispatchServerMessage(player, Loc.GetString("job-greet-crew-shortages"));
            }

            if (!silent && TryComp(station, out MetaDataComponent? metaData))
            {
                _chatManager.DispatchServerMessage(player,
                    Loc.GetString("job-greet-station-name", ("stationName", metaData.EntityName)));
            }

            // We raise this event directed to the mob, but also broadcast it so game rules can do something now.
            PlayersJoinedRoundNormally++;
            var aev = new PlayerSpawnCompleteEvent(mob,
                player,
                jobId,
                lateJoin,
                silent,
                PlayersJoinedRoundNormally,
                station,
                character);
            RaiseLocalEvent(mob, aev, true);
        }

        /// <summary>
        /// Creates a mob on the specified station, creates the new mind, equips job-specific starting gear and loadout
        /// </summary>
        public void DoSpawn(
            ICommonSession player,
            HumanoidCharacterProfile character,
            EntityUid station,
            string jobId,
            bool silent,
            out EntityUid mob,
            out JobPrototype jobPrototype,
            out string jobName)
        {
            PlayerJoinGame(player, silent);

            var data = player.ContentData();

            DebugTools.AssertNotNull(data);

            jobPrototype = ProtoMan.Index<JobPrototype>(jobId);

            var mobMaybe = _stationSpawning.SpawnPlayerCharacterOnStation(station, jobId, character);
            DebugTools.AssertNotNull(mobMaybe);
            mob = mobMaybe!.Value;

            var newMind = Mind.CreateMind(data.UserId, Name(mob));
            Mind.SetUserId(newMind, data.UserId);

            _playTimeTrackings.PlayerRolesChanged(player);

            Mind.TransferTo(newMind, mob);

            Role.MindAddJobRole(newMind, silent: silent, jobPrototype: jobId);
            jobName = _jobs.MindTryGetJobName(newMind);
            _admin.UpdatePlayerList(player);
        }

        public void Respawn(ICommonSession player)
        {
            Mind.WipeMind(player);
            Admin.Add(LogType.Respawn, LogImpact.Medium, $"Player {player} was respawned.");

            if (LobbyEnabled)
                PlayerJoinLobby(player);
            else
                SpawnPlayer(player, EntityUid.Invalid);
        }

        /// <inheritdoc/>
        public override void MakeJoinGame(ICommonSession player, EntityUid station, string? jobId = null, bool silent = false)
        {
            if (!_playerGameStatuses.ContainsKey(player.UserId))
                return;

            if (!_userDb.IsLoadComplete(player))
                return;

            SpawnPlayer(player, station, jobId, silent: silent);
        }

        /// <summary>
        /// Causes the given player to join the current game as observer ghost. See also <see cref="SpawnObserver"/>
        /// </summary>
        public void JoinAsObserver(ICommonSession player, bool adminGhost = false) // Claw Command - adminGhost
        {
            // Can't spawn players with a dummy ticker!
            if (DummyTicker)
                return;

            PlayerJoinGame(player);
            SpawnObserver(player, adminGhost);
        }

        /// <summary>
        /// Spawns an observer ghost and attaches the given player to it. If the player does not yet have a mind, the
        /// player is given a new mind with the observer role. Otherwise, the current mind is transferred to the ghost.
        /// </summary>
        public void SpawnObserver(ICommonSession player, bool adminGhost = false) // Claw Command - adminGhost
        {
            if (DummyTicker)
                return;

            var makeObserver = false;
            Entity<MindComponent?>? mind = player.GetMind();
            if (mind == null)
            {
                var name = GetPlayerProfile(player).Name;
                var (mindId, mindComp) = Mind.CreateMind(player.UserId, name);
                mind = (mindId, mindComp);
                Mind.SetUserId(mind.Value, player.UserId);
                makeObserver = true;
            }

            var ghost = _ghost.SpawnGhost(mind.Value, session: player, adminGhost: adminGhost); // Claw Command - pass the session so VIP ghosts work from the lobby
            if (makeObserver)
                Role.MindAddRole(mind.Value, "MindRoleObserver");

            Admin.Add(LogType.LateJoin,
                LogImpact.Low,
                $"{player.Name} late joined the round as an Observer with {ToPrettyString(ghost):entity}.");
        }

        #region Spawn Points

        public EntityCoordinates GetObserverSpawnPoint()
        {
            _possiblePositions.Clear();
            var spawnPointQuery = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
            while (spawnPointQuery.MoveNext(out var point, out var transform))
            {
                if (point.SpawnType != SpawnPointType.Observer
                   || transform.MapUid == null
                   || TerminatingOrDeleted(transform.MapUid.Value))
                {
                    continue;
                }

                _possiblePositions.Add(transform.Coordinates);
            }

            // Fallback to a random grid.
            if (_possiblePositions.Count == 0)
            {
                var query = EntityQueryEnumerator<MapGridComponent>();
                while (query.MoveNext(out var uid, out _))
                {
                    // Band-aid fix cause we aren't queueing observer re-attach.
                    if (!TerminatingOrDeleted(uid))
                        _possiblePositions.Add(new EntityCoordinates(uid, Vector2.Zero));
                }
            }

            if (_possiblePositions.Count != 0)
            {
                // TODO: This is just here for the eye lerping.
                // Ideally engine would just spawn them on grid directly I guess? Right now grid traversal is handling it during
                // update which means we need to add a hack somewhere around it.
                var spawn = Random.Pick(_possiblePositions);
                var toMap = XForm.ToMapCoordinates(spawn);

                if (Map.TryFindGridAt(toMap, out var gridUid, out _) && !TerminatingOrDeleted(gridUid))
                {
                    var gridXform = Transform(gridUid);
                    return new EntityCoordinates(gridUid, Vector2.Transform(toMap.Position, XForm.GetInvWorldMatrix(gridXform)));
                }

                return spawn;
            }

            if (Map.MapExists(DefaultMap))
            {
                var mapUid = Map.GetMapOrInvalid(DefaultMap);
                if (!TerminatingOrDeleted(mapUid))
                    return new EntityCoordinates(mapUid, Vector2.Zero);
            }

            // Just pick a point at this point I guess.
            foreach (var map in Map.GetAllMapIds())
            {
                var mapUid = Map.GetMapOrInvalid(map);
                var meta = MetaData(mapUid);

                if (meta.EntityPaused || TerminatingOrDeleted(mapUid, meta))
                    continue;

                return new EntityCoordinates(mapUid, Vector2.Zero);
            }

            // You REALLY fucked up
            Log.Error("Found no observer spawn points!");
            return EntityCoordinates.Invalid;
        }

        #endregion



        // Claw Command
        private bool CheckGhostReturnToRound(ICommonSession player, HumanoidCharacterProfile character, out bool checkAvoid)
        {
            checkAvoid = false;

            var query = EntityQueryEnumerator<MindComponent>();
            while (query.MoveNext(out var mindId, out var mind))
            {
                if (mind.OriginalOwnerUserId != player.UserId)
                    continue;

                // Claw Command - an observer's mind is created named after whatever character was selected
                // when they clicked "observe", even though that character never entered the round. Counting
                // it here meant merely spectating burned the character for the rest of the shift.
                if (IsSpectatorOnlyMind(mindId))
                    continue;

                // Claw Command - a character that went into cryosleep has left the round, so it may come back.
                if (IsCryostoredMind(mind))
                    continue;

                if (mind.CharacterName == character.Name)
                    return false;

                if (mind.CharacterName == null)
                    continue;

                var similarity = CalculateStringSimilarity(mind.CharacterName, character.Name);
                switch (similarity)
                {
                    case >= 85f:
                        _chatManager.SendAdminAlert(Loc.GetString("ghost-respawn-log-character-almost-same",
                            ("player", player.Name), ("try", false), ("oldName", mind.CharacterName),
                            ("newName", character.Name)));
                        checkAvoid = true;

                        return false;
                    case >= 50f:
                        _chatManager.SendAdminAlert(Loc.GetString("ghost-respawn-log-character-almost-same",
                            ("player", player.Name), ("try", true), ("oldName", mind.CharacterName),
                            ("newName", character.Name)));

                        break;
                }
            }

            return true;
        }

        /// <summary>
        /// Claw Command - true if this mind only ever spectated: it was made by
        /// <see cref="SpawnObserver"/> (which names it after the player's selected profile) and never got a
        /// job, so no character actually went into the round under that name.
        /// </summary>
        /// <remarks>
        /// Playing a character always makes a fresh mind with a job role in <see cref="DoSpawn"/>, so a mind
        /// that carries a job role is a real playthrough and still blocks a return, ghost or not.
        /// </remarks>
        private bool IsSpectatorOnlyMind(EntityUid mindId)
        {
            return Role.MindHasRole<ObserverRoleComponent>(mindId)
                   && !Role.MindHasRole<JobRoleComponent>(mindId);
        }

        /// <summary>
        /// Claw Command - true if the body this mind first spawned into has been put into cryosleep
        /// (moved to the cryostorage paused map), meaning that character is out of the round.
        /// </summary>
        private bool IsCryostoredMind(MindComponent mind)
        {
            if (!TryGetEntity(mind.OriginalOwnedEntity, out var body))
                return false;

            return HasComp<CryostorageContainedComponent>(body.Value)
                   && _cryostorage.IsInPausedMap(body.Value);
        }

        private float CalculateStringSimilarity(string str1, string str2)
        {
            var minLength = Math.Min(str1.Length, str2.Length);
            var matchingCharacters = 0;

            for (var i = 0; i < minLength; i++)
            {
                if (str1[i] == str2[i])
                    matchingCharacters++;
            }

            float maxLength = Math.Max(str1.Length, str2.Length);
            var similarityPercentage = (matchingCharacters / maxLength) * 100;

            return similarityPercentage;
        }


    }
}
