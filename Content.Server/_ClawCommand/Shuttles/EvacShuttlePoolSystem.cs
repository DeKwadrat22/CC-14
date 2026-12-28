using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Systems;
using Content.Shared.Station.Components;
using Content.Shared.Tag;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._ClawCommand.Shuttles;

/// <summary>
/// Picks the evac shuttle a station gets this round. Candidates are the station's own shuttle
/// plus its pool; only one that docks at one of the station's evac docks can be picked, so a
/// station with a small evac dock only rolls shuttles that fit it. Falls back to the station's
/// own shuttle when nothing fits.
/// </summary>
public sealed partial class EvacShuttlePoolSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private DockingSystem _dock = default!;
    [Dependency] private MapLoaderSystem _loader = default!;
    [Dependency] private ServerStationSystem _station = default!;
    [Dependency] private SharedMapSystem _map = default!;

    private static readonly ProtoId<TagPrototype> DockTag = "DockEmergency";

    /// <summary>
    /// Shuttles test-fitted per round, at most. Fit results are remembered per station grid layout
    /// for the rest of the server's life, so later rounds on the same map test the ones not yet known.
    /// </summary>
    private const int MaxFitTestsPerRound = 8;

    /// <summary>
    /// Station grid key (map-file station id + grid bounds) -> shuttle -> whether it docks at that grid's evac dock.
    /// </summary>
    private readonly Dictionary<string, Dictionary<ResPath, bool>> _fits = new();

    public ResPath PickShuttle(Entity<StationEmergencyShuttleComponent> station)
    {
        var own = station.Comp.EmergencyShuttlePath;

        if (!station.Comp.UseEvacPool || !_proto.TryIndex(station.Comp.EvacPool, out var pool))
            return own;

        if (_station.GetLargestGrid(station.Owner) is not { } target)
            return own;

        var candidates = new List<ResPath>(pool.Shuttles.Count + 1) { own };
        foreach (var path in pool.Shuttles)
        {
            if (!candidates.Contains(path))
                candidates.Add(path);
        }
        _random.Shuffle(candidates);

        var gridKey = GridKey(target);
        var known = gridKey == null ? new Dictionary<ResPath, bool>() : _fits.GetOrNew(gridKey);

        MapId? testMap = null;
        var tests = 0;
        ResPath? picked = null;

        try
        {
            foreach (var path in candidates)
            {
                if (!known.TryGetValue(path, out var fits))
                {
                    if (tests >= MaxFitTestsPerRound)
                        continue;

                    if (testMap == null)
                    {
                        _map.CreateMap(out var mapId, runMapInit: false);
                        testMap = mapId;
                    }

                    tests++;
                    fits = DocksAtEvacPort(testMap.Value, path, target);
                    known[path] = fits;
                }

                if (!fits)
                    continue;

                picked = path;
                break;
            }
        }
        finally
        {
            if (testMap != null)
                _map.DeleteMap(testMap.Value);
        }

        if (picked == null)
        {
            Log.Info($"No pooled evac shuttle fits {ToPrettyString(station)}'s evac dock ({tests} tested); using its own {own}");
            return own;
        }

        Log.Info($"Picked evac shuttle {picked} for {ToPrettyString(station)} ({tests} tested this round)");
        return picked.Value;
    }

    /// <summary>
    /// Identifies the station grid's layout across rounds; null when the grid wasn't loaded from a station map.
    /// </summary>
    private string? GridKey(EntityUid grid)
    {
        if (!TryComp<BecomesStationComponent>(grid, out var becomes) || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return null;

        return $"{becomes.Id}|{mapGrid.LocalAABB}";
    }

    private bool DocksAtEvacPort(MapId testMap, ResPath path, EntityUid target)
    {
        if (!_loader.TryLoadGrid(testMap, path, out var grid))
        {
            Log.Warning($"Evac pool shuttle {path} failed to load");
            return false;
        }

        try
        {
            var config = _dock.GetDockingConfig(grid.Value, target, DockTag);
            return config != null && _dock.IsConfigPriority(config, DockTag);
        }
        finally
        {
            Del(grid.Value);
        }
    }
}
