using Content.Shared.Body;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Server._ClawCommand.Traits;

[RegisterComponent]
public sealed partial class SyntheticOrgansComponent : Component
{
    [DataField]
    public Dictionary<ProtoId<OrganCategoryPrototype>, EntProtoId> Organs = new()
    {
        ["Heart"] = "OrganSyntheticHeart",
        ["Liver"] = "OrganSyntheticLiver",
        ["Kidneys"] = "OrganSyntheticKidneys",
    };
}
