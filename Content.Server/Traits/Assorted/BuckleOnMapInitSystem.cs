using Content.Shared.Buckle;

namespace Content.Server.Traits.Assorted;

public sealed partial class BuckleOnMapInitSystem : EntitySystem
{
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BuckleOnMapInitComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(EntityUid uid, BuckleOnMapInitComponent component, ref ComponentStartup args)
    {
        var buckle = Spawn(component.Prototype, Transform(uid).Coordinates);
        _buckleSystem.TryBuckle(uid, uid, buckle);
    }
}
