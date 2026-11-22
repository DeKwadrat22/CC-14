using Content.Shared._ClawCommand.Traits;
using Content.Shared._Shitmed.Body;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;

namespace Content.Server._ClawCommand.Traits;

public sealed partial class AmputeeSystem : EntitySystem
{
    [Dependency] private SharedHideableHumanoidLayersSystem _hideable = default!;
    [Dependency] private WoundSystem _wounds = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AmputeeComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<AmputeeComponent> ent, ref ComponentStartup args)
    {
        if (!TryComp<BodyComponent>(ent.Owner, out var body))
            return;

        foreach (var part in ent.Comp.RemoveParts)
        {
            if (!LimbTargetMap.TryGetCategory(part, out var category) ||
                !LimbTargetMap.TryGetOrganByCategory(EntityManager, body, category, out var organ) ||
                !TryComp<WoundableComponent>(organ, out var woundable))
                continue;

            _wounds.AmputateWoundableSafely(organ, woundable);
            HideLayers(ent.Owner, part);
        }
    }

    private void HideLayers(EntityUid uid, TargetBodyPart part)
    {
        if (!TryComp<HideableHumanoidLayersComponent>(uid, out var hideable))
            return;

        var layer = SharedTargetingSystem.ToVisualLayers(part);
        foreach (var sublayer in HumanoidVisualLayersExtension.Sublayers(layer))
            _hideable.SetLayerOcclusion((uid, hideable), sublayer, true, SlotFlags.AMPUTEE);
    }
}
