// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._ClawCommand.Atmos;

/// <summary>
///     Claw Command - for a station grid on a planet whose outside is paved over (grass, roads, snow floors) rather than
///     left as open ground: the outdoor tiles weather toward the planet's air, so a plasma flood or smoke outside thins
///     out and the cold seeps in, the way open ground does on a map like Glacier.
/// </summary>
/// <remarks>
///     Only tiles that open air can reach are outdoors: those connected to the edge of the grid without a wall, window
///     or door in the way. Rooms and indoor gardens stay as they are. Outdoor air still mixes, burns and spreads as
///     usual; it just doesn't linger.
/// </remarks>
[RegisterComponent, Access(typeof(OutdoorWeatheringSystem))]
public sealed partial class OutdoorWeatheringComponent : Component
{
    /// <summary>
    ///     How much of the difference from the planet's air goes each second, 0 to 1.
    /// </summary>
    [DataField]
    public float Rate = 0.12f;

    /// <summary>
    ///     Whether the outdoors also takes on the planet air's temperature (cold on a snow world), or only its gases.
    /// </summary>
    [DataField]
    public bool Temperature = true;

    /// <summary>
    ///     How often the outdoor area is worked out again, so things built or knocked down outside count.
    /// </summary>
    [DataField]
    public TimeSpan RefreshInterval = TimeSpan.FromMinutes(2);

    [ViewVariables]
    public HashSet<Vector2i> Outdoors = new();

    [ViewVariables]
    public TimeSpan NextRefresh;

    [ViewVariables]
    public TimeSpan NextWeather;
}
