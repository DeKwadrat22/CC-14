using System.Numerics;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Humanoid;
using Content.Shared.Maps;
using Content.Shared.Throwing;
using Robust.Shared.Audio;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.Atmos.EntitySystems;

public sealed partial class AtmosphereSystem
{
    /// <summary>
    /// Wind weaker than this (after the strength multiplier) moves nothing.
    /// </summary>
    private const float MinAtmosForce = 1f;

    /// <summary>
    /// Standard gravity. Tile friction against wind scales with local gravity relative to this, so normal gravity
    /// keeps the tuned values and zero gravity leaves nothing holding an object down.
    /// </summary>
    private const double StandardGravity = 9.80665;

    /// <summary>
    /// Static friction coefficient for tiles that don't set <see cref="ContentTileDefinition.MobFrictionNoInput"/>.
    /// </summary>
    private const float DefaultWindFriction = 0.2f;

    /// <summary>
    /// Wind force per m/s of the speed it can carry something up to. Breaches (force 150+) reach
    /// <see cref="SpaceWindMaxVelocity"/>; a draft between rooms only nudges things along.
    /// </summary>
    private const float WindForcePerSpeed = 10f;

    /// <summary>
    /// The most speed (m/s) a single gust adds, so things pick up speed over a few atmos cycles.
    /// </summary>
    private const float MaxWindSpeedGain = 1f;

    private readonly EntProtoId _spaceWindProto = "SpaceWindVisual";
    private readonly HashSet<Entity<MovedByPressureComponent>> _activePressures = new();
    private readonly List<Entity<MovedByPressureComponent>> _pressureCleanup = new();

    /// <summary>
    /// Per-tick cleanup for entities space wind threw. Once <see cref="MovedByPressureComponent.ThrowingCutoffTarget"/>
    /// passes without another gust, the throw the wind started is ended. Entities that were deleted, picked up or
    /// lost their physics are just dropped from tracking.
    /// </summary>
    private void UpdateHighPressure(float frameTime)
    {
        _pressureCleanup.Clear();

        foreach (var ent in _activePressures)
        {
            var (uid, comp) = ent;
            if (comp.Deleted
                || !comp.Throwing
                || TerminatingOrDeleted(uid)
                || !TryComp(uid, out PhysicsComponent? physics)
                || _containers.IsEntityInContainer(uid))
            {
                comp.Throwing = false;
                _pressureCleanup.Add(ent);
                continue;
            }

            if (_gameTiming.CurTime < comp.ThrowingCutoffTarget)
                continue;

            // Only end the wind's own throw; one that replaced it since (someone threw the item, a pounce) is left
            // to finish by itself.
            if (TryComp(uid, out ThrownItemComponent? thrown) && thrown.ThrownTime == comp.WindThrownTime)
            {
                _thrown.LandComponent(uid, thrown, physics, true);
                _thrown.StopThrow(uid, thrown);
            }

            comp.Throwing = false;
            _pressureCleanup.Add(ent);
        }

        foreach (var ent in _pressureCleanup)
            _activePressures.Remove(ent);
    }

