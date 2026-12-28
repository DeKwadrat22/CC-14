using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._ClawCommand.Shuttles;

/// <summary>
/// Evac shuttles a station may get instead of its own. Each round a station draws only from
/// the ones that fit its evac dock, see <see cref="EvacShuttlePoolSystem"/>.
/// </summary>
[Prototype]
public sealed partial class EvacShuttlePoolPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public List<ResPath> Shuttles = new();
}
