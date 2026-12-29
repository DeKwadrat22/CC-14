using System.Linq;
using Content.Shared.Spawners.Components; //claw command
using Content.Shared._ClawCommand.Paint;
using Content.Shared.Item;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Body;
using Content.Shared.CCVar;
using Content.Shared.Clothing;
using Content.Shared.DetailExaminable;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.PDA;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Content.Shared.Station.Components;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using JetBrains.Annotations;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Shared.Station.Systems;

public sealed partial class StationSpawningSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ActorSystem _actors = default!;
    [Dependency] private HumanoidProfileSystem _humanoidProfile = default!;
    [Dependency] private IdentitySystem _identity = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedTransformSystem _xformSystem = default!;
    [Dependency] private SharedVisualBodySystem _visualBody = default!;
    [Dependency] private SharedAccessSystem _accessSystem = default!;
    [Dependency] private SharedIdCardSystem _cardSystem = default!;
    [Dependency] private SharedPdaSystem _pdaSystem = default!;
    [Dependency] private ColorPaintSystem _colorPaint = default!; // Claw Command

    /// <summary>
    /// Claw Command - true while <see cref="SpawnPlayerMob"/> equips a player's gear. Only players get the
    /// "no backpack: put the items on the floor" fallback; NPCs, corpses and spawned prototypes behave like upstream
    /// (backpack contents are skipped when there's no backpack), so nothing they spawn outlives them.
    /// </summary>
    private bool _equippingPlayer;

    /// <summary>
    /// Claw Command - which part of a piece of starting gear to hand out: everything, only what is worn or held,
    /// or only what goes into bags.
    /// </summary>
    public enum GearPass : byte
    {
        All,
        Worn,
        Stored,
    }

    /// <summary>
    /// Claw Command - where stray gear can go after the backpack (see <see cref="StowGear"/>).
    /// </summary>
    private static readonly string[] PocketSlots = { "pocket1", "pocket2" };


    [Dependency] private EntityQuery<HandsComponent> _handsQuery;
    [Dependency] private EntityQuery<InventoryComponent> _inventoryQuery;
    [Dependency] private EntityQuery<StorageComponent> _storageQuery;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery;

    /// <summary>
    ///     Equips the data from a `RoleLoadout` onto an entity.
    /// </summary>
    [PublicAPI]
    public void EquipRoleLoadout(EntityUid entity, RoleLoadout loadout, RoleLoadoutPrototype roleProto)
    {
        // Claw Command - worn gear (bags included) first, then what goes into the bags: duty gear before the rest,
        // so a backpack full of extras pushes the extras out, never the sidearm or its ammo.
        EquipRoleLoadout(entity, loadout, roleProto, GearPass.Worn);
        EquipRoleLoadout(entity, loadout, roleProto, GearPass.Stored, spawnFirst: true);
        EquipRoleLoadout(entity, loadout, roleProto, GearPass.Stored, spawnFirst: false);

        EquipRoleName(entity, loadout, roleProto);
    }

    /// <summary>
    /// Claw Command - one part of a role loadout: its worn gear or its stored gear, optionally only the groups that
    /// do (or don't) have <see cref="LoadoutGroupPrototype.SpawnFirst"/>.
    /// </summary>
    [PublicAPI]
    public void EquipRoleLoadout(EntityUid entity, RoleLoadout loadout, RoleLoadoutPrototype roleProto, GearPass pass, bool? spawnFirst = null)
    {
        // Order loadout selections by the order they appear on the prototype.
        foreach (var group in loadout.SelectedLoadouts.OrderBy(x => roleProto.Groups.FindIndex(e => e == x.Key)))
        {
            if (spawnFirst != null
                && ProtoMan.TryIndex(group.Key, out var groupProto)
                && groupProto.SpawnFirst != spawnFirst.Value)
            {
                continue;
            }

            foreach (var items in group.Value)
            {
                if (!ProtoMan.TryIndex(items.Prototype, out var loadoutProto))
                {
                    Log.Error($"Unable to find loadout prototype for {items.Prototype}");
                    continue;
                }

                EquipStartingGear(entity, loadoutProto, raiseEvent: false, customization: LoadoutItemCustomization.From(items), pass: pass);
            }
        }
    }

    /// <summary>
    /// Applies the role's name as applicable to the entity.
    /// </summary>
    [PublicAPI]
    public void EquipRoleName(EntityUid entity, RoleLoadout loadout, RoleLoadoutPrototype roleProto, string? characterName = null) // Claw Command - characterName
    {
        string? name = null;

        if (roleProto.CanCustomizeName)
        {
            name = loadout.EntityName;
        }

        // Claw Command - roles that opt in take the selected character's name before a random one.
        if (string.IsNullOrEmpty(name) && roleProto.UseCharacterName)
            name = characterName;

        if (string.IsNullOrEmpty(name) && ProtoMan.Resolve(roleProto.NameDataset, out var nameData))
        {
            name = Loc.GetString(_random.Pick(nameData.Values));
        }

        if (!string.IsNullOrEmpty(name))
        {
            _metadata.SetEntityName(entity, name);
        }
    }

    /// <summary>
    /// Claw Command - applies a player's loadout customisation to a spawned item: name, description, and a colour
    /// tint on items (not on mobs or structures).
    /// </summary>
    private void ApplyCustomization(EntityUid item, LoadoutItemCustomization? customization)
    {
        if (customization == null || TerminatingOrDeleted(item))
            return;

        if (!string.IsNullOrEmpty(customization.Name))
            _metadata.SetEntityName(item, customization.Name);

        if (!string.IsNullOrEmpty(customization.Description))
            _metadata.SetEntityDescription(item, customization.Description);

        if (customization.Color is { } color && HasComp<ItemComponent>(item))
            _colorPaint.Paint(item, color);
    }

    public void EquipStartingGear(EntityUid entity, LoadoutPrototype loadout, bool raiseEvent = true, LoadoutItemCustomization? customization = null, GearPass pass = GearPass.All) // Claw Command - customization, pass
    {
        EquipStartingGear(entity, loadout.StartingGear, raiseEvent, customization, pass);
        EquipStartingGear(entity, (IEquipmentLoadout) loadout, raiseEvent, customization, pass);
    }

    /// <summary>
    /// <see cref="EquipStartingGear(Robust.Shared.GameObjects.EntityUid,System.Nullable{Robust.Shared.Prototypes.ProtoId{Content.Shared.Roles.StartingGearPrototype}},bool)"/>
    /// </summary>
    [PublicAPI]
    public void EquipStartingGear(EntityUid entity, ProtoId<StartingGearPrototype>? startingGear, bool raiseEvent = true, LoadoutItemCustomization? customization = null, GearPass pass = GearPass.All) // Claw Command - customization, pass
    {
        ProtoMan.Resolve(startingGear, out var gearProto);
        EquipStartingGear(entity, gearProto, raiseEvent, customization, pass);
    }

    /// <summary>
    /// <see cref="EquipStartingGear(Robust.Shared.GameObjects.EntityUid,System.Nullable{Robust.Shared.Prototypes.ProtoId{Content.Shared.Roles.StartingGearPrototype}},bool)"/>
    /// </summary>
    [PublicAPI]
    public void EquipStartingGear(EntityUid entity, StartingGearPrototype? startingGear, bool raiseEvent = true, LoadoutItemCustomization? customization = null, GearPass pass = GearPass.All) // Claw Command - customization, pass
    {
        EquipStartingGear(entity, (IEquipmentLoadout?) startingGear, raiseEvent, customization, pass);
    }

    /// <summary>
    /// Equips starting gear onto the given entity.
    /// </summary>
    /// <param name="entity">Entity to load out.</param>
    /// <param name="startingGear">Starting gear to use.</param>
    /// <param name="raiseEvent">Should we raise the event for equipped. Set to false if you will call this manually</param>
    [PublicAPI]
    public void EquipStartingGear(EntityUid entity, IEquipmentLoadout? startingGear, bool raiseEvent = true, LoadoutItemCustomization? customization = null, GearPass pass = GearPass.All) // Claw Command - customization, pass
    {
        if (startingGear == null)
            return;

        var xform = _xformQuery.GetComponent(entity);

        // Claw Command - the worn pass (slots and hands) and the stored pass (bag contents) can run separately.
        if (pass != GearPass.Stored && _inventory.TryGetSlots(entity, out var slotDefinitions))
        {
            foreach (var slot in slotDefinitions)
            {
                var equipmentStr = startingGear.GetGear(slot.Name);
                if (!string.IsNullOrEmpty(equipmentStr))
                {
                    var equipmentEntity = Spawn(equipmentStr, xform.Coordinates);

                    ApplyCustomization(equipmentEntity, customization); // Claw Command

                    // Claw Command - a player whose slot is already taken (two picks for the same slot) still gets
                    // the item, in their bags, instead of finding it on the floor.
                    if (!_inventory.TryEquip(entity, equipmentEntity, slot.Name, silent: true, force: true) && _equippingPlayer)
                        StowGear(entity, equipmentEntity);
                }
            }

            // Claw Command - gear for a slot this species doesn't have (shoes on a diona): players get it in their
            // bags rather than not at all.
            if (_equippingPlayer)
            {
                foreach (var (slotName, equipmentStr) in startingGear.Equipment)
                {
                    if (string.IsNullOrEmpty(equipmentStr.Id) || slotDefinitions.Any(d => d.Name == slotName))
                        continue;

                    var equipmentEntity = Spawn(equipmentStr, xform.Coordinates);
                    ApplyCustomization(equipmentEntity, customization);
                    StowGear(entity, equipmentEntity);
                }
            }
        }

        if (pass != GearPass.Stored && _handsQuery.TryComp(entity, out var handsComponent)) // Claw Command - pass
        {
            var inhand = startingGear.Inhand;
            var coords = xform.Coordinates;
            foreach (var prototype in inhand)
            {
                var inhandEntity = Spawn(prototype, coords);

                ApplyCustomization(inhandEntity, customization); // Claw Command

                if (_handsSystem.TryGetEmptyHand((entity, handsComponent), out var emptyHand) &&
                    _handsSystem.TryPickup(entity, inhandEntity, emptyHand, checkActionBlocker: false, handsComp: handsComponent))
                {
                    continue;
                }

                // Claw Command - no free hand: players get it in their bags, anything else drops it at its feet.
                if (_equippingPlayer)
                    StowGear(entity, inhandEntity);
                else
                    DropOverflowGear(entity, inhandEntity);
            }
        }

        if (pass != GearPass.Worn && startingGear.Storage.Count > 0) // Claw Command - pass
        {
            var coords = _xformSystem.GetMapCoordinates(entity);
            _inventoryQuery.TryComp(entity, out var inventoryComp);

            foreach (var (slotName, entProtos) in startingGear.Storage)
            {
                if (entProtos.Count == 0)
                    continue;

                // Claw Command - still hand out the items when the slot is empty or isn't a storage
                // (no backpack, species without a back slot); they just go straight to the floor.
                EntityUid? slotEnt = null;
                StorageComponent? storage = null;
                if (inventoryComp != null &&
                    _inventory.TryGetSlotEntity(entity, slotName, out var slotItem, inventoryComponent: inventoryComp) &&
                    _storageQuery.TryComp(slotItem, out var slotStorage))
                {
                    slotEnt = slotItem;
                    storage = slotStorage;
                }

                // Not a player: like upstream, no storage to put them in means no items.
                if (slotEnt == null && !_equippingPlayer)
                    continue;

                foreach (var entProto in entProtos)
                {
                    var spawnedEntity = Spawn(entProto, coords);

                    ApplyCustomization(spawnedEntity, customization); // Claw Command

                    if (slotEnt != null &&
                        _storage.Insert(slotEnt.Value, spawnedEntity, out _, storageComp: storage, playSound: false))
                    {
                        continue;
                    }

                    // Claw Command - the intended slot (e.g. a full backpack) had no room left: find it another place.
                    StowGear(entity, spawnedEntity);
                }
            }
        }

        if (raiseEvent)
        {
            var ev = new StartingGearEquippedEvent(entity);
            RaiseLocalEvent(entity, ref ev);
        }
    }

    /// <summary>
    /// Claw Command - a player's selected gear whose intended place doesn't work (the slot is taken by another pick,
    /// the species has no such slot, the backpack is full or the item too big for it) goes into their backpack, else
    /// a free pocket it fits, else a free hand, and whatever is left lands at their feet on the spawn point.
    /// </summary>
    private void StowGear(EntityUid entity, EntityUid item)
    {
        if (TerminatingOrDeleted(item))
            return;

        if (!_equippingPlayer)
        {
            DropOverflowGear(entity, item);
            return;
        }

        if (_inventory.TryGetSlotEntity(entity, "back", out var backpack)
            && _storageQuery.TryComp(backpack, out var storage)
            && _storage.Insert(backpack.Value, item, out _, storageComp: storage, playSound: false))
        {
            return;
        }

        foreach (var pocket in PocketSlots)
        {
            if (!_inventory.TryGetSlotEntity(entity, pocket, out _)
                && _inventory.TryEquip(entity, item, pocket, silent: true, force: false))
            {
                return;
            }
        }

        if (_handsQuery.TryComp(entity, out var hands)
            && _handsSystem.TryGetEmptyHand((entity, hands), out var emptyHand)
            && _handsSystem.TryPickup(entity, item, emptyHand, checkActionBlocker: false, handsComp: hands))
        {
            return;
        }

        DropOverflowGear(entity, item);
    }

    /// <summary>
    /// Claw Command - puts a piece of starting/loadout gear that didn't fit in its intended spot (usually
    /// a full backpack) on the floor at the entity's feet. Deliberately doesn't stash it in other worn
    /// storage (coat pockets, belts, wallets), where players never found it.
    /// </summary>
    private void DropOverflowGear(EntityUid entity, EntityUid item)
    {
        // Nothing to drop onto (the lobby preview dummy lives in nullspace), so don't leak the item.
        if (!_xformQuery.GetComponent(entity).ParentUid.IsValid())
        {
            Del(item);
            return;
        }

        _xformSystem.DropNextTo(item, entity);
    }

    /// <summary>
    ///     Gets all the gear for a given slot when passed a loadout.
    /// </summary>
    /// <param name="loadout">The loadout to look through.</param>
    /// <param name="slot">The slot that you want the clothing for.</param>
    /// <returns>
    ///     If there is a value for the given slot, it will return the proto id for that slot.
    ///     If nothing was found, will return null
    /// </returns>
    [PublicAPI]
    public string? GetGearForSlot(RoleLoadout? loadout, string slot)
    {
        if (loadout == null)
            return null;

        foreach (var group in loadout.SelectedLoadouts)
        {
            foreach (var items in group.Value)
            {
                if (!ProtoMan.Resolve(items.Prototype, out var loadoutPrototype))
                    return null;

                var gear = ((IEquipmentLoadout) loadoutPrototype).GetGear(slot);
                if (gear != string.Empty)
                    return gear;
            }
        }

        return null;
    }

    /// <summary>
    /// Attempts to spawn a player character onto the given station.
    /// </summary>
    /// <param name="station">Station to spawn onto.</param>
    /// <param name="job">The job to assign, if any.</param>
    /// <param name="profile">The character profile to use, if any.</param>
    /// <param name="stationSpawning">Resolve pattern, the station spawning component for the station.</param>
    /// <returns>The resulting player character, if any.</returns>
    /// <exception cref="ArgumentException">Thrown when the given station is not a station.</exception>
    /// <remarks>
    /// This only spawns the character, and does none of the mind-related setup you'd need for it to be playable.
    /// </remarks>
    public EntityUid? SpawnPlayerCharacterOnStation(EntityUid? station, ProtoId<JobPrototype>? job, HumanoidCharacterProfile? profile, StationSpawningComponent? stationSpawning = null)
    {
        if (station != null && !Resolve(station.Value, ref stationSpawning))
            throw new ArgumentException("Tried to use a non-station entity as a station!", nameof(station));

        var ev = new PlayerSpawningEvent(job, profile, station);

        //claw command - force job spawner for AlwaysUseSpawner jobs (e.g. Prisoner)
        if (job != null && ProtoMan.TryIndex(job, out var jobProto) && jobProto.AlwaysUseSpawner)
            ev.DesiredSpawnPointType = SpawnPointType.Job;

        RaiseLocalEvent(ev);
        DebugTools.Assert(ev.SpawnResult is { Valid: true } or null);

        return ev.SpawnResult;
    }

    /// <summary>
    /// Sets the ID card and PDA name, job, and access data.
    /// </summary>
    /// <param name="entity">Entity to load out.</param>
    /// <param name="characterName">Character name to use for the ID.</param>
    /// <param name="jobPrototype">Job prototype to use for the PDA and ID.</param>
    /// <param name="station">The station this player is being spawned on.</param>
    [PublicAPI]
    public void SetPdaAndIdCardData(EntityUid entity,
        string characterName,
        JobPrototype jobPrototype,
        EntityUid? station)
    {
        if (!_inventory.TryGetSlotEntity(entity, "id", out var idUid))
            return;

        var cardId = idUid.Value;
        if (TryComp<PdaComponent>(idUid, out var pdaComponent) && pdaComponent.ContainedId != null)
            cardId = pdaComponent.ContainedId.Value;

        if (!TryComp<IdCardComponent>(cardId, out var card))
            return;

        _cardSystem.TryChangeFullName(cardId, characterName, card);
        _cardSystem.TryChangeJobTitle(cardId, jobPrototype.LocalizedName, card);

        if (ProtoMan.Resolve(jobPrototype.Icon, out var jobIcon))
            _cardSystem.TryChangeJobIcon(cardId, jobIcon, card);

        var extendedAccess = false;
        if (station != null)
        {
            var data = Comp<StationJobsComponent>(station.Value);
            extendedAccess = data.ExtendedAccess;
        }

        _accessSystem.SetAccessToJob(cardId, jobPrototype, extendedAccess);

        if (pdaComponent != null)
            _pdaSystem.SetOwner(idUid.Value, pdaComponent, entity, characterName);
    }

    //TODO: Figure out if everything in the player spawning region belongs somewhere else.
    #region Player spawning helpers

    /// <summary>
    /// Spawns in a player's mob according to their job and character information at the given coordinates.
    /// Used by systems that need to handle spawning players.
    /// </summary>
    /// <param name="coordinates">Coordinates to spawn the character at.</param>
    /// <param name="job">Job to assign to the character, if any.</param>
    /// <param name="profile">Appearance profile to use for the character.</param>
    /// <param name="station">The station this player is being spawned on.</param>
    /// <param name="entity">The entity to use, if one already exists.</param>
    /// <returns>The spawned entity</returns>
    public EntityUid SpawnPlayerMob(
        EntityCoordinates coordinates,
        ProtoId<JobPrototype>? job,
        HumanoidCharacterProfile? profile,
        EntityUid? station,
        EntityUid? entity = null)
    {
        ProtoMan.Resolve(job, out var prototype);
        RoleLoadout? loadout = null;

        // Need to get the loadout up-front to handle names if we use an entity spawn override.
        var jobLoadout = LoadoutSystem.GetJobPrototype(prototype?.ID);

        if (ProtoMan.TryIndex(jobLoadout, out RoleLoadoutPrototype? roleProto))
        {
            profile?.Loadouts.TryGetValue(jobLoadout, out loadout);

            // Set to default if not present
            if (loadout == null)
            {
                loadout = new RoleLoadout(jobLoadout);
                loadout.SetDefault(profile, _actors.GetSession(entity), ProtoMan);
            }
        }

        // If we're not spawning a humanoid, we're gonna exit early without doing all the humanoid stuff.
        if (prototype?.JobEntity != null)
        {
            DebugTools.Assert(entity is null);
            var jobEntity = Spawn(prototype.JobEntity, coordinates);
            _mindSystem.MakeSentient(jobEntity);

            // Make sure custom names get handled, what is gameticker control flow whoopy.
            if (loadout != null)
            {
                EquipRoleName(jobEntity, loadout, roleProto!, profile?.Name); // Claw Command - character name
            }

            DoJobSpecials(job, jobEntity);
            _identity.QueueIdentityUpdate(jobEntity);
            return jobEntity;
        }

        string speciesId = profile != null ? profile.Species : HumanoidCharacterProfile.DefaultSpecies;

        if (!ProtoMan.TryIndex<SpeciesPrototype>(speciesId, out var species))
            throw new ArgumentException($"Invalid species prototype was used: {speciesId}");

        entity ??= Spawn(species.Prototype, coordinates);

        if (profile != null)
        {
            _visualBody.ApplyProfileTo(entity.Value, profile);
            _humanoidProfile.ApplyProfileTo(entity.Value, profile);
            _metadata.SetEntityName(entity.Value, profile.Name);

            // Claw Command - physical appearance, lore/personality background and sexual interests.
            if (_configurationManager.GetCVar(CCVars.FlavorText)
                && (profile.FlavorText != "" || profile.CharacterBackground != "" || profile.SexualInterests != ""))
            {
                var details = EnsureComp<DetailExaminableComponent>(entity.Value);
                details.Content = profile.FlavorText;
                details.Background = profile.CharacterBackground;
                details.SexualInterests = profile.SexualInterests;
                Dirty(entity.Value, details);
            }
        }

        _equippingPlayer = true; // Claw Command
        try
        {
            // Claw Command - everything worn first (the bags come from the loadout), then the bags are filled:
            // flagged duty gear (service weapons, ammo), the job's own tools, then every other pick. A bag that
            // runs out of room pushes out the extras rather than the sidearm.
            var startingGear = prototype?.StartingGear != null
                ? ProtoMan.Index<StartingGearPrototype>(prototype.StartingGear)
                : null;

            if (loadout != null)
                EquipRoleLoadout(entity.Value, loadout, roleProto!, GearPass.Worn);

            if (startingGear != null)
                EquipStartingGear(entity.Value, startingGear, raiseEvent: false, pass: GearPass.Worn);

            if (loadout != null)
                EquipRoleLoadout(entity.Value, loadout, roleProto!, GearPass.Stored, spawnFirst: true);

            if (startingGear != null)
                EquipStartingGear(entity.Value, startingGear, raiseEvent: false, pass: GearPass.Stored);

            if (loadout != null)
            {
                EquipRoleLoadout(entity.Value, loadout, roleProto!, GearPass.Stored, spawnFirst: false);
                EquipRoleName(entity.Value, loadout, roleProto!);
            }
        }
        finally
        {
            _equippingPlayer = false; // Claw Command
        }

        var gearEquippedEv = new StartingGearEquippedEvent(entity.Value);
        RaiseLocalEvent(entity.Value, ref gearEquippedEv);

        if (prototype != null && TryComp(entity.Value, out MetaDataComponent? metaData))
        {
            SetPdaAndIdCardData(entity.Value, metaData.EntityName, prototype, station);
        }

        DoJobSpecials(job, entity.Value);
        _identity.QueueIdentityUpdate(entity.Value);
        return entity.Value;
    }

    private void DoJobSpecials(ProtoId<JobPrototype>? job, EntityUid entity)
    {
        if (!ProtoMan.Resolve(job, out JobPrototype? prototype))
            return;

        foreach (var jobSpecial in prototype.Special)
        {
            jobSpecial.AfterEquip(entity);
        }
    }
    #endregion Player spawning helpers
}

