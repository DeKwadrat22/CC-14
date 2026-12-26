using Content.Shared._ClawCommand.Cabinet;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Shared.Prototypes;

namespace Content.Server._ClawCommand.Cabinet;

public sealed partial class SpareIdCabinetGuardSystem : SharedSpareIdCabinetGuardSystem
{
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedMindSystem _mind = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
        SubscribeLocalEvent<MindContainerComponent, MindAddedMessage>(OnMindAdded);
    }

    // Keep the prediction hint right as players spawn and move between bodies.
    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        SetClearance(args.Mob, args.JobId != null && JobTrusted(args.JobId, DefaultDepartments));
    }

    private void OnMindAdded(EntityUid uid, MindContainerComponent component, MindAddedMessage args)
    {
        SetClearance(uid, MindTrusted(uid, DefaultDepartments));
    }

    protected override bool HasClearance(EntityUid user, SpareIdCabinetGuardComponent guard)
    {
        // Decided from the job of whoever is in the body, never from the ID or access they carry.
        var trusted = MindTrusted(user, guard.Departments);
        SetClearance(user, trusted);
        return trusted;
    }

    private bool MindTrusted(EntityUid body, IEnumerable<ProtoId<DepartmentPrototype>> departments)
    {
        return _mind.TryGetMind(body, out var mindId, out _)
            && _jobs.MindTryGetJobId(mindId, out var job)
            && job is { } jobId
            && JobTrusted(jobId, departments);
    }

    private bool JobTrusted(string job, IEnumerable<ProtoId<DepartmentPrototype>> departments)
    {
        foreach (var department in departments)
        {
            if (_jobs.JobIsInDepartment(job, department))
                return true;
        }

        return false;
    }

    private void SetClearance(EntityUid body, bool trusted)
    {
        if (trusted)
            EnsureComp<SpareIdClearanceComponent>(body);
        else
            RemComp<SpareIdClearanceComponent>(body);
    }
}
