using Content.Shared._ClawCommand.Cabinet;

namespace Content.Client._ClawCommand.Cabinet;

public sealed partial class SpareIdCabinetGuardSystem : SharedSpareIdCabinetGuardSystem
{
    // The client cannot see jobs; the server marks trusted players so we can predict.
    protected override bool HasClearance(EntityUid user, SpareIdCabinetGuardComponent guard)
    {
        return HasComp<SpareIdClearanceComponent>(user);
    }
}
