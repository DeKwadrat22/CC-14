using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Systems;
using Content.Shared.Ghost.Components;
using Content.Shared.Mind.Components;
using Content.Shared.Station.Components;
using Content.Shared.Tag;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._ClawCommand.Shuttles;

/// <summary>
/// Picks the evac shuttle a station gets this round. Candidates are the station's own shuttle
/// plus its pool; a pooled shuttle can only be picked when it docks at the station's evac dock
/// as fully as the station's own shuttle does (at least as many evac ports connected), so a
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
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly ProtoId<TagPrototype> DockTag = "DockEmergency";

    /// <summary>
    /// Shuttles test-fitted per round, at most. Fit results are remembered per station grid layout
    /// for the rest of the server's life, so later rounds on the same map test the ones not yet known.
    /// </summary>
    private const int MaxFitTestsPerRound = 8;

    /// <summary>
    /// Station grid key (map-file station id + grid bounds) -> shuttle -> evac ports it connects when docking there (0 = none).
    /// </summary>
    private readonly Dictionary<string, Dictionary<ResPath, int>> _fits = new();

    public ResPath PickShuttle(Entity<StationEmergencyShuttleComponent> station)
    {
        var own = station.Comp.EmergencyShuttlePath;

        if (!station.Comp.UseEvacPool || !_proto.TryIndex(station.Comp.EvacPool, out var pool))
            return own;

        if (_station.GetLargestGrid(station.Owner) is not { } target)
            return own;

        var candidates = new List<ResPath>(pool.Shuttles.Count);
        foreach (var path in pool.Shuttles)
        {
            if (path != own && !candidates.Contains(path))
                candidates.Add(path);
        }
        _random.Shuffle(candidates);
        // The station's own shuttle stays a candidate like any other.
        candidates.Insert(_random.Next(candidates.Count + 1), own);

        var gridKey = GridKey(target);
        var known = gridKey == null ? new Dictionary<ResPath, int>() : _fits.GetOrNew(gridKey);

        MapId? testMap = null;
        var tests = 0;
        ResPath? picked = null;
        var needed = 1;

        try
        {
            int Ports(ResPath path)
            {
                if (known.TryGetValue(path, out var ports))
                    return ports;

                if (testMap == null)
                {
                    _map.CreateMap(out var mapId, runMapInit: false);
                    testMap = mapId;
                }

                tests++;
                ports = EvacPortsDocked(testMap.Value, path, target);
                known[path] = ports;
                return ports;
            }

            // The station's own shuttle sets what its evac dock is: a pooled one has to fill it as well.
            needed = Math.Max(1, Ports(own));

            foreach (var path in candidates)
            {
                if (path == own)
                {
                    picked = own;
                    break;
                }

                if (!known.ContainsKey(path) && tests >= MaxFitTestsPerRound)
                    continue;

                if (Ports(path) < needed)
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

        Log.Info($"Picked evac shuttle {picked} for {ToPrettyString(station)} ({needed} evac ports, {tests} tested this round)");
        return picked.Value;
    }

    /// <summary>
    /// Called when evac is about to dock. A pooled shuttle that can't reach the evac dock right now
    /// (something parked by it, a port taken) while the station's own shuttle could is swapped for
    /// the station's own one, so evac still arrives at the evac dock. Only an empty shuttle is swapped.
    /// </summary>
    /// <returns>The replacement shuttle, already in place of the old one, which is deleted.</returns>
    public bool TrySwapForOwn(Entity<StationEmergencyShuttleComponent> station, EntityUid shuttle, EntityUid target, [NotNullWhen(true)] out EntityUid? replacement)
    {
        replacement = null;
        var own = station.Comp.EmergencyShuttlePath;

        if (!TryComp<PooledEvacShuttleComponent>(shuttle, out var pooled) || pooled.Path == own)
            return false;

        var config = _dock.GetDockingConfig(shuttle, target, DockTag);
        if (config != null && _dock.IsConfigPriority(config, DockTag))
            return false;

        if (Occupied(shuttle))
        {
            Log.Warning($"Evac shuttle {ToPrettyString(shuttle)} can't reach {ToPrettyString(target)}'s evac dock, but someone is aboard, so it isn't swapped for {own}");
            return false;
        }

        // The replacement is loaded here first and moved onto the old one's map once it's known to fit.
        _map.CreateMap(out var holdMap);
        try
        {
            if (!_loader.TryLoadGrid(holdMap, own, out var grid))
            {
                Log.Error($"Failed to load {own} to replace blocked evac shuttle {ToPrettyString(shuttle)}");
                return false;
            }

            var ownConfig = _dock.GetDockingConfig(grid.Value, target, DockTag);
            if (ownConfig == null || !_dock.IsConfigPriority(ownConfig, DockTag))
            {
                Log.Info($"Evac shuttle {ToPrettyString(shuttle)} can't reach {ToPrettyString(target)}'s evac dock and neither can {own}; keeping it");
                Del(grid.Value);
                return false;
            }

            // Take the old shuttle's spot so the hold map can go.
            var xform = Transform(shuttle);
            var spot = _transform.GetMapCoordinates(shuttle, xform);
            var rot = _transform.GetWorldRotation(xform);
            MoveGhostsOff(shuttle);
            Log.Info($"Evac shuttle {ToPrettyString(shuttle)} ({pooled.Path}) can't reach {ToPrettyString(target)}'s evac dock; swapped for {own}");
            Del(shuttle);
            _transform.SetMapCoordinates(grid.Value, spot);
            _transform.SetWorldRotation(grid.Value, rot);

            replacement = grid.Value;
            return true;
        }
        finally
        {
            _map.DeleteMap(holdMap);
        }
    }

    /// <summary>
    /// Remembers which pool map a spawned evac shuttle came from.
    /// </summary>
    public void MarkPooled(EntityUid shuttle, ResPath path)
    {
        EnsureComp<PooledEvacShuttleComponent>(shuttle).Path = path;
    }

    /// <summary>
    /// Someone playing (not a ghost) or a mind is aboard.
    /// </summary>
    private bool Occupied(EntityUid grid)
    {
        var minds = EntityQueryEnumerator<MindContainerComponent, TransformComponent>();
        while (minds.MoveNext(out var uid, out var mind, out var xform))
        {
            if (xform.GridUid == grid && mind.HasMind && !HasComp<GhostComponent>(uid))
                return true;
        }

        var actors = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (actors.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.GridUid == grid && !HasComp<GhostComponent>(uid))
                return true;
        }

        return false;
    }

    private void MoveGhostsOff(EntityUid grid)
    {
        var ghosts = new List<EntityUid>();
        var query = EntityQueryEnumerator<GhostComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.GridUid == grid)
                ghosts.Add(uid);
        }

        foreach (var ghost in ghosts)
        {
            _transform.SetMapCoordinates(ghost, _transform.GetMapCoordinates(ghost));
        }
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

    /// <summary>
    /// How many evac ports the shuttle connects when it docks at the target; 0 when it can't dock at the evac dock.
    /// </summary>
    private int EvacPortsDocked(MapId testMap, ResPath path, EntityUid target)
    {
        if (!_loader.TryLoadGrid(testMap, path, out var grid))
        {
            Log.Warning($"Evac pool shuttle {path} failed to load");
            return 0;
        }

        try
        {
            var config = _dock.GetDockingConfig(grid.Value, target, DockTag);
            if (config == null || !_dock.IsConfigPriority(config, DockTag))
                return 0;

            return config.Docks.Count(d => TryComp<PriorityDockComponent>(d.DockBUid, out var priority) && priority.Tag == DockTag);
        }
        finally
        {
            Del(grid.Value);
        }
    }
}
