using Content.Shared._ClawCommand.Traits;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server._ClawCommand.Traits;

public sealed partial class SyntheticSystem : EntitySystem
{
    private static readonly ProtoId<ReagentPrototype> SyntheticBloodReagent = "SynthBlood";
    private static readonly ProtoId<TagPrototype> SynthTag = "Synth";
    private static readonly ProtoId<RadioChannelPrototype> BinaryChannel = "Binary";

    [Dependency] private BloodstreamSystem _bloodstream = default!;
    [Dependency] private TagSystem _tags = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SyntheticComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<SyntheticComponent> ent, ref ComponentStartup args)
    {
        _tags.AddTag(ent.Owner, SynthTag);
        _bloodstream.ChangeBloodReagents(ent.Owner, new([new(SyntheticBloodReagent, 1)]));

        if (TryComp<IntrinsicRadioTransmitterComponent>(ent.Owner, out var transmitter))
        {
            transmitter.Channels.Add(BinaryChannel);
            Dirty(ent.Owner, transmitter);
        }

        if (TryComp<ActiveRadioComponent>(ent.Owner, out var active))
        {
            active.Channels.Add(BinaryChannel);
            Dirty(ent.Owner, active);
        }
    }
}
