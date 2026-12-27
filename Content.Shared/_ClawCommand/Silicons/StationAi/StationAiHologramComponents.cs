// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Preferences;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ClawCommand.Silicons.StationAi;

/// <summary>
///     Claw Command - the character a station AI joined as. With the "Character" hologram picked in its customization
///     menu, holopads project that character's body (species, markings, height and width; no clothes, and recoloured
///     as a hologram) instead of one of the stock hologram sprites.
/// </summary>
/// <remarks>
///     Sits on the AI's positronic brain, so it follows the AI between its core and an intellicard.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedStationAiHologramSystem))]
public sealed partial class StationAiCharacterComponent : Component
{
    /// <summary>
    ///     The body to project. Null when the AI has no usable character (a ghost role, say).
    /// </summary>
    [DataField, AutoNetworkedField]
    public HoloAvatarData? Avatar;

    /// <summary>
    ///     Whether the hologram shows its breasts and genitals. Off by default: the AI decides when to.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Revealed;

    /// <summary>
    ///     The hologram that walks with the AI while it projects itself at a holopad.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Hologram;

    /// <summary>
    ///     The whole profile, for the parts that never leave the server (age, voice, descriptions).
    /// </summary>
    [ViewVariables]
    public HumanoidCharacterProfile? Profile;

    /// <summary>
    ///     Server only: emoting was switched on for the AI while it projects itself (a brain can't emote otherwise),
    ///     so it's switched off again when the hologram goes.
    /// </summary>
    [ViewVariables]
    public bool GrantedEmoting;
}

/// <summary>
///     Claw Command - what a character hologram looks like: enough for clients to build the body themselves.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class HoloAvatarData
{
    [DataField]
    public ProtoId<SpeciesPrototype> Species = HumanoidCharacterProfile.DefaultSpecies;

    [DataField]
    public Sex Sex;

    /// <summary>
    ///     Sprite width and height from the character's sliders, like on a real body.
    /// </summary>
    [DataField]
    public float Width = 1f;

    [DataField]
    public float Height = 1f;

    [DataField(required: true)]
    public HumanoidCharacterAppearance Appearance = default!;
}

/// <summary>
///     Claw Command - a holopad hologram that is showing a station AI.
/// </summary>
/// <remarks>
///     Added to the hologram when it links to the AI. Everyone can see it, try to touch it (their hands go right through)
///     and, when it shows the AI's character, open the intimacy panel on it like on anyone else.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(SharedStationAiHologramSystem))]
public sealed partial class StationAiHologramComponent : Component
{
    /// <summary>
    ///     The AI being projected (its positronic brain, which its player controls).
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid Ai;

    /// <summary>
    ///     The character body to draw. Null shows the AI's stock hologram instead.
    /// </summary>
    [DataField, AutoNetworkedField]
    public HoloAvatarData? Avatar;

    /// <summary>
    ///     See <see cref="StationAiCharacterComponent.Revealed"/>.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Revealed;

    /// <summary>
    ///     Walking with the AI around its holopad, rather than standing on the pad.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Walking;

    /// <summary>
    ///     The holopad projecting it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Holopad;

    /// <summary>
    ///     When someone last did something with it (touched it, opened the intimacy panel on it...). Server only: it
    ///     keeps the holopad call from hanging up while it's in use.
    /// </summary>
    [ViewVariables]
    public TimeSpan LastActivity;

    /// <summary>
    ///     Server only: stops one person filling the chat by clicking it over and over.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> NextTouch = new();
}

/// <summary>
///     Claw Command - keeps a station AI's eye within <see cref="Radius"/> of the holopad it's projecting from, so its
///     hologram can walk around the pad but not leave it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedStationAiHologramSystem), typeof(HoloTetherController))]
public sealed partial class HoloTetherComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Anchor;

    /// <summary>
    ///     In tiles, from the middle of the holopad.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Radius = 6f;

    /// <summary>
    ///     Server only: where the eye was the last time the call was kept alive, to tell walking from standing still.
    /// </summary>
    [ViewVariables]
    public System.Numerics.Vector2 LastPosition;
}
