using Content.Shared.Cabinet;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Ghost.Components;
using Content.Shared.Interaction;
using Content.Shared.Lock;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._ClawCommand.Cabinet;

/// <summary>
/// Keeps spare ID cabinets out of everyone's reach but trusted staff.
/// While locked nobody can open it, since the cabinet cannot open while locked. Once unlocked,
/// only someone whose job is in Command or Security (or above) may open it or take the card,
/// checked against their job rather than their ID, so stolen or copied access does not help.
/// The lock is also immune to being forced: emags and access breakers are refused by the
/// prototype, and any other forced unlock is undone at once.
/// </summary>
public abstract partial class SharedSpareIdCabinetGuardSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ItemCabinetSystem _cabinet = default!;
    [Dependency] private LockSystem _lock = default!;
    [Dependency] private OpenableSystem _openable = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    /// <summary>
    /// Departments trusted with spare ID cabinets unless a cabinet says otherwise.
    /// </summary>
    public static readonly ProtoId<DepartmentPrototype>[] DefaultDepartments =
    [
        "Command",
        "Security",
        "CentralCommand",
        "TaskForce",
    ];

    /// <summary>
    /// How long after a trusted person asks to unlock the cabinet the unlock itself may happen.
    /// </summary>
    private static readonly TimeSpan UnlockApprovalWindow = TimeSpan.FromSeconds(1);

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SpareIdCabinetGuardComponent, LockToggleAttemptEvent>(OnLockToggleAttempt);
        SubscribeLocalEvent<SpareIdCabinetGuardComponent, LockToggledEvent>(OnLockToggled);
        SubscribeLocalEvent<SpareIdCabinetGuardComponent, OpenableOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<SpareIdCabinetGuardComponent, ItemSlotEjectAttemptEvent>(OnEjectAttempt);
        SubscribeLocalEvent<SpareIdCabinetGuardComponent, InteractHandEvent>(OnInteractHand, before: [typeof(ItemSlotsSystem)]);
    }

    /// <summary>
    /// Whether <paramref name="user"/>'s job is trusted with the cabinet.
    /// </summary>
    protected abstract bool HasClearance(EntityUid user, SpareIdCabinetGuardComponent guard);

    /// <summary>
    /// Whether <paramref name="user"/> may unlock, open or empty the cabinet.
    /// </summary>
    public bool IsTrusted(Entity<SpareIdCabinetGuardComponent> ent, EntityUid user)
    {
        // Admin ghosts, the only ghosts that can touch things.
        if (TryComp<GhostComponent>(user, out var ghost))
            return ghost.CanGhostInteract;

        return HasClearance(user, ent.Comp);
    }

    private void OnLockToggleAttempt(Entity<SpareIdCabinetGuardComponent> ent, ref LockToggleAttemptEvent args)
    {
        // Locking it back up is always welcome (it still needs access, as usual).
        if (args.Cancelled || !_lock.IsLocked(ent.Owner))
            return;

        if (IsTrusted(ent, args.User))
        {
            // Verb listings check quietly; only a real attempt makes way for the unlock that follows.
            if (!args.Silent)
                ent.Comp.UnlockApprovedUntil = _timing.CurTime + UnlockApprovalWindow;
            return;
        }

        args.Cancelled = true;
        if (!args.Silent)
            Deny(ent, args.User);
    }

    private void OnLockToggled(Entity<SpareIdCabinetGuardComponent> ent, ref LockToggledEvent args)
    {
        if (args.Locked)
            return;

        if (_timing.CurTime <= ent.Comp.UnlockApprovedUntil)
        {
            ent.Comp.UnlockApprovedUntil = TimeSpan.Zero;
            return;
        }

        // Nobody trusted asked for this: something forced the lock. It does not give.
        _lock.Lock(ent.Owner, null);
        _popup.PopupEntity(Loc.GetString(ent.Comp.ResistMessage), ent.Owner, PopupType.MediumCaution);
    }

    private void OnOpenAttempt(Entity<SpareIdCabinetGuardComponent> ent, ref OpenableOpenAttemptEvent args)
    {
        if (args.Cancelled || args.User is not { } user || IsTrusted(ent, user))
            return;

        args.Cancelled = true;
        Deny(ent, user);
    }

    private void OnEjectAttempt(Entity<SpareIdCabinetGuardComponent> ent, ref ItemSlotEjectAttemptEvent args)
    {
        // Ejects without a user come from the game itself, not from somebody reaching in.
        // No popup here: verb listings ask this quietly. A hand reaching in is answered below.
        if (args.Cancelled || args.User is not { } user || IsTrusted(ent, user))
            return;

        args.Cancelled = true;
    }

    private void OnInteractHand(Entity<SpareIdCabinetGuardComponent> ent, ref InteractHandEvent args)
    {
        // Reaching into an open cabinet that holds something: refuse with a reason, rather than
        // letting the click fall through to closing the door.
        if (args.Handled || IsTrusted(ent, args.User))
            return;

        if (_openable.IsClosed(ent.Owner)
            || !TryComp<ItemCabinetComponent>(ent, out var cabinet)
            || !_cabinet.HasItem((ent.Owner, cabinet)))
            return;

        args.Handled = true;
        Deny(ent, args.User);
    }

    private void Deny(Entity<SpareIdCabinetGuardComponent> ent, EntityUid user)
    {
        _popup.PopupEntity(Loc.GetString(ent.Comp.DeniedMessage), ent.Owner, user, PopupType.SmallCaution);
    }
}
