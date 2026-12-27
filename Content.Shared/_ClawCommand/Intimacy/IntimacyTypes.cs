// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - the intimacy panel, opened on a partner from the examine tooltip's heart button.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyUiKey : byte
{
    Key,
}

/// <summary>
///     Which side of the partner faces whoever is looking at them in the panel.
///     Front shows their south sprite, Back the north one, Left and Right the side profiles.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyView : byte
{
    Front,
    Back,
    Left,
    Right,
}

/// <summary>
///     The views collapsed to the three body layouts the zones are drawn for. Left is the mirror of Right.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyAngle : byte
{
    Front,
    Back,
    Side,
}

/// <summary>
///     What an action is done with. Positions decide which zones each of these can reach.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyMeans : byte
{
    Hands,
    Mouth,
    Body,
    Tail,

    /// <summary>
    ///     Their own feet or footpaws. Needs bare feet (socks are fine).
    /// </summary>
    Feet,
}

[Serializable, NetSerializable]
public enum IntimacyFirmness : byte
{
    Gentle,
    Firm,
    Rough,
}

/// <summary>
///     The feel the actor goes for. Flavours the end of their action lines.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyIntent : byte
{
    Tender,
    Teasing,
    Playful,
    Hungry,
}

/// <summary>
///     How a participant carries themselves towards their partner. Set by the player, shown to the partner.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyStance : byte
{
    None,
    Dominant,
    Submissive,
    Switch,
}

[Serializable, NetSerializable]
public enum IntimacyPace : byte
{
    Slow,
    Steady,
    Fast,
    Frantic,
}

/// <summary>
///     How deep a cock goes while it's inside someone (or in a mouth). <see cref="Knot"/> only for a knotted cock, and
///     never in a mouth.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyDepth : byte
{
    Tip,
    Shallow,
    Deep,
    Hilt,
    Knot,
}

/// <summary>
///     Where a cock goes in an activity: into the body (pussy or ass) or a mouth.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyPenetration : byte
{
    Body,
    Mouth,
}

[Serializable, NetSerializable]
public enum IntimacyPosture : byte
{
    Standing,
    Kneeling,
    Sitting,
    Lying,

    /// <summary>
    ///     Held up off the floor by the partner: carried, lifted, sat on their shoulders. Stays standing in the game.
    /// </summary>
    Held,
}

/// <summary>
///     The two sides of a position. Symmetric positions use the same definition for both.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyRoleSlot : byte
{
    A,
    B,
}

/// <summary>
///     How a position turns the two participants when it starts.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyFacing : byte
{
    /// <summary>Leave everyone facing wherever they face.</summary>
    None,

    /// <summary>A and B turn towards each other.</summary>
    FaceEachOther,

    /// <summary>A turns towards B, B turns away from A, so A ends up behind B.</summary>
    ABehindB,
}

/// <summary>
///     What a proposal waiting for the partner's answer is about.
/// </summary>
[Serializable, NetSerializable]
public enum IntimacyProposalKind : byte
{
    Position,
    Activity,

    /// <summary>
    ///     Coming together: both climax at once when the partner says yes.
    /// </summary>
    ClimaxTogether,

    /// <summary>
    ///     A group arrangement (group proposals only).
    /// </summary>
    Arrangement,

    /// <summary>
    ///     A group activity (group proposals only).
    /// </summary>
    GroupActivity,
}

/// <summary>
///     The feeling behind a reaction. Voices list which feelings they can express, moods which they lean towards.
/// </summary>
public enum IntimacyFeeling : byte
{
    Content,
    Pleasure,
    Needy,
    Peak,
    Playful,
    Shy,
    Surprised,
    Assertive,
    Restrained,
}

/// <summary>
///     What a size comparison or a size requirement goes by. See <see cref="IntimacySize"/>.
/// </summary>
public enum IntimacySizeAxis : byte
{
    /// <summary>
    ///     Height and build together: how big someone is next to the other, all told.
    /// </summary>
    Overall,

    /// <summary>
    ///     Standing height. Narration only uses it while both partners stand.
    /// </summary>
    Height,

    /// <summary>
    ///     Body weight: lifting, carrying, sitting on someone.
    /// </summary>
    Weight,
}

/// <summary>
///     Roughly how high up the body a zone sits, for reaching up or bending down to it while both stand.
/// </summary>
public enum IntimacyZoneLevel : byte
{
    /// <summary>Head and neck.</summary>
    High,

    /// <summary>Shoulders, chest, arms, upper back.</summary>
    Upper,

    /// <summary>Belly, waist, hips, hands.</summary>
    Middle,

    /// <summary>Rear, groin, legs, feet, tail.</summary>
    Low,
}

/// <summary>
///     Whose body an activity's species lines ("-pads", "-scales"...) describe.
/// </summary>
public enum IntimacyActivitySide : byte
{
    /// <summary>The partner the lead is doing it to (a foot rub: the partner's feet).</summary>
    Partner,

    /// <summary>The lead (playing with their own feet: the lead's feet).</summary>
    Lead,
}

/// <summary>
///     Claw Command - a genital a character has, read from their body markings (see IntimacyGenitalPrototype).
/// </summary>
public enum IntimacyGenitalPart : byte
{
    Penis,
    Vagina,
    Breasts,
    Balls,
}

/// <summary>
///     Roughly which part of the body a zone is on, for clothing that leaves some of it bare (shorts, crop tops,
///     clothing made to be worn shirtless or without a bottom).
/// </summary>
public enum IntimacyZoneRegion : byte
{
    Head,
    Top,
    Arms,
    Hands,
    Bottom,
    Legs,
    Feet,
    Tail,
}

/// <summary>
///     How hands get past a piece of clothing to the skin beneath, for touches that need bare skin.
/// </summary>
public enum IntimacyGarmentAccess : byte
{
    /// <summary>It has to come off first.</summary>
    None,

    /// <summary>Hands slip under it: skirts, dresses, robes, hats.</summary>
    Under,

    /// <summary>It can be pushed or pulled aside: underwear, glasses, a headset.</summary>
    Aside,

    /// <summary>
    ///     It opens: unzipped or unbuttoned down the front, or tugged down past the hips. Jumpsuits, trousers, jeans,
    ///     shorts, suits, scrubs.
    /// </summary>
    Open,
}
