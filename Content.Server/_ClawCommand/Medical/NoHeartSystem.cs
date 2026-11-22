using Content.Shared.Body;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ClawCommand.Medical;

public sealed partial class NoHeartSystem : EntitySystem
{
    private static readonly ProtoId<OrganCategoryPrototype> HeartCategory = new("Heart");

    public static readonly TimeSpan DeathDelay = TimeSpan.FromSeconds(60);

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobStateSystem _mobState = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobStateComponent, OrganInsertedIntoEvent>(OnOrganInserted);
        SubscribeLocalEvent<MobStateComponent, OrganRemovedFromEvent>(OnOrganRemoved);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<NoHeartComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var noHeart, out var state))
        {
            if (state.CurrentState == MobState.Dead || _timing.CurTime < noHeart.DeathAt)
                continue;

            _mobState.ChangeMobState(uid, MobState.Dead);
            RemCompDeferred<NoHeartComponent>(uid);
        }
    }

    private void OnOrganInserted(Entity<MobStateComponent> ent, ref OrganInsertedIntoEvent args)
    {
        if (!IsHeart(args.Organ))
            return;

        RemComp<NoHeartComponent>(ent.Owner);
    }

    private void OnOrganRemoved(Entity<MobStateComponent> ent, ref OrganRemovedFromEvent args)
    {
        if (!IsHeart(args.Organ))
            return;

        var body = ent.Owner;
        if (TerminatingOrDeleted(body))
            return;

        if (HasHeart(body))
        {
            RemComp<NoHeartComponent>(body);
            return;
        }

        var noHeart = EnsureComp<NoHeartComponent>(body);
        noHeart.DeathAt = _timing.CurTime + DeathDelay;
        Dirty(body, noHeart);
    }

    private bool IsHeart(EntityUid organ)
    {
        return TryComp<OrganComponent>(organ, out var organComp) && organComp.Category == HeartCategory;
    }

    private bool HasHeart(EntityUid body)
    {
        if (!TryComp<BodyComponent>(body, out var bodyComp) || bodyComp.Organs is null)
            return false;

        foreach (var organ in bodyComp.Organs.ContainedEntities)
        {
            if (TryComp<OrganComponent>(organ, out var organComp) && organComp.Category == HeartCategory)
                return true;
        }

        return false;
    }
}
