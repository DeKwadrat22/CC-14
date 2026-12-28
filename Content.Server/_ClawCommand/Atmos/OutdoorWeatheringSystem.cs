// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._ClawCommand.Atmos;

/// <summary>
///     Claw Command - see <see cref="OutdoorWeatheringComponent"/>.
/// </summary>
public sealed partial class OutdoorWeatheringSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ITileDefinitionManager _tileDefs = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private SharedMapSystem _map = default!;

    private static readonly TimeSpan WeatherInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Differences smaller than this (moles per gas, kelvin) are left alone, so settled tiles don't keep waking
    ///     the atmosphere up.
    /// </summary>
    private const float MolesEpsilon = 0.05f;
    private const float TemperatureEpsilon = 0.5f;

    private static readonly Vector2i[] Neighbours = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    private EntityQuery<AirtightComponent> _airtightQuery;

    public override void Initialize()
    {
        base.Initialize();

        _airtightQuery = GetEntityQuery<AirtightComponent>();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<OutdoorWeatheringComponent, MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var weathering, out var grid, out var xform))
        {
            if (!TryComp<MapAtmosphereComponent>(xform.MapUid, out var mapAtmos) || mapAtmos.Space)
                continue;

            if (now >= weathering.NextRefresh)
            {
                weathering.NextRefresh = now + weathering.RefreshInterval;
                FindOutdoors((uid, weathering, grid));
            }

            if (now < weathering.NextWeather)
                continue;

            weathering.NextWeather = now + WeatherInterval;
            Weather((uid, weathering), xform.MapUid!.Value, mapAtmos.Mixture);
        }
    }

    /// <summary>
    ///     The floor tiles open air reaches: flood out from every floor tile next to open ground (a tile with no floor,
    ///     or one that counts as space), through tiles with nothing airtight on them. Doors count as walls whether open
    ///     or not, so an open airlock never turns the station into outdoors, and so does a doorless doorway (a one-tile
    ///     gap between two walls): a room behind one stays indoors.
    /// </summary>
    private void FindOutdoors(Entity<OutdoorWeatheringComponent, MapGridComponent> ent)
    {
        var (uid, weathering, grid) = ent;
        weathering.Outdoors.Clear();

        var frontier = new Queue<Vector2i>();
        var tiles = _map.GetAllTilesEnumerator(uid, grid);
        while (tiles.MoveNext(out var tileRef))
        {
            var indices = tileRef.Value.GridIndices;
            if (IsOpenGround(uid, grid, indices) || IsBlocked(uid, grid, indices) || IsDoorway(uid, grid, indices))
                continue;

            foreach (var offset in Neighbours)
            {
                if (!IsOpenGround(uid, grid, indices + offset))
                    continue;

                if (weathering.Outdoors.Add(indices))
                    frontier.Enqueue(indices);
                break;
            }
        }

        while (frontier.TryDequeue(out var indices))
        {
            foreach (var offset in Neighbours)
            {
                var next = indices + offset;
                if (weathering.Outdoors.Contains(next) || IsOpenGround(uid, grid, next) || IsBlocked(uid, grid, next)
                    || IsDoorway(uid, grid, next))
                    continue;

                weathering.Outdoors.Add(next);
                frontier.Enqueue(next);
            }
        }

        Log.Debug($"{ToPrettyString(uid)}: {weathering.Outdoors.Count} outdoor tiles weather toward the planet's air");
    }

    /// <summary>
    ///     No floor (or a floor that counts as space): the planet's own air is there already.
    /// </summary>
    private bool IsOpenGround(EntityUid uid, MapGridComponent grid, Vector2i indices)
    {
        if (!_map.TryGetTileRef(uid, grid, indices, out var tile) || tile.Tile.IsEmpty)
            return true;

        return ((ContentTileDefinition) _tileDefs[tile.Tile.TypeId]).MapAtmosphere;
    }

    private bool IsBlocked(EntityUid uid, MapGridComponent grid, Vector2i indices)
    {
        var anchored = _map.GetAnchoredEntitiesEnumerator(uid, grid, indices);
        while (anchored.MoveNext(out var ent))
        {
            if (_airtightQuery.HasComp(ent))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     A floor tile with walls on two opposite sides: a doorway (with or without a door) or a one-wide passage.
    /// </summary>
    private bool IsDoorway(EntityUid uid, MapGridComponent grid, Vector2i indices)
    {
        return IsBlocked(uid, grid, indices + new Vector2i(1, 0)) && IsBlocked(uid, grid, indices + new Vector2i(-1, 0))
               || IsBlocked(uid, grid, indices + new Vector2i(0, 1)) && IsBlocked(uid, grid, indices + new Vector2i(0, -1));
    }

    private void Weather(Entity<OutdoorWeatheringComponent> ent, EntityUid map, GasMixture planet)
    {
        var rate = Math.Clamp(ent.Comp.Rate, 0f, 1f);
        if (rate <= 0f)
            return;

        foreach (var indices in ent.Comp.Outdoors)
        {
            if (_atmos.GetTileMixture(ent.Owner, map, indices) is not { Immutable: false } air)
                continue;

            var changed = false;
            for (var gas = 0; gas < Atmospherics.TotalNumberOfGases; gas++)
            {
                var difference = planet.GetMoles(gas) - air.GetMoles(gas);
                if (MathF.Abs(difference) < MolesEpsilon)
                    continue;

                air.AdjustMoles(gas, difference * rate);
                changed = true;
            }

            var temperatureDifference = planet.Temperature - air.Temperature;
            if (ent.Comp.Temperature && MathF.Abs(temperatureDifference) >= TemperatureEpsilon)
            {
                air.Temperature += temperatureDifference * rate;
                changed = true;
            }

            // Wake the tile so the change spreads (and a cleared flood stops drawing).
            if (changed)
                _atmos.GetTileMixture(ent.Owner, map, indices, excite: true);
        }
    }
}