    /// <summary>
    /// Per-tile entry point: computes the pressure vector via the Matrix Airflow System, plays SFX/visuals,
    /// then pushes every entity on the tile that has a <see cref="MovedByPressureComponent"/>.
    /// </summary>
    /// <param name="gravity">Gravitational acceleration on this grid (m/s²), 0 when weightless.</param>
    /// <param name="gridRotation">The grid's world rotation; the solver works in grid space, physics in world space.</param>
    private void HighPressureMovements(Entity<GridAtmosphereComponent> gridAtmosphere,
        TileAtmosphere tile,
        EntityQuery<PhysicsComponent> bodies,
        EntityQuery<TransformComponent> xforms,
        EntityQuery<MovedByPressureComponent> pressureQuery,
        EntityQuery<MetaDataComponent> metas,
        double gravity,
        Angle gridRotation)
    {
        var atmosComp = gridAtmosphere.Comp;

        // No atmos yeets — return early.
        if (!SpaceWind
            || !atmosComp.SpaceWindSimulation     // Grid is marked as exempt from space wind.
            || tile.Space)                         // Pressure differentials can't exist in a hard vacuum.
            return;

        // Wind needs a real pressure difference with a neighbour the air can reach (or space). The slow trickle of
        // a room settling or a vent refilling it doesn't count.
        if (tile.AirArchived is not { } air
            || air.Pressure <= atmosComp.PressureCutoff                         // Below 5 kPa: too thin to throw anything.
            || MaxPressureDifference(tile, air.Pressure) < atmosComp.PressureCutoff
            || !TryComp(gridAtmosphere.Owner, out MapGridComponent? mapGrid)
            || !_mapSystem.TryGetTileRef(gridAtmosphere.Owner, mapGrid, tile.GridIndices, out var tileRef))
            return;

        var tileDef = (ContentTileDefinition) _tileDefinitionManager[tileRef.Tile.TypeId];
        if (!tileDef.SimulatedTurf)
            return;

        // Static friction per kg: the tile's coefficient scaled by local gravity relative to standard gravity.
        var frictionPerKg = gravity / StandardGravity * (tileDef.MobFrictionNoInput ?? DefaultWindFriction);

        var pressureVector = GetPressureVectorFromTile(atmosComp, tile);
        if (!pressureVector.IsValid())
            return;

        // Remember the vector for visuals/debug.
        tile.LastPressureVector = pressureVector;

        // Apply the strength multiplier BEFORE the small-vector guard so the cvar can scale the deadzone.
        pressureVector *= SpaceWindStrengthMultiplier;

        // Cache magnitude so we don't re-sqrt per-entity.
        var pVecLength = pressureVector.Length();
        if (pVecLength <= MinAtmosForce)
            return;

        if (SpaceWindVisuals && atmosComp.SpaceWindSoundCooldown == 0)
        {
            var location = _mapSystem.GridTileToLocal(gridAtmosphere.Owner, mapGrid, tile.GridIndices);
            var visualEnt = SpawnAtPosition(_spaceWindProto, location);
            XformSystem.SetLocalRotation(visualEnt, pressureVector.ToAngle() - MathF.PI / 2);
        }

        if (pVecLength > 15 && !tile.Hotspot.Valid && atmosComp.SpaceWindSoundCooldown == 0)
        {
            var coordinates = _mapSystem.ToCenterCoordinates(tile.GridIndex, tile.GridIndices);
            var volume = Math.Clamp(pVecLength / atmosComp.SpaceWindSoundDenominator,
                atmosComp.SpaceWindSoundMinVolume,
                atmosComp.SpaceWindSoundMaxVolume);
            _audio.PlayPvs(new SoundPathSpecifier(atmosComp.SpaceWindSound),
                coordinates,
                AudioParams.Default.WithVariation(0.125f).WithVolume(volume));
        }

        if (atmosComp.SpaceWindSoundCooldown++ > atmosComp.SpaceWindSoundCooldownCycles)
            atmosComp.SpaceWindSoundCooldown = 0;

        // The visuals above are parented to the grid, so they use the grid-space vector; pushes happen in world space.
        var worldWind = gridRotation.RotateVec(pressureVector);

        _entSet.Clear();
        _lookup.GetLocalEntitiesIntersecting(tile.GridIndex, tile.GridIndices, _entSet, 0f);

        foreach (var entity in _entSet)
        {
            if (!bodies.TryGetComponent(entity, out var body)
                || !pressureQuery.TryGetComponent(entity, out var pressureComp)
                || !pressureComp.Enabled
                || _containers.IsEntityInContainer(entity, metas.GetComponent(entity))
                // Already pushed this cycle. The counter is per grid, so only compare it on the same grid.
                || pressureComp.LastHighPressureMovementGrid == gridAtmosphere.Owner
                && pressureComp.LastHighPressureMovementAirCycle >= atmosComp.UpdateCounter)
                continue;

            ExperiencePressureDifference(
                (entity, pressureComp),
                gridAtmosphere.Owner,
                atmosComp.UpdateCounter,
                worldWind,
                frictionPerKg,
                xforms.GetComponent(entity),
                body);
        }
    }

    /// <summary>
    /// The biggest pressure difference between <paramref name="tile"/> and a neighbour air can flow to, with space
    /// counting as zero. Walls and other sealed sides don't count.
    /// </summary>
    private static float MaxPressureDifference(TileAtmosphere tile, float pressure)
    {
        var max = 0f;
        for (var i = 0; i < Atmospherics.Directions; i++)
        {
            if (!tile.AdjacentBits.IsFlagSet((AtmosDirection) (1 << i)))
                continue;

            var adjacent = tile.AdjacentTiles[i];
            var other = adjacent == null || adjacent.Space
                ? 0f
                : adjacent.AirArchived?.Pressure ?? adjacent.Air?.Pressure ?? 0f;

            max = MathF.Max(max, MathF.Abs(pressure - other));
        }

        return max;
    }

    /// <summary>
    /// Queues a tile for high-pressure-delta processing. The new system doesn't care about direction here —
    /// the Navier-Stokes solver in <see cref="GetPressureVectorFromTile"/> computes flow from neighbour pressures.
    /// </summary>
    private void ConsiderPressureDifference(GridAtmosphereComponent gridAtmosphere, TileAtmosphere tile)
    {
        gridAtmosphere.HighPressureDelta.Add(tile);
    }

    /// <summary>
    /// Back-compat overload used by LINDA / Monstermos which still pass a direction + magnitude.
    /// Direction is ignored; the new solver derives it from per-tile pressures.
    /// </summary>
    private void ConsiderPressureDifference(GridAtmosphereComponent gridAtmosphere, TileAtmosphere tile, AtmosDirection differenceDirection, float difference)
    {
        gridAtmosphere.HighPressureDelta.Add(tile);
    }

