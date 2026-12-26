using Content.Shared.Roles;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._ClawCommand.Cabinet;

/// <summary>
/// Guards a spare ID cabinet beyond its access lock. Only someone whose job is in one of
/// <see cref="Departments"/> may unlock it, open it or take what is inside, whatever ID or access
/// they carry. Its lock also cannot be forced: anything that pops it open without such a person
/// asking for it (spells, bypass tools, station events) sees it snap shut again.
/// </summary>
[RegisterComponent, NetworkedComponent, Access(typeof(SharedSpareIdCabinetGuardSystem))]
public sealed partial class SpareIdCabinetGuardComponent : Component
{
    /// <summary>
    /// Departments whose members are trusted with the cabinet.
    /// </summary>
    [DataField]
    public List<ProtoId<DepartmentPrototype>> Departments = new(SharedSpareIdCabinetGuardSystem.DefaultDepartments);

    /// <summary>
    /// Shown to anyone else who tries to unlock, open or empty the cabinet.
    /// </summary>
    [DataField]
    public LocId DeniedMessage = "spare-id-cabinet-denied";

    /// <summary>
    /// Shown when something forces the lock open and it snaps back shut.
    /// </summary>
    [DataField]
    public LocId ResistMessage = "spare-id-cabinet-lock-resists";

    /// <summary>
    /// Until when an unlock is expected, because a trusted person just asked for one.
    /// Any unlock outside this window was forced, and is undone.
    /// </summary>
    [ViewVariables]
    public TimeSpan UnlockApprovedUntil;
}

/// <summary>
/// Present on a player's body while their job is trusted with spare ID cabinets.
/// Only a hint so the client can predict the cabinet correctly; the server always decides from the
/// player's actual job.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class SpareIdClearanceComponent : Component
{
    public override bool SendOnlyToOwner => true;
}