/// <summary>
/// Ordered broadcast event fired on any spawner eligible to attempt to spawn a player.
/// This event's success is measured by if SpawnResult is not null.
/// You should not make this event's success rely on random chance.
/// This event is designed to use ordered handling. You probably want SpawnPointSystem to be the last handler.
/// </summary>
public sealed class PlayerSpawningEvent : EntityEventArgs
{
    /// <summary>
    /// The entity spawned, if any. You should set this if you succeed at spawning the character, and leave it alone if it's not null.
    /// </summary>
    public EntityUid? SpawnResult;
    /// <summary>
    /// If set, overrides the spawn point type selection (e.g. forces Job spawn points even for late joiners).
    /// </summary>
    public SpawnPointType? DesiredSpawnPointType; //claw command
    /// <summary>
    /// The job to use, if any.
    /// </summary>
    public readonly ProtoId<JobPrototype>? Job;
    /// <summary>
    /// The profile to use, if any.
    /// </summary>
    public readonly HumanoidCharacterProfile? HumanoidCharacterProfile;
    /// <summary>
    /// The target station, if any.
    /// </summary>
    public readonly EntityUid? Station;

    public PlayerSpawningEvent(ProtoId<JobPrototype>? job, HumanoidCharacterProfile? humanoidCharacterProfile, EntityUid? station)
    {
        Job = job;
        HumanoidCharacterProfile = humanoidCharacterProfile;
        Station = station;
    }
}
