using System.Collections.Generic;
using Content.Shared._Shitmed.Targeting;

namespace Content.Shared._ClawCommand.Traits;

[RegisterComponent]
public sealed partial class AmputeeComponent : Component
{
    [DataField(required: true)]
    public List<TargetBodyPart> RemoveParts = new();
}
