// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.Clickable;
using Content.Client.Interactable.Components;
using Content.Shared._ClawCommand.Silicons.StationAi;
using Content.Shared.Body;
using Content.Shared.Chat.TypingIndicator;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Inventory;
using Content.Shared.Sprite;
using Content.Shared.Standing;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._ClawCommand.Silicons.StationAi;

/// <summary>
///     Claw Command - draws station AI holograms. One wearing the AI's character copies a body built here on the client
///     the way the lobby preview builds one (species body, markings, height and width, nothing worn), recoloured into
///     hologram tones; the holopad hologram then runs it through its usual hologram shader.
/// </summary>
/// <remarks>
///     The recolouring keeps what tells a character apart: every marking stays as much lighter or darker than the skin
///     as it was, so hair, fur patterns, tattoos and the like still read once everything is one shade of blue.
/// </remarks>
public sealed partial class StationAiHologramSystem : SharedStationAiHologramSystem
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedScaleVisualsSystem _scale = default!;
    [Dependency] private SharedVisualBodySystem _visualBody = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private AppearanceSystem _appearance = default!;

    /// <summary>
    ///     The hologram tone everything is scaled from, the stock hologram colour (its brightness picks the shade).
    /// </summary>
    private static readonly Vector3 BaseTone = new(101 / 255f, 184 / 255f, 226 / 255f);

    /// <summary>
    ///     Brightness of skin, of eyes, and the furthest markings go either way. Picked to sit as bright as the stock AI
    ///     holograms once the shader has doubled it, while leaving room above and below for markings to show.
    /// </summary>
    private const float BodyLuma = 0.55f;
    private const float EyeLuma = 1f;
    private const float DarkestLuma = 0.15f;
    private const float LightestLuma = 1f;
    private const float MinLighter = 0.3f;
    private const float MinDarker = 0.3f;

    /// <summary>
    ///     A marking this close to the skin's brightness was meant to match it (a tail the colour of the fur, say).
    /// </summary>
    private const float SameAsSkin = 0.04f;

    /// <summary>
    ///     How much of the character's own colours shows through the hologram shader (0 for any other hologram): on the
    ///     bright scanlines coloured parts glow in their own hue, paler; the dark scanlines, whites and greys stay
    ///     hologram blue, so it still reads as a hologram.
    /// </summary>
    private const float CharacterColour = 1f;

    /// <summary>
    ///     Walking, it stands on the floor with the slightest hover, rather than up on the pad.
    /// </summary>
    private static readonly Vector2 WalkingOffset = new(0f, 0.06f);

    private static readonly HashSet<HumanoidVisualLayers> IntimateLayers = new()
    {
        HumanoidVisualLayers.Genital,
        HumanoidVisualLayers.Penis,
        HumanoidVisualLayers.Breasts,
    };

    private static readonly HashSet<HumanoidVisualLayers> UnderwearLayers = new()
    {
        HumanoidVisualLayers.UndergarmentTop,
        HumanoidVisualLayers.UndergarmentBottom,
    };

    /// <summary>
    ///     The body each character hologram copies, built on demand and thrown away when its look changes.
    /// </summary>
    private readonly Dictionary<EntityUid, EntityUid> _dolls = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StationAiHologramComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<StationAiHologramComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<StationAiHologramComponent, AfterAutoHandleStateEvent>(OnState);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        foreach (var doll in _dolls.Values)
        {
            Del(doll);
        }

        _dolls.Clear();
    }

    private void OnStartup(Entity<StationAiHologramComponent> ent, ref ComponentStartup args)
    {
        // Holograms aren't normally clickable at all. This one can be examined, interacted with (hands go through) and
        // have the intimacy panel opened on it.
        EnsureComp<ClickableComponent>(ent);
        EnsureComp<InteractionOutlineComponent>(ent);
    }

    private void OnShutdown(Entity<StationAiHologramComponent> ent, ref ComponentShutdown args)
    {
        DropDoll(ent);

        if (TerminatingOrDeleted(ent))
            return;

        RemComp<ClickableComponent>(ent);
        RemComp<InteractionOutlineComponent>(ent);
    }

    private void OnState(Entity<StationAiHologramComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        // Rebuilt the next time it's drawn.
        DropDoll(ent);
    }

    private void DropDoll(EntityUid hologram)
    {
        if (_dolls.Remove(hologram, out var doll))
            Del(doll);
    }

    /// <summary>
    ///     The colour strength the hologram shader should use for <paramref name="hologram"/>.
    /// </summary>
    public float ColourStrength(EntityUid hologram)
    {
        return TryComp<StationAiHologramComponent>(hologram, out var comp) && comp.Avatar != null && _dolls.ContainsKey(hologram)
            ? CharacterColour
            : 0f;
    }

    /// <summary>
    ///     Puts the typing bubble back on a holopad hologram. The holopad rebuilds the hologram's layers every frame,
    ///     which drops the layer the typing indicator visualizer added when the state last changed.
    /// </summary>
    public void RedrawTypingIndicator(EntityUid hologram, SpriteComponent sprite)
    {
        if (!TryComp<TypingIndicatorComponent>(hologram, out var typing)
            || !_appearance.TryGetData<TypingIndicatorState>(hologram, TypingIndicatorVisuals.State, out var state)
            || state == TypingIndicatorState.None
            || !_proto.Resolve(typing.TypingIndicatorPrototype, out var proto))
        {
            return;
        }

        var layer = _sprite.LayerMapReserve((hologram, sprite), TypingIndicatorLayers.Base);
        _sprite.LayerSetRsi((hologram, sprite), layer, proto.SpritePath,
            state == TypingIndicatorState.Idle ? proto.IdleState : proto.TypingState);
        sprite.LayerSetShader(layer, proto.Shader);
        _sprite.LayerSetOffset((hologram, sprite), layer, proto.Offset);
        _sprite.LayerSetVisible((hologram, sprite), layer, true);
    }

    /// <summary>
    ///     Copies the AI's character body onto the hologram's sprite. False when the hologram should be drawn as usual
    ///     (no character, or a species this client can't build).
    /// </summary>
    public bool TryDrawCharacter(EntityUid hologram, SpriteComponent sprite)
    {
        if (!TryComp<StationAiHologramComponent>(hologram, out var comp) || comp.Avatar is not { } avatar)
            return false;

        if (GetDoll(hologram, avatar, comp.Revealed) is not { } doll || !TryComp<SpriteComponent>(doll, out var dollSprite))
            return false;

        _sprite.CopySprite((doll, dollSprite), (hologram, sprite));
        return true;
    }

    /// <summary>
    ///     After the holopad has positioned its hologram: one walking with its AI faces the way it goes, stands on the
    ///     floor and lies down when laid down. <paramref name="padOffset"/> is where the holopad puts it.
    /// </summary>
    public void AdjustPose(EntityUid hologram, SpriteComponent sprite, Vector2 padOffset)
    {
        if (!TryComp<StationAiHologramComponent>(hologram, out var comp))
            return;

        // The body's own offset keeps a taller or shorter character standing on its feet.
        var bodyOffset = comp.Avatar != null && _dolls.TryGetValue(hologram, out var doll) && TryComp<SpriteComponent>(doll, out var dollSprite)
            ? dollSprite.Offset
            : Vector2.Zero;

        if (comp.Walking)
        {
            sprite.EnableDirectionOverride = false;
            _sprite.SetOffset((hologram, sprite), bodyOffset + WalkingOffset);
        }
        else
        {
            _sprite.SetOffset((hologram, sprite), bodyOffset + padOffset);
        }

        var lying = TryComp<StandingStateComponent>(hologram, out var standing) && !standing.Standing;
        _sprite.SetRotation((hologram, sprite), lying ? Angle.FromDegrees(90) : Angle.Zero);
    }

    private EntityUid? GetDoll(EntityUid hologram, HoloAvatarData avatar, bool revealed)
    {
        if (_dolls.TryGetValue(hologram, out var existing) && !TerminatingOrDeleted(existing))
            return existing;

        if (!_proto.TryIndex(avatar.Species, out var species) || !_proto.HasIndex(species.DollPrototype))
            return null;

        var doll = Spawn(species.DollPrototype, MapCoordinates.Nullspace);
        _dolls[hologram] = doll;

        // A hologram wears nothing a body might have come with.
        if (_inventory.TryGetSlots(doll, out var slots))
        {
            foreach (var slot in slots)
            {
                if (_inventory.TryUnequip(doll, slot.Name, out var worn, silent: true, force: true, reparent: false))
                    Del(worn.Value);
            }
        }

        var appearance = avatar.Appearance;
        var skinLuma = Luma(appearance.SkinColor);
        _visualBody.ApplyProfile(doll, new OrganProfileData
        {
            Sex = avatar.Sex,
            SkinColor = Tone(BodyLuma, appearance.SkinColor),
            EyeColor = Tone(EyeLuma, appearance.EyeColor),
        });
        _visualBody.ApplyMarkings(doll, HologramMarkings(appearance.Markings, skinLuma, revealed));
        _scale.SetSpriteScale(doll, new Vector2(avatar.Width, avatar.Height), pinBottom: true);

        return doll;
    }

    /// <summary>
    ///     The character's markings in hologram tones. Breasts and genitals only show once the AI reveals them; then any
    ///     underwear markings come off, as taking underwear off does on a body.
    /// </summary>
    private Dictionary<ProtoId<OrganCategoryPrototype>, Dictionary<HumanoidVisualLayers, List<Marking>>> HologramMarkings(
        Dictionary<ProtoId<OrganCategoryPrototype>, Dictionary<HumanoidVisualLayers, List<Marking>>> markings,
        float skinLuma,
        bool revealed)
    {
        var result = new Dictionary<ProtoId<OrganCategoryPrototype>, Dictionary<HumanoidVisualLayers, List<Marking>>>();

        foreach (var (organ, layers) in markings)
        {
            var organLayers = new Dictionary<HumanoidVisualLayers, List<Marking>>();

            foreach (var (layer, list) in layers)
            {
                // An empty list clears whatever default marking the doll's organ came with on that layer.
                if (!revealed && IntimateLayers.Contains(layer) || revealed && UnderwearLayers.Contains(layer))
                {
                    organLayers[layer] = new List<Marking>();
                    continue;
                }

                organLayers[layer] = list
                    .Select(marking => new Marking(marking.MarkingId, marking.MarkingColors.Select(c => MarkingTone(c, skinLuma)))
                    {
                        Forced = marking.Forced,
                    })
                    .ToList();
            }

            result[organ] = organLayers;
        }

        return result;
    }

    private static Color MarkingTone(Color color, float skinLuma)
    {
        var difference = Luma(color) - skinLuma;
        if (MathF.Abs(difference) < SameAsSkin)
            return Tone(BodyLuma, color);

        return difference > 0f
            ? Tone(MathF.Min(LightestLuma, BodyLuma + MathF.Max(MinLighter, difference)), color)
            : Tone(MathF.Max(DarkestLuma, BodyLuma - MathF.Max(MinDarker, -difference)), color);
    }

    /// <summary>
    ///     Brightness as the hologram shader sees it (BT.709).
    /// </summary>
    private static float Luma(Color color)
    {
        return 0.2126f * color.R + 0.7152f * color.G + 0.0722f * color.B;
    }

    /// <summary>
    ///     <paramref name="hue"/>'s colour at the given brightness, whitening towards the top end. The shader turns the
    ///     brightness into the hologram and lets a little of the colour show through. A grey (no colour) comes out as
    ///     a hologram blue, so the sprite still looks like a hologram where the shader isn't (the intimacy panel).
    /// </summary>
    private static Color Tone(float luma, Color hue)
    {
        var hsv = Color.ToHsv(hue);
        var source = hsv.Y < 0.05f ? new Vector3(BaseTone.X, BaseTone.Y, BaseTone.Z) : Rgb(Color.FromHsv(new Vector4(hsv.X, hsv.Y, 1f, 1f)));
        var sourceLuma = MathF.Max(0.0001f, Luma(source));
        var tone = source * (luma / sourceLuma);
        var max = MathF.Max(tone.X, MathF.Max(tone.Y, tone.Z));

        if (max > 1f)
        {
            // Too bright for the colour: keep the brightness by washing it towards white.
            tone /= max;
            var white = Math.Clamp((luma - Luma(tone)) / MathF.Max(0.0001f, 1f - Luma(tone)), 0f, 1f);
            tone += (Vector3.One - tone) * white;
        }

        return new Color(tone.X, tone.Y, tone.Z);
    }

    private static Vector3 Rgb(Color color)
    {
        return new Vector3(color.R, color.G, color.B);
    }

    private static float Luma(Vector3 color)
    {
        return 0.2126f * color.X + 0.7152f * color.Y + 0.0722f * color.Z;
    }
}
