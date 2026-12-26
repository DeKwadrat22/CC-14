using Content.Server.Chat.Systems;
using Content.Server.ClawCommand.Cabinet;
using Content.Server._ClawCommand.Station.Components;
using Content.Server.GameTicking;
using Content.Server.Station.Components;
using Content.Shared.Access.Components;
using Content.Shared.Access;
using Robust.Shared.Prototypes;
using System.Linq;
using Content.Server.Doors.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Access.Systems;
using Content.Server.ClawCommand.Cabinet.Events;
using Content.Shared.GameTicking;

namespace Content.Server._ClawCommand.Station.Systems;

public sealed partial class EmergencyAccessMedbayStateSystem : EntitySystem
{
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private AirlockSystem _airlockSystem = default!;
    [Dependency] private AccessReaderSystem _accessReaderSystem = default!;

    private bool _eaEnabled = true;
    private TimeSpan _acoDelay = TimeSpan.FromMinutes(10);
    private int _maxDoctorsForEA = 1;
    private ISawmill _log = default!;

    public override void Initialize()
    {

        SubscribeLocalEvent<EmergencyAccessMedbayStateComponent, PlayerJobAddedEvent>(OnPlayerJobAdded);
        SubscribeLocalEvent<EmergencyAccessMedbayStateComponent, PlayerJobsRemovedEvent>(OnPlayerJobsRemoved); _log = Logger.GetSawmill("mapsel");

        base.Initialize();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_ticker.RunLevel != GameRunLevel.InRound)
            return;

        var currentTime = _ticker.RoundDuration();
        if (currentTime < _acoDelay)
            return;

        var query = EntityQueryEnumerator<EmergencyAccessMedbayStateComponent>();
        while (query.MoveNext(out var station, out var captainState))
        {

            if (captainState.DoctorCount <= _maxDoctorsForEA)
                HandleNoDoctors(station, captainState, currentTime);
            else
            {
                // Claw Command - only announce and walk the airlocks if the access was actually opened, and not
                // again within the cooldown.
                if (captainState.IsAAInPlay && (!captainState.AccessOpen || currentTime >= captainState.NextToggle))
                {
                    captainState.IsAAInPlay = false;
                    if (!captainState.AccessOpen)
                        continue;

                    captainState.AccessOpen = false;
                    captainState.NextToggle = currentTime + captainState.ToggleCooldown;
                    _chat.DispatchStationAnnouncement(station, Loc.GetString(captainState.RevokeACOMessage), colorOverride: Color.Yellow);

                    var qquery = EntityQueryEnumerator<AirlockComponent>();
                    while (qquery.MoveNext(out var airlockID, out var airlockComp))
                    {

                        if (_accessReaderSystem.GetMainAccessReader(airlockID, out var mainReader))
                        {

                            if (mainReader.Value.Comp.AccessLists.Any(list => list.Contains("Medical")))
                            {

                                _airlockSystem.SetEmergencyAccess((airlockID, airlockComp), false);
                            }
                        }

                    }
                }
            }
        }
    }

    private void OnPlayerJobAdded(Entity<EmergencyAccessMedbayStateComponent> ent, ref PlayerJobAddedEvent args)
    {
        if (args.JobPrototypeId == "ChiefMedicalOfficer" ||
         args.JobPrototypeId == "MedicalDoctor" ||
          args.JobPrototypeId == "Chemist" ||
          args.JobPrototypeId == "Paramedic")
        {
            ent.Comp.IsAAInPlay = true;
            ent.Comp.DoctorCount += 1;
        }
    }

    private void OnPlayerJobsRemoved(Entity<EmergencyAccessMedbayStateComponent> ent, ref PlayerJobsRemovedEvent args)
    {
        if (!args.PlayerJobs.Contains("ChiefMedicalOfficer") &&
            !args.PlayerJobs.Contains("MedicalDoctor") &&
            !args.PlayerJobs.Contains("Chemist") &&
            !args.PlayerJobs.Contains("Paramedic"))
            return;
        ent.Comp.DoctorCount -= 1;
        if (ent.Comp.DoctorCount < 0)
            ent.Comp.DoctorCount = 0;
    }


    /// <summary>
    /// Handles cases for when there is no captain
    /// </summary>
    /// <param name="station"></param>
    /// <param name="EmergencyAccessMedbayState"></param>
    private void HandleNoDoctors(Entity<EmergencyAccessMedbayStateComponent?> station, EmergencyAccessMedbayStateComponent captainState, TimeSpan currentTime)
    {

        if (CheckUnlockAA(captainState, currentTime) && currentTime >= captainState.NextToggle)
        {
            captainState.IsAAInPlay = true;
            captainState.AccessOpen = true;
            captainState.NextToggle = currentTime + captainState.ToggleCooldown;
            _chat.DispatchStationAnnouncement(station, Loc.GetString(captainState.AAUnlockedMessage), colorOverride: Color.Yellow);

            // Extend access of spare id lockers to command so they can access emergency AA
            var query = EntityQueryEnumerator<AirlockComponent>();
            while (query.MoveNext(out var airlockID, out var airlockComp))
            {

                if (_accessReaderSystem.GetMainAccessReader(airlockID, out var mainReader))
                {

                    if (mainReader.Value.Comp.AccessLists.Any(list => list.Contains("Medical")))
                    {

                        _airlockSystem.SetEmergencyAccess((airlockID, airlockComp), true);
                    }
                }

            }
        }
    }

    /// <summary>
    /// Checks the conditions for if AA should be unlocked
    /// If time is null its condition is ignored
    /// </summary>
    /// <param name="EmergencyAccessMedbayState"></param>
    /// <returns>True if conditions are met for AA to be unlocked, False otherwise</returns>
    private bool CheckUnlockAA(EmergencyAccessMedbayStateComponent captainState, TimeSpan? currentTime)
    {
        if (captainState.IsAAInPlay || !_eaEnabled)
            return false;
        return currentTime == null || currentTime > _acoDelay;
    }
}
