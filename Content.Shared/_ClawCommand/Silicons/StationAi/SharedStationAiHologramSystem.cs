// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using Content.Shared._ClawCommand.InteractionVerbs;
using Content.Shared.Body;
using Content.Shared.Chat.Prototypes;
using Content.Shared.Examine;
using Content.Shared.Speech;
using Content.Shared.Tag;
using Content.Shared.Whitelist;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Interaction;
using Content.Shared.Movement.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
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
    [Dependency] private MovementSpeedModifierSystem _speed = default!;

    private static readonly SpriteSpecifier AdjustIcon =
        new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/vv.svg.192dpi.png"));

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StationAiHologramComponent, GetVerbsEvent<ExamineVerb>>(OnGetExamineVerbs);
        SubscribeLocalEvent<StationAiHologramComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<StationAiHologramComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<StationAiHologramComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<StationAiHologramComponent, DownedEvent>(OnHologramDowned);
        SubscribeLocalEvent<StationAiHologramComponent, StoodEvent>(OnHologramStood);
        SubscribeLocalEvent<HoloTetherComponent, RefreshMovementSpeedModifiersEvent>(OnEyeRefreshSpeed);
    }

    #region Lying down

    // The hologram rides on the AI's eye, which is what actually moves: while the hologram lies down the eye crawls.
    private void OnHologramDowned(Entity<StationAiHologramComponent> ent, ref DownedEvent args)
    {
        _speed.RefreshMovementSpeedModifiers(Transform(ent).ParentUid);
    }

    private void OnHologramStood(Entity<StationAiHologramComponent> ent, ref StoodEvent args)
    {
        _speed.RefreshMovementSpeedModifiers(Transform(ent).ParentUid);
    }

    private void OnEyeRefreshSpeed(Entity<HoloTetherComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var children = Transform(ent).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            // Standing state flips before the knockdown is in place, so go by standing and the crawler's own speed.
            if (HasComp<StationAiHologramComponent>(child)
                && TryComp<StandingStateComponent>(child, out var standing) && !standing.Standing
                && TryComp<CrawlerComponent>(child, out var crawler))
            {
                args.ModifySpeed(crawler.SpeedModifier);
                return;
            }
        }
    }

    #endregion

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
    ///     Whether <paramref name="user"/> may use <paramref name="emote"/> through the character hologram it's
    ///     projecting: anything that character's species can do, its own emotes (barks, purrs...) as well as the vocal
    ///     and hand ones every body has. A hologram's hands are always there. False for anyone not projecting one.
    /// </summary>
    public bool CharacterAllowsEmote(EntityUid user, EmotePrototype emote)
    {
        if (!TryGetCharacterSpecies(user, out var mob))
            return false;

        if (mob.TryGetComponent<SpeechComponent>(out var speech, Factory) && speech.AllowedEmotes.Contains(emote.ID))
            return true;

        if (!emote.Available)
            return false;

        return Fits(emote.Whitelist, mob, true) && !Fits(emote.Blacklist, mob, false);
    }

    /// <summary>
    ///     The species body the character hologram <paramref name="user"/> projects is built on.
    /// </summary>
    public bool TryGetCharacterSpecies(EntityUid user, [NotNullWhen(true)] out EntityPrototype? mob)
    {
        mob = null;
        var body = BodyOf(user);
        return body != user
               && TryComp<StationAiHologramComponent>(body, out var comp)
               && comp.Avatar is { } avatar
               && ProtoMan.TryIndex(avatar.Species, out var species)
               && ProtoMan.TryIndex(species.Prototype, out mob);
    }

    /// <summary>
    ///     An emote white- or blacklist judged against what the species' body has. With nothing in it, a whitelist lets
    ///     everyone through and a blacklist stops no one.
    /// </summary>
    private bool Fits(EntityWhitelist? list, EntityPrototype mob, bool emptyResult)
    {
        if (list == null)
            return emptyResult;

        var checks = new List<bool>();
        foreach (var name in list.Components ?? [])
        {
            checks.Add(name == "Hands" || mob.Components.ContainsKey(name));
        }

        if (list.Tags is { Count: > 0 } tags)
        {
            var mobTags = mob.TryGetComponent<TagComponent>(out var tagComp, Factory) ? tagComp.Tags : new HashSet<ProtoId<TagPrototype>>();
            foreach (var tag in tags)
            {
                checks.Add(mobTags.Contains(tag));
            }
        }

        if (checks.Count == 0)
            return emptyResult;

        return list.RequireAll ? checks.TrueForAll(c => c) : checks.Contains(true);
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
