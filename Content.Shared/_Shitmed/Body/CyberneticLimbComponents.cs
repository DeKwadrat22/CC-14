namespace Content.Shared._Shitmed.Body;

[RegisterComponent]
public sealed partial class CyberneticPryingComponent : Component
{
    [DataField]
    public float SpeedModifier = 1.5f;
}

[RegisterComponent]
public sealed partial class CyberneticPryingActiveComponent : Component
{
}

[RegisterComponent]
public sealed partial class CyberneticSpeedComponent : Component
{
    [DataField]
    public float Multiplier = 1.08f;
}