    /// <summary>
    /// Pushes one entity with the local wind (<paramref name="wind"/>, world space). The wind has to beat static
    /// friction (local gravity × tile friction × mass, tripled while lying down) unless the entity is already
    /// airborne or weightless. Each gust adds up to <see cref="MaxWindSpeedGain"/> m/s, never past the speed the
    /// wind can carry it to (force / <see cref="WindForcePerSpeed"/>, capped at <see cref="SpaceWindMaxVelocity"/>).
    /// Humanoids catch more wind (<see cref="HumanoidThrowMultiplier"/>) and a strong enough gust knocks them over.
    /// </summary>
    public void ExperiencePressureDifference(
        Entity<MovedByPressureComponent> ent,
        EntityUid grid,
        int cycle,
        Vector2 wind,
        double frictionPerKg,
        TransformComponent? xform = null,
        PhysicsComponent? physics = null)
    {
        var (uid, component) = ent;
        if (!Resolve(uid, ref physics, false)
            || !Resolve(uid, ref xform)
            || physics.BodyType == BodyType.Static)
            return;

        // Claw Command - body weight is derived from the character sliders, so the raw mass would swing footing
        // 0.65x-1.73x purely on build. GetWindResistMass damps that to 1x-1.33x: heavy characters still brace
        // better, light ones are never worse off than default.
        var mass = _bodyWeight.GetWindResistMass(uid, physics.Mass);
        var friction = frictionPerKg * mass;
        if (_standingSystem.IsDown(uid))
            friction *= 3;

        var humanoid = TryComp(uid, out HumanoidProfileComponent? humanoidProfile);
        if (humanoid)
            wind *= HumanoidThrowMultiplier;

        var force = wind.Length();
        if (force <= MinAtmosForce)
            return;

        var airborne = frictionPerKg <= 0 || physics.BodyStatus == BodyStatus.InAir;
        if (!airborne && force < friction)
            return;

        // Tipping a humanoid over takes a torque of about 1/3 * mass * height² (1.75 m at height scale 1).
        if (humanoid && SpaceWindAllowKnockdown)
        {
            var height = humanoidProfile!.Height * 1.75f;
            // Claw Command - only knock over someone still standing: every gust re-knocking (and admin-logging)
            // everyone already on the floor wrote thousands of log lines in a crowded breach.
            if (force >= mass * height * height / 3f && !HasComp<Content.Shared.Stunnable.KnockedDownComponent>(uid))
                _sharedStunSystem.TryKnockdown(uid, TimeSpan.FromSeconds(SpaceWindKnockdownTime), true);
        }

        var direction = wind / force;
        var speedLimit = MathF.Min(force / WindForcePerSpeed, SpaceWindMaxVelocity);
        var gain = MathF.Min(MaxWindSpeedGain, speedLimit - Vector2.Dot(physics.LinearVelocity, direction));
        if (gain <= 0.01f || physics.LinearVelocity.Length() >= SpaceWindMaxVelocity)
        {
            // Already moving with the wind as fast as it can carry it: keep it airborne, add nothing.
            if (component.Throwing)
                component.ThrowingCutoffTarget = _gameTiming.CurTime + component.CutoffTime;
            return;
        }

        // Claw Command - still flying from an earlier gust: push it along instead of throwing it again. A new throw
        // replaces the thrown-item component (removed and re-added on every client) each air cycle, for every
        // loose item in a breach; the push gives the same speed without that.
        if (component.Throwing
            && TryComp(uid, out ThrownItemComponent? stillThrown)
            && stillThrown.ThrownTime == component.WindThrownTime)
        {
            _physics.ApplyLinearImpulse(uid, direction * gain * physics.Mass, body: physics);
            component.LastHighPressureMovementAirCycle = cycle;
            component.ThrowingCutoffTarget = _gameTiming.CurTime + component.CutoffTime;
            return;
        }

        // Thrown to fly for the cutoff time; while the wind keeps blowing the next gust re-throws it first.
        if (!_throwing.TryThrow(uid,
                direction * gain * (float) component.CutoffTime.TotalSeconds,
                physics,
                xform,
                baseThrowSpeed: gain,
                doSpin: MathF.Abs(physics.AngularVelocity) < SpaceWindMaxAngularVelocity))
            return;

        component.LastHighPressureMovementAirCycle = cycle;
        component.LastHighPressureMovementGrid = grid;
        component.Throwing = true;
        component.ThrowingCutoffTarget = _gameTiming.CurTime + component.CutoffTime;
        component.WindThrownTime = CompOrNull<ThrownItemComponent>(uid)?.ThrownTime;
        _activePressures.Add(ent);
    }
}
