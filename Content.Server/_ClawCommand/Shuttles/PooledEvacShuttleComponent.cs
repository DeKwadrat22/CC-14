using Robust.Shared.Utility;

namespace Content.Server._ClawCommand.Shuttles;

/// <summary>
/// On an evac shuttle rolled from a station's evac pool instead of being the station's own one.
/// </summary>
[RegisterComponent, Access(typeof(EvacShuttlePoolSystem))]
public sealed partial class PooledEvacShuttleComponent : Component
{
    /// <summary>
    /// The pool map it was loaded from.
    /// </summary>
    [ViewVariables]
    public ResPath Path;
}
