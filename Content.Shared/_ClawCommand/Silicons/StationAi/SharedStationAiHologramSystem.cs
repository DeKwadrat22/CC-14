// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using Content.Shared._ClawCommand.InteractionVerbs;
using Content.Shared.Body;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._ClawCommand.Silicons.StationAi;

/// <summary>
///     Claw Command - station AI holograms that walk around their holopad, can wear the AI's character and can't be
///     touched: hands, items and hands-on interaction verbs go right through them.
/// </summary>
/// <remarks>
///     The pieces: <see cref="StationAiCharacterComponent"/> on the AI's brain holds the character it joined as,
///     <see cref="StationAiHologramComponent"/> marks a holopad hologram showing the AI, and
///     <see cref="HoloTetherComponent"/> on the AI's eye keeps it near the pad (<see cref="HoloTetherController"/>).
///     The hologram rides on the eye, so it walks wherever the AI moves its view.
/// </remarks>
public abstract partial class SharedStationAiHologramSystem : EntitySystem
{
    private static readonly SpriteSpecifier AdjustIcon =
        new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/vv.svg.192dpi.png"));

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StationAiHologramComponent, GetVerbsEvent<ExamineVerb>>(OnGetExamineVerbs);
        SubscribeLocalEvent<StationAiHologramComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<StationAiHologramComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<StationAiHologramComponent, ExaminedEvent>(OnExamined);
    }

    #region Public API

    /// <summary>
    ///     The body <paramref name="uid"/> acts through: a station AI's character hologram while it projects one, else
    ///     <paramref name="uid"/> itself. Systems that care where someone is and what they look like (the intimacy
    ///     panel) use this; anything about the player behind it uses <see cref="ControllerOf"/>.
    /// </summary>
    public EntityUid BodyOf(EntityUid uid)
    {
        if (TryComp<StationAiCharacterComponent>(uid, out var character)
            && character.Hologram is { } hologram
            && TryComp<StationAiHologramComponent>(hologram, out var comp)
            && comp.Ai == uid
            && comp.Avatar != null
            && !TerminatingOrDeleted(hologram))
        {
            return hologram;
        }

        return uid;
    }

    /// <summary>
    ///     The player-controlled entity behind <paramref name="uid"/>: the AI for one of its holograms, else
    ///     <paramref name="uid"/> itself.
    /// </summary>
    public EntityUid ControllerOf(EntityUid uid)
    {
        return TryComp<StationAiHologramComponent>(uid, out var comp) && Exists(comp.Ai) ? comp.Ai : uid;
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is a station AI hologram wearing the AI's character.
    /// </summary>
    public bool IsCharacterHologram(EntityUid uid)
    {
        return TryComp<StationAiHologramComponent>(uid, out var comp) && comp.Avatar != null;
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is a hologram showing a station AI, and which.
    /// </summary>
    public bool TryGetProjectedAi(EntityUid uid, out EntityUid ai)
    {
        ai = default;
        if (!TryComp<StationAiHologramComponent>(uid, out var comp) || !Exists(comp.Ai))
            return false;

        ai = comp.Ai;
        return true;
    }

    /// <summary>
    ///     Whether a character hologram shows its markings on <paramref name="layer"/>: breasts and genitals only once
    ///     its AI reveals them, and then no underwear, as taking underwear off does on a body.
    /// </summary>
    public static bool IsShown(HumanoidVisualLayers layer, bool revealed)
    {
        return layer switch
        {
            HumanoidVisualLayers.Genital or HumanoidVisualLayers.Penis or HumanoidVisualLayers.Breasts => revealed,
            HumanoidVisualLayers.UndergarmentTop or HumanoidVisualLayers.UndergarmentBottom => !revealed,
            _ => true,
        };
    }

    /// <summary>
    ///     The markings of a station AI's character hologram, the shape <see cref="Content.Shared.Body.SharedVisualBodySystem.TryGatherMarkingsData"/>
    ///     gives for a body. <paramref name="visibleOnly"/> leaves out the ones it isn't showing (see <see cref="IsShown"/>).
    /// </summary>
    public bool TryGetHologramMarkings(EntityUid uid,
        HashSet<HumanoidVisualLayers>? filter,
        bool visibleOnly,
        [NotNullWhen(true)] out Dictionary<ProtoId<OrganCategoryPrototype>, Dictionary<HumanoidVisualLayers, List<Marking>>>? markings)
    {
        markings = null;
        if (!TryComp<StationAiHologramComponent>(uid, out var comp) || comp.Avatar is not { } avatar)
            return false;

        markings = new();
        foreach (var (organ, layers) in avatar.Appearance.Markings)
        {
            var picked = new Dictionary<HumanoidVisualLayers, List<Marking>>();
            foreach (var (layer, list) in layers)
            {
                if (filter != null && !filter.Contains(layer) || visibleOnly && !IsShown(layer, comp.Revealed))
                    continue;

                picked[layer] = list;
            }

            markings[organ] = picked;
        }

        return true;
    }

    /// <summary>
    ///     Someone used a hands-on interaction verb on a hologram: it goes right through. Returns false if
    ///     <paramref name="target"/> isn't a station AI hologram, so the verb runs as usual.
    /// </summary>
    public bool TryPassThrough(EntityUid target, EntityUid user, InteractionVerbPrototype verb)
    {
        if (!TryComp<StationAiHologramComponent>(target, out var comp))
            return false;

        PassThrough((target, comp), user, verb.ID, null);
        return true;
    }

    /// <summary>
    ///     Something tried to touch the hologram. Shows the lines and counts as activity, server side.
    /// </summary>
    protected virtual void PassThrough(Entity<StationAiHologramComponent> hologram, EntityUid user, string? verb, EntityUid? used)
    {
    }

    /// <summary>
    ///     Shows or hides the hologram's intimate parts, server side.
    /// </summary>
    protected virtual void SetRevealed(EntityUid ai, bool revealed)
    {
    }

    #endregion

    private void OnGetExamineVerbs(Entity<StationAiHologramComponent> ent, ref GetVerbsEvent<ExamineVerb> args)
    {
        // Only the AI it shows can change what it shows. The same kind of button the undergarment toggle uses.
        if (args.User != ent.Comp.Ai || ent.Comp.Avatar == null)
            return;

        var ai = args.User;
        var revealed = ent.Comp.Revealed;
        args.Verbs.Add(new ExamineVerb
        {
            Text = Loc.GetString(revealed ? "station-ai-hologram-verb-conceal" : "station-ai-hologram-verb-reveal"),
            Message = Loc.GetString(revealed
                ? "station-ai-hologram-verb-conceal-tooltip"
                : "station-ai-hologram-verb-reveal-tooltip"),
            Category = VerbCategory.Adjust,
            Icon = AdjustIcon,
            Act = () => SetRevealed(ai, !revealed),
        });
    }

    private void OnInteractHand(Entity<StationAiHologramComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled || args.User == ent.Comp.Ai)
            return;

        args.Handled = true;
        PassThrough(ent, args.User, null, null);
    }

    private void OnInteractUsing(Entity<StationAiHologramComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || args.User == ent.Comp.Ai)
            return;

        args.Handled = true;
        PassThrough(ent, args.User, null, args.Used);
    }

    private void OnExamined(Entity<StationAiHologramComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("station-ai-hologram-examine"), -10);
    }
}
