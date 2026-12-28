// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server._ClawCommand.Intimacy;
using Content.Server._ClawCommand.ReferenceImages;
using Content.Server.Chat.Systems;
using Content.Server.Emoting.Components;
using Content.Shared.Chat;
using Content.Shared.Chat.Prototypes;
using Content.Server.Telephone;
using Content.Shared._ClawCommand.Body;
using Content.Shared._ClawCommand.Silicons.StationAi;
using Content.Shared.CCVar;
using Content.Shared.DetailExaminable;
using Content.Shared.DoAfter;
using Content.Shared.Emoting;
using Content.Shared.GameTicking;
using Content.Shared.Holopad;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.NameModifier.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Preferences;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Speech;
using Content.Shared.Speech.Components;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Tag;
using Content.Shared.Telephone;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects.Components.Localization;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ClawCommand.Silicons.StationAi;

/// <summary>
///     Claw Command - the server side of <see cref="SharedStationAiHologramSystem"/>: remembers the character a station
///     AI joined as, dresses its holopad holograms in it, lets the hologram walk with the AI's eye around the pad, keeps
///     the call from hanging up while the hologram is in use and turns touches into hands passing through it.
/// </summary>
public sealed partial class StationAiHologramSystem : SharedStationAiHologramSystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private GrammarSystem _grammar = default!;
    [Dependency] private HumanoidProfileSystem _humanoidProfile = default!;
    [Dependency] private IntimacySystem _intimacy = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private NameModifierSystem _nameModifier = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedStationAiSystem _stationAi = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private TelephoneSystem _telephone = default!;

    public static readonly ProtoId<StationAiCustomizationGroupPrototype> HologramGroup = "StationAiHolograms";
    public static readonly ProtoId<StationAiCustomizationPrototype> CharacterHologram = "StationAiHologramCharacter";
    private static readonly ProtoId<TagPrototype> HideContextMenuTag = "HideContextMenu";

    /// <summary>
    ///     How far the hologram can walk from its holopad, in tiles.
    /// </summary>
    public const float WalkRadius = 6f;

    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     A touch or similar keeps the call up this long, on top of the holopad's own idle time.
    /// </summary>
    private static readonly TimeSpan ActivityWindow = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan TouchCooldown = TimeSpan.FromSeconds(1.5);

    private TimeSpan _nextKeepAlive;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
        SubscribeLocalEvent<StationAiProjectedEvent>(OnProjected);
        SubscribeLocalEvent<HolopadHologramComponent, HolopadHologramLinkedEvent>(OnHologramLinked);
        SubscribeLocalEvent<StationAiCharacterComponent, StationAiHologramChoiceChangedEvent>(OnChoiceChanged);
        SubscribeLocalEvent<StationAiCharacterComponent, ReferenceImagesAttachedEvent>(OnReferenceImagesAttached);
        SubscribeLocalEvent<StationAiHologramComponent, ComponentShutdown>(OnHologramShutdown);
        SubscribeLocalEvent<StationAiHologramComponent, MoveEvent>(OnHologramMoved);
        SubscribeLocalEvent<StationAiHologramComponent, ListenAttemptEvent>(OnListenAttempt);
        SubscribeLocalEvent<StationAiHologramComponent, ListenEvent>(OnListen);
        SubscribeLocalEvent<StationAiHologramComponent, EmoteEvent>(OnEmote);
        SubscribeLocalEvent<HoloTetherComponent, EntityTerminatingEvent>(OnEyeTerminating);
    }

    #region Character

    private void OnReferenceImagesAttached(Entity<StationAiCharacterComponent> ent, ref ReferenceImagesAttachedEvent args)
    {
        // A hologram already up when the images arrived shows them too.
        RefreshHolograms(ent);
    }

    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent ev)
    {
        // Only a station AI's brain carries hologram customization.
        if (!HasComp<StationAiCustomizationComponent>(ev.Mob))
            return;

        SetCharacter(ev.Mob, ev.Profile);
    }

    /// <summary>
    ///     Gives a station AI the character its holograms take the shape of. Null takes it away again.
    /// </summary>
    public void SetCharacter(EntityUid ai, HumanoidCharacterProfile? profile)
    {
        var character = EnsureComp<StationAiCharacterComponent>(ai);
        character.Profile = profile;
        character.Avatar = profile != null && CanProject(profile)
            ? new HoloAvatarData
            {
                Species = profile.Species,
                Sex = profile.Sex,
                Width = profile.Width,
                Height = profile.Height,
                Appearance = new HumanoidCharacterAppearance(profile.Appearance),
            }
            : null;
        Dirty(ai, character);

        if (profile != null && character.Avatar != null)
        {
            // A new AI shows its character straight away; its customization menu switches back to a stock hologram.
            if (TryComp<StationAiCustomizationComponent>(ai, out var customization))
            {
                customization.ProtoIds[HologramGroup] = CharacterHologram;
                Dirty(ai, customization);
                SetFallbackAvatar(ai);
            }

            // The descriptions a body would carry, for the hologram to show.
            if (_cfg.GetCVar(CCVars.FlavorText)
                && (profile.FlavorText != "" || profile.CharacterBackground != "" || profile.SexualInterests != ""))
            {
                var details = EnsureComp<DetailExaminableComponent>(ai);
                details.Content = profile.FlavorText;
                details.Background = profile.CharacterBackground;
                details.SexualInterests = profile.SexualInterests;
                Dirty(ai, details);
            }
        }

        RefreshHolograms(ai);
    }

    /// <summary>
    ///     Whether holograms can take this character's shape: a species with a body to copy.
    /// </summary>
    private bool CanProject(HumanoidCharacterProfile profile)
    {
        return _proto.TryIndex(profile.Species, out var species) && _proto.HasIndex(species.DollPrototype);
    }

    /// <summary>
    ///     Whether <paramref name="ai"/>'s holograms show its character right now: it has one and picked it.
    /// </summary>
    public bool ShowsCharacter(EntityUid ai, out StationAiCharacterComponent? character)
    {
        if (!TryComp(ai, out character) || character.Avatar == null)
            return false;

        return TryComp<StationAiCustomizationComponent>(ai, out var customization)
               && customization.ProtoIds.TryGetValue(HologramGroup, out var choice)
               && choice == CharacterHologram;
    }

    /// <summary>
    ///     What the "Character" choice shows for an AI that has no character after all, like the stock choices do.
    /// </summary>
    private void SetFallbackAvatar(EntityUid ai)
    {
        if (!TryComp<HolographicAvatarComponent>(ai, out var avatar)
            || !_proto.TryIndex(CharacterHologram, out var proto)
            || !proto.LayerData.TryGetValue(nameof(StationAiState.Hologram), out var layer))
        {
            return;
        }

        avatar.LayerData = [layer];
        Dirty(ai, avatar);
    }

    private void OnChoiceChanged(Entity<StationAiCharacterComponent> ent, ref StationAiHologramChoiceChangedEvent args)
    {
        RefreshHolograms(ent);
    }

    protected override void SetRevealed(EntityUid ai, bool revealed)
    {
        if (!TryComp<StationAiCharacterComponent>(ai, out var character) || character.Avatar == null
            || character.Revealed == revealed)
        {
            return;
        }

        character.Revealed = revealed;
        Dirty(ai, character);
        RefreshHolograms(ai);

        _popup.PopupEntity(Loc.GetString(revealed ? "station-ai-hologram-revealed-popup" : "station-ai-hologram-concealed-popup"),
            BodyOf(ai), ai);
    }

    #endregion

    #region Holograms

    private void OnHologramLinked(Entity<HolopadHologramComponent> ent, ref HolopadHologramLinkedEvent args)
    {
        if (args.Linked is { } linked && HasComp<StationAiCustomizationComponent>(linked) && HasComp<StationAiHeldComponent>(linked))
        {
            ShowAi(ent, linked, args.Holopad);
            return;
        }

        // Someone else (or nobody) now: it's an ordinary hologram again.
        RemComp<StationAiHologramComponent>(ent);
    }

    private void ShowAi(EntityUid hologram, EntityUid ai, Entity<HolopadComponent> holopad)
    {
        var comp = EnsureComp<StationAiHologramComponent>(hologram);
        var changedAi = comp.Ai != ai;
        comp.Ai = ai;
        comp.Holopad = holopad;
        comp.LastActivity = _timing.CurTime;
        if (changedAi)
            comp.Walking = false;

        Dirty(hologram, comp);

        // Holograms are normally left out of the right-click menu; this one is someone to interact with.
        _tag.RemoveTag(hologram, HideContextMenuTag);

        // Off the pad it hears what's said around it, as the pad does around itself.
        var listener = EnsureComp<ActiveListenerComponent>(hologram);
        listener.Range = TryComp<TelephoneComponent>(holopad, out var telephone) ? telephone.ListeningRange : 2.5f;
        Dirty(hologram, listener);

        ApplyCharacter((hologram, comp));
    }

    /// <summary>
    ///     Dresses the hologram in its AI's character, or in the stock hologram if the AI shows one of those.
    /// </summary>
    private void ApplyCharacter(Entity<StationAiHologramComponent> hologram)
    {
        var ai = hologram.Comp.Ai;
        var shows = ShowsCharacter(ai, out var character);

        hologram.Comp.Avatar = shows ? character!.Avatar : null;
        hologram.Comp.Revealed = character?.Revealed ?? false;
        Dirty(hologram);

        if (shows && character!.Profile is { } profile)
        {
            // It is the AI's character: their name (without the AI's serial), their species, age, sex, build, weight
            // and descriptions.
            _meta.SetEntityName(hologram, _nameModifier.GetBaseName(ai));
            _meta.SetEntityDescription(hologram, Loc.GetString("station-ai-hologram-character-desc"));

            var grammar = EnsureComp<GrammarComponent>(hologram);
            _grammar.SetProperNoun((hologram.Owner, grammar), true);

            EnsureComp<HumanoidProfileComponent>(hologram);
            _humanoidProfile.ApplyProfileTo(hologram.Owner, profile);
            EnsureComp<StandingStateComponent>(hologram);
            EnsureComp<DoAfterComponent>(hologram); // its cosmetic verbs (hug, pet...) take a moment
            EnsureComp<CrawlerComponent>(hologram); // it can lie down like anyone else

            if (TryComp<DetailExaminableComponent>(ai, out var aiDetails))
            {
                var details = EnsureComp<DetailExaminableComponent>(hologram);
                details.Content = aiDetails.Content;
                details.Background = aiDetails.Background;
                details.SexualInterests = aiDetails.SexualInterests;
                details.DetailImages = new List<string>(aiDetails.DetailImages);
                details.NsfwImages = new List<string>(aiDetails.NsfwImages);
                Dirty(hologram, details);
            }
            else
            {
                RemComp<DetailExaminableComponent>(hologram);
            }

            return;
        }

        _meta.SetEntityName(hologram, Loc.GetString("holopad-hologram-name", ("name", ai)));
        _meta.SetEntityDescription(hologram, Loc.GetString("station-ai-hologram-desc"));
        RemoveCharacter(hologram);
    }

    private void RemoveCharacter(EntityUid hologram)
    {
        if (TryComp<StandingStateComponent>(hologram, out var standing) && !standing.Standing)
            _standing.Stand(hologram, standing);

        RemComp<StandingStateComponent>(hologram);
        RemComp<DoAfterComponent>(hologram);
        RemComp<KnockedDownComponent>(hologram);
        RemComp<CrawlerComponent>(hologram);
        RemComp<HumanoidProfileComponent>(hologram);
        RemComp<BodyWeightComponent>(hologram);
        RemComp<DetailExaminableComponent>(hologram);
    }

    /// <summary>
    ///     Brings every hologram of <paramref name="ai"/> up to date with its character and choices.
    /// </summary>
    private void RefreshHolograms(EntityUid ai)
    {
        var query = EntityQueryEnumerator<StationAiHologramComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Ai == ai)
                ApplyCharacter((uid, comp));
        }
    }

    private void OnHologramShutdown(Entity<StationAiHologramComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<StationAiCharacterComponent>(ent.Comp.Ai, out var character) && character.Hologram == ent.Owner)
        {
            character.Hologram = null;
            Dirty(ent.Comp.Ai, character);

            if (character.GrantedEmoting)
            {
                character.GrantedEmoting = false;
                RemComp<EmotingComponent>(ent.Comp.Ai);
            }
        }

        if (TerminatingOrDeleted(ent))
            return;

        // Back to an ordinary hologram.
        _tag.AddTag(ent, HideContextMenuTag);
        RemComp<ActiveListenerComponent>(ent);
        RemoveCharacter(ent);
        _meta.SetEntityName(ent, Prototype(ent)?.Name ?? string.Empty);
        _meta.SetEntityDescription(ent, Prototype(ent)?.Description ?? string.Empty);
    }

    #endregion

    #region Walking

    private void OnProjected(ref StationAiProjectedEvent args)
    {
        var (core, holopad) = (args.Core, args.Holopad);
        if (core.Comp.Remote || core.Comp.RemoteEntity is not { } eye || TerminatingOrDeleted(eye))
            return;

        // The AI's view can wander around the pad, but no further.
        var tether = EnsureComp<HoloTetherComponent>(eye);
        tether.Anchor = holopad;
        tether.Radius = WalkRadius;
        tether.LastPosition = Transform(eye).LocalPosition;
        Dirty(eye, tether);

        if (!_stationAi.TryGetHeld((core.Owner, core.Comp), out var ai)
            || holopad.Comp.Hologram is not { } hologram
            || !TryComp<StationAiHologramComponent>(hologram, out var comp)
            || comp.Ai != ai.Value)
        {
            return;
        }

        // And the hologram rides on the view, so it walks wherever the AI looks.
        _xform.SetCoordinates((hologram, Transform(hologram), MetaData(hologram)),
            new EntityCoordinates(eye, Vector2.Zero),
            rotation: Angle.Zero);

        comp.Walking = true;
        comp.LastActivity = _timing.CurTime;
        Dirty(hologram, comp);

        var character = EnsureComp<StationAiCharacterComponent>(ai.Value);
        character.Hologram = hologram;
        Dirty(ai.Value, character);

        // A positronic brain can't emote; its hologram can, and the holopad shows the AI's emotes on it.
        if (!HasComp<EmotingComponent>(ai.Value))
        {
            EnsureComp<EmotingComponent>(ai.Value);
            character.GrantedEmoting = true;
        }
    }

    private void OnHologramMoved(Entity<StationAiHologramComponent> ent, ref MoveEvent args)
    {
        // Something turned the hologram to face someone (the intimacy panel does). Turn the eye it rides on instead, so
        // it keeps facing the way it walks afterwards.
        if (!ent.Comp.Walking
            || args.NewRotation.EqualsApprox(Angle.Zero)
            || args.NewPosition.EntityId != args.OldPosition.EntityId
            || !HasComp<HoloTetherComponent>(args.NewPosition.EntityId))
        {
            return;
        }

        var eye = args.NewPosition.EntityId;
        var eyeXform = Transform(eye);
        _xform.SetLocalRotation(eye, eyeXform.LocalRotation + args.NewRotation, eyeXform);
        _xform.SetLocalRotation(ent, Angle.Zero, args.Component);
    }

    private void OnEyeTerminating(Entity<HoloTetherComponent> ent, ref EntityTerminatingEvent args)
    {
        // The eye usually goes along with the call, which takes the hologram with it. If it goes first, put the
        // hologram back on its pad rather than deleting it with the eye: its holopad still counts on it.
        var riders = new List<EntityUid>();
        var children = Transform(ent).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (HasComp<StationAiHologramComponent>(child))
                riders.Add(child);
        }

        foreach (var hologram in riders)
        {
            var comp = Comp<StationAiHologramComponent>(hologram);
            comp.Walking = false;
            Dirty(hologram, comp);

            if (TerminatingOrDeleted(hologram) || EntityManager.IsQueuedForDeletion(hologram))
                continue;

            if (comp.Holopad is { } pad && !TerminatingOrDeleted(pad))
                _xform.SetCoordinates((hologram, Transform(hologram), MetaData(hologram)), Transform(pad).Coordinates, rotation: Angle.Zero);
            else
                QueueDel(hologram);
        }
    }

    #endregion

    #region Activity

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _nextKeepAlive)
            return;

        _nextKeepAlive = now + KeepAliveInterval;

        var query = EntityQueryEnumerator<StationAiHologramComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (comp.Holopad is not { } pad || !TryComp<TelephoneComponent>(pad, out var telephone))
                continue;

            // A holopad hangs up after a minute without anyone talking. Being touched, sharing a moment on the
            // intimacy panel or walking about is someone using it too.
            var active = now - comp.LastActivity < ActivityWindow || _intimacy.IsInvolved(uid);

            if (comp.Walking && TryComp<HoloTetherComponent>(xform.ParentUid, out var tether))
            {
                var position = Transform(xform.ParentUid).LocalPosition;
                if ((position - tether.LastPosition).LengthSquared() > 0.04f)
                {
                    tether.LastPosition = position;
                    active = true;
                }
            }

            if (active)
                _telephone.KeepCallAlive((pad, telephone));
        }
    }

    /// <summary>
    ///     Counts as someone using <paramref name="hologram"/>, so its call doesn't hang up for being idle.
    /// </summary>
    public void MarkActive(EntityUid hologram)
    {
        if (TryComp<StationAiHologramComponent>(hologram, out var comp))
            comp.LastActivity = _timing.CurTime;
    }

    #endregion

    #region Touch and speech

    protected override void PassThrough(Entity<StationAiHologramComponent> hologram, EntityUid user, string? verb, EntityUid? used)
    {
        var now = _timing.CurTime;
        hologram.Comp.LastActivity = now;

        if (hologram.Comp.NextTouch.TryGetValue(user, out var next) && now < next)
            return;

        foreach (var (toucher, until) in hologram.Comp.NextTouch.ToArray())
        {
            if (until < now)
                hologram.Comp.NextTouch.Remove(toucher);
        }

        hologram.Comp.NextTouch[user] = now + TouchCooldown;

        // A line for the verb if there is one, else for an item, else the generic one.
        var key = used != null
            ? "item"
            : verb != null && Loc.TryGetString($"station-ai-hologram-touch-{verb}-self", out _) ? verb : "generic";

        var ai = hologram.Comp.Ai;
        (string, object)[] args =
        [
            ("user", Identity.Entity(user, EntityManager)),
            ("hologram", hologram.Owner),
            ("used", used ?? EntityUid.Invalid),
        ];

        _popup.PopupEntity(Loc.GetString($"station-ai-hologram-touch-{key}-self", args), hologram, user);

        if (Exists(ai))
            _popup.PopupEntity(Loc.GetString($"station-ai-hologram-touch-{key}-ai", args), hologram, ai);

        var others = Filter.PvsExcept(hologram).RemoveWhereAttachedEntity(e => e == user || e == ai);
        _popup.PopupEntity(Loc.GetString($"station-ai-hologram-touch-{key}-others", args), hologram, others, true);
    }

    /// <summary>
    ///     The AI's emotes show on its hologram (the holopad passes them on); a character hologram makes the sounds its
    ///     character would: its voice for the vocal ones, its species' body sounds for claps, snaps and the like.
    /// </summary>
    private void OnEmote(Entity<StationAiHologramComponent> ent, ref EmoteEvent args)
    {
        if (args.Handled || ent.Comp.Avatar == null)
            return;

        ent.Comp.LastActivity = _timing.CurTime;

        ProtoId<EmoteSoundsPrototype>? sounds = null;
        if (args.Emote.Category.HasFlag(EmoteCategory.Vocal) && TryComp<HumanoidProfileComponent>(ent, out var profile))
            sounds = profile.Voice;
        else if (args.Emote.Category.HasFlag(EmoteCategory.Hands) && TryGetCharacterSpecies(ent.Comp.Ai, out var mob)
                 && mob.TryGetComponent<BodyEmotesComponent>(out var body, Factory))
            sounds = body.SoundsId;

        if (sounds is { } id && _proto.TryIndex(id, out var proto))
            args.Handled = _chat.TryPlayEmoteSound(ent, proto, args.Emote);
    }

    private void OnListenAttempt(Entity<StationAiHologramComponent> ent, ref ListenAttemptEvent args)
    {
        // On its pad the holopad hears for it. Walking, it hears what's said near it, as long as nothing's in the way.
        if (!ent.Comp.Walking || !_interaction.InRangeUnobstructed(args.Source, ent.Owner, 0))
            args.Cancel();
    }

    private void OnListen(Entity<StationAiHologramComponent> ent, ref ListenEvent args)
    {
        if (ent.Comp.Holopad is not { } pad || !TryComp<TelephoneComponent>(pad, out var telephone))
            return;

        _telephone.RelayHeardSpeech((pad, telephone), args.Source, args.Message);
    }

    #endregion
}
