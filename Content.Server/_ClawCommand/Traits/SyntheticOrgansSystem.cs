using System.Numerics;
using Content.Shared._Shitmed.Body;
using Content.Shared.Body;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Server._ClawCommand.Traits;

public sealed partial class SyntheticOrgansSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _container = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SyntheticOrgansComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<SyntheticOrgansComponent> ent, ref ComponentStartup args)
    {
        if (!TryComp<BodyComponent>(ent.Owner, out var body))
            return;

        if (!_container.TryGetContainer(ent.Owner, BodyComponent.ContainerID, out var container))
            return;

        var coords = new EntityCoordinates(ent.Owner, Vector2.Zero);
        var xform = Transform(ent.Owner);

        foreach (var (category, proto) in ent.Comp.Organs)
        {
            if (!LimbTargetMap.TryGetOrganByCategory(EntityManager, body, category, out var oldOrgan))
                continue;

            _container.Remove(oldOrgan, container, force: true);
            QueueDel(oldOrgan);

            var newOrgan = Spawn(proto, coords);
            if (_container.Insert(newOrgan, container, containerXform: xform))
                continue;

            QueueDel(newOrgan);
        }
    }
}
