using Content.Server._ClawCommand.BloodCult.Rule;
using Content.Shared.Roles.Jobs;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Objectives.Components;

namespace Content.Server._ClawCommand.BloodCult.Objectives;

/// <summary>
/// Sacrifice the cult's chosen target. Every cultist shares the same target.
/// </summary>
[RegisterComponent, Access(typeof(BloodCultObjectivesSystem))]
public sealed partial class KillTargetCultComponent : Component
{
    [DataField(required: true)]
    public LocId Title;

    /// <summary>
    /// Shown until the cult's target is chosen (round-start cultists get their objective before the rule starts).
    /// </summary>
    [DataField]
    public LocId PendingTitle = "objective-condition-blood-cult-sacrifice-pending-title";

    /// <summary>
    /// Shown once the target's body is gone (offered on the rune), or if there was nobody to choose.
    /// </summary>
    [DataField]
    public LocId DoneTitle = "objective-condition-blood-cult-sacrifice-done-title";

    [ViewVariables]
    public EntityUid? Target;
}

/// <summary>
/// Summon Nar'Sie. Complete once the Dimensional Rending ritual has finished.
/// </summary>
[RegisterComponent, Access(typeof(BloodCultObjectivesSystem))]
public sealed partial class SummonNarsieConditionComponent : Component
{
    [ViewVariables]
    public bool Summoned;
}

public sealed partial class BloodCultObjectivesSystem : EntitySystem
{
    [Dependency] private BloodCultRuleSystem _cultRule = default!;
    [Dependency] private SharedJobSystem _job = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private MobStateSystem _mobState = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KillTargetCultComponent, ObjectiveAssignedEvent>(OnAssigned);
        SubscribeLocalEvent<KillTargetCultComponent, ObjectiveAfterAssignEvent>(OnAfterAssign);
        SubscribeLocalEvent<KillTargetCultComponent, ObjectiveGetProgressEvent>(OnGetProgress);

        SubscribeLocalEvent<SummonNarsieConditionComponent, ObjectiveGetProgressEvent>(OnSummonProgress);
        SubscribeLocalEvent<BloodCultNarsieSummonedEvent>(OnNarsieSummoned);
        SubscribeLocalEvent<BloodCultOfferingTargetChangedEvent>(OnTargetChanged);
    }

    private void OnAssigned(Entity<KillTargetCultComponent> ent, ref ObjectiveAssignedEvent args)
    {
        ent.Comp.Target = _cultRule.GetOfferingTarget();
    }

    private void OnAfterAssign(Entity<KillTargetCultComponent> ent, ref ObjectiveAfterAssignEvent args)
    {
        UpdateTitle(ent, args.Meta);
    }

    private void OnTargetChanged(ref BloodCultOfferingTargetChangedEvent ev)
    {
        var query = EntityQueryEnumerator<KillTargetCultComponent>();
        while (query.MoveNext(out var uid, out var objective))
        {
            objective.Target = ev.Target;
            UpdateTitle((uid, objective));
        }
    }

    private void UpdateTitle(Entity<KillTargetCultComponent> ent, MetaDataComponent? meta = null)
    {
        // Offered (the body is gone), or nobody could be chosen.
        if (ent.Comp.Target is { } gone && TerminatingOrDeleted(gone) ||
            ent.Comp.Target == null && _cultRule.IsObjectiveFinished())
        {
            _metaData.SetEntityName(ent, Loc.GetString(ent.Comp.DoneTitle), meta);
            return;
        }

        if (ent.Comp.Target is not { } target)
        {
            _metaData.SetEntityName(ent, Loc.GetString(ent.Comp.PendingTitle), meta);
            return;
        }

        var jobName = _job.MindTryGetJobName(_mind.TryGetMind(target, out var mindId, out _) ? mindId : null);
        _metaData.SetEntityName(ent, Loc.GetString(ent.Comp.Title, ("targetName", Name(target)), ("job", jobName)), meta);
    }

    private void OnGetProgress(Entity<KillTargetCultComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        // No target yet, or nobody could be chosen: the rule knows which.
        if (ent.Comp.Target is not { } target)
        {
            args.Progress = _cultRule.IsObjectiveFinished() ? 1f : 0f;
            return;
        }

        if (TerminatingOrDeleted(target))
        {
            args.Progress = 1f;
            return;
        }

        args.Progress = !HasComp<MobStateComponent>(target) || _mobState.IsDead(target) ? 1f : 0f;
    }

    private void OnSummonProgress(Entity<SummonNarsieConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = ent.Comp.Summoned ? 1f : 0f;
    }

    private void OnNarsieSummoned(BloodCultNarsieSummonedEvent ev)
    {
        var query = EntityQueryEnumerator<SummonNarsieConditionComponent>();
        while (query.MoveNext(out _, out var condition))
        {
            condition.Summoned = true;
        }
    }
}
