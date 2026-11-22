using Robust.Shared.GameObjects;

namespace Content.Server._ClawCommand.Medical;

[RegisterComponent]
public sealed partial class NoHeartComponent : Component
{
    public TimeSpan DeathAt;
}
