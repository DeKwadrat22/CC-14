using Content.Shared.Body;
using Content.Shared.Movement.Systems;
using Content.Shared.Prying.Components;

namespace Content.Shared._Shitmed.Body.Systems;

public sealed class CyberneticLimbSystem : EntitySystem
{
    public void ApplyMovementSpeed(Entity<BodyComponent> body, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (body.Comp.Organs is not { } organs)
            return;

        var multiplier = 1f;
        foreach (var organ in organs.ContainedEntities)
        {
            if (!TryComp<CyberneticSpeedComponent>(organ, out var speed))
                continue;

            multiplier *= speed.Multiplier;
        }

        args.ModifySpeed(multiplier);
    }

    public void RefreshPrying(Entity<BodyComponent> body)
    {
        var hasPrying = false;
        var speedModifier = 1f;

        if (body.Comp.Organs is { } organs)
        {
            foreach (var organ in organs.ContainedEntities)
            {
                if (!TryComp<CyberneticPryingComponent>(organ, out var prying))
                    continue;

                hasPrying = true;
                speedModifier *= prying.SpeedModifier;
            }
        }

        if (!hasPrying)
        {
            if (HasComp<CyberneticPryingActiveComponent>(body))
            {
                RemCompDeferred<PryingComponent>(body);
                RemCompDeferred<CyberneticPryingActiveComponent>(body);
            }

            return;
        }

        var comp = EnsureComp<PryingComponent>(body);
        comp.PryPowered = true;
        comp.SpeedModifier = speedModifier;
        Dirty(body, comp);
        EnsureComp<CyberneticPryingActiveComponent>(body);
    }
}
