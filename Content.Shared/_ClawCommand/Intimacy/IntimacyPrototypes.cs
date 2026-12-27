// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Chat.Prototypes;
using Content.Shared.EntityEffects;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Tag;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - a part of the body that can be touched in the intimacy panel.
/// </summary>
/// <remarks>
///     Shapes are rectangles on the 32x32 body sprite, written "x0,y0,x1,y1" in sprite pixels with y growing
///     downwards. <see cref="IntimacyAngle.Side"/> shapes are for someone facing right; facing left mirrors them.
///     A zone without a shape for a view can still be reached from the zone list, it just isn't drawn.
/// </remarks>
[Prototype]
public sealed partial class IntimacyZonePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     Name in the panel and in the narration ("{target}'s neck").
    /// </summary>
    [DataField(required: true)]
    public LocId Name;

    /// <summary>
    ///     Names to use instead when the character has a marking on a layer, e.g. "muzzle" for lips with a snout.
    ///     The first match wins.
    /// </summary>
    [DataField]
    public List<IntimacyZoneNameVariant> NameVariants = new();

    /// <summary>
    ///     The zone only exists on characters with a marking on any of these layers (tails). Empty: everyone.
    /// </summary>
    [DataField]
    public List<HumanoidVisualLayers> RequiresAnyLayer = new();

    [DataField]
    public Dictionary<IntimacyAngle, List<Box2>> Shapes = new();

    /// <summary>
    ///     Inventory slots whose clothing covers this zone, outermost first. The first one worn is named in the
    ///     narration ("through her jumpsuit") and blocks actions that need bare skin.
    /// </summary>
    [DataField]
    public List<string> CoveredBy = new();

    /// <summary>
    ///     Covered whenever the character's mouth is blocked (masks that aren't pulled down, sealed helmets).
    /// </summary>
    [DataField]
    public bool Mouth;

    /// <summary>
    ///     0..1, how strongly touches here tend to get a reaction.
    /// </summary>
    [DataField]
    public float Sensitivity = 0.5f;

    /// <summary>
    ///     Wins over other zones where shapes overlap.
    /// </summary>
    [DataField]
    public int Priority;

    /// <summary>
    ///     Roughly how high up the body it is. Size lines use it for reaching up or bending down while standing.
    /// </summary>
    [DataField]
    public IntimacyZoneLevel Level = IntimacyZoneLevel.Middle;

    /// <summary>
    ///     Which part of the body it's on, for clothing that leaves some of it bare (shorts, crop tops...).
    /// </summary>
    [DataField]
    public IntimacyZoneRegion Region = IntimacyZoneRegion.Top;

    /// <summary>
    ///     The zone only exists on characters whose markings give them any of these (breasts, a penis...).
    /// </summary>
    [DataField]
    public List<IntimacyGenitalPart> RequiresGenital = new();

    /// <summary>
    ///     The genital this zone is: narration names it by its size and shape ("heavy breasts", "knotted cock") and
    ///     picks lines for its features.
    /// </summary>
    [DataField]
    public IntimacyGenitalPart? Genital;

    /// <summary>
    ///     Reachable wherever this other zone is: breasts wherever the chest is, genitals wherever the groin is.
    /// </summary>
    [DataField]
    public ProtoId<IntimacyZonePrototype>? ReachAs;

    /// <summary>
    ///     Underwear worn as a body marking on these layers covers the zone, innermost of all.
    /// </summary>
    [DataField]
    public List<HumanoidVisualLayers> CoveredByMarkings = new();

    [DataField]
    public int Order;
}

[DataDefinition]
public sealed partial class IntimacyZoneNameVariant
{
    [DataField(required: true)]
    public HumanoidVisualLayers Layer;

    [DataField(required: true)]
    public LocId Name;
}

/// <summary>
///     Claw Command - something one partner can do to a zone of the other.
///     Narration comes from "intimacy-act-[id]-..." locale strings, see IntimacySystem.Text.
/// </summary>
[Prototype]
public sealed partial class IntimacyActionPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public IntimacyMeans Means;

    [DataField(required: true)]
    public List<ProtoId<IntimacyZonePrototype>> Zones = new();

    /// <summary>
    ///     Can't be done through clothing.
    /// </summary>
    [DataField]
    public bool RequiresBare;

    /// <summary>
    ///     Works with a covered mouth (whispering).
    /// </summary>
    [DataField]
    public bool IgnoresMouthCover;

    /// <summary>
    ///     Whether gentle/firm/rough changes anything. Otherwise it's always narrated as gentle.
    /// </summary>
    [DataField]
    public bool UsesFirmness = true;

    [DataField]
    public SoundSpecifier? Sound;

    /// <summary>
    ///     0..1, how strongly it tends to get a reaction.
    /// </summary>
    [DataField]
    public float Intensity = 0.5f;

    /// <summary>
    ///     The feeling a reaction to it expresses, instead of the one picked from the partner's mood.
    /// </summary>
    [DataField]
    public IntimacyFeeling? Feeling;

    /// <summary>
    ///     Entity effects applied each time it's done: <c>user</c> to whoever does it, <c>target</c> to the partner.
    /// </summary>
    [DataField]
    public IntimacyEffects? Effects;

    [DataField]
    public int Order;
}

/// <summary>
///     Claw Command - a position two partners can agree to. It decides who reaches which zone with what, which
///     activities are possible, and how the partners are turned and laid down in the game.
/// </summary>
[Prototype]
public sealed partial class IntimacyPositionPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public LocId Description;

    [DataField]
    public LocId Category = "intimacy-category-standing";

    [DataField]
    public IntimacyFacing Facing = IntimacyFacing.None;

    [DataField(required: true)]
    public IntimacyRole A = default!;

    /// <summary>
    ///     The other side. Null for symmetric positions, where both partners use <see cref="A"/>.
    /// </summary>
    [DataField]
    public IntimacyRole? B;

    [DataField]
    public List<IntimacyPositionActivity> Activities = new();

    /// <summary>
    ///     The position a session starts in. Exactly one position should have this.
    /// </summary>
    [DataField]
    public bool Default;

    /// <summary>
    ///     Partners can turn each other around in it.
    /// </summary>
    [DataField]
    public bool CanTurnPartner;

    /// <summary>
    ///     Only used inside group arrangements (<see cref="IntimacyArrangementPrototype"/>): not offered to a pair.
    /// </summary>
    [DataField]
    public bool GroupOnly;

    /// <summary>
    ///     Entity effects applied when the partners move into it: <c>user</c> to side A, <c>target</c> to side B.
    /// </summary>
    [DataField]
    public IntimacyEffects? Effects;

    /// <summary>
    ///     Which size difference its narration looks at first: <c>Height</c> for standing face to face, <c>Weight</c>
    ///     for lifting and sitting on someone. Overall size is always the fallback.
    /// </summary>
    [DataField]
    public IntimacySizeAxis SizeBy = IntimacySizeAxis.Overall;

    [DataField]
    public int Order;

    public bool Symmetric => B == null;

    /// <summary>
    ///     Whether either side has a size requirement, i.e. whether it depends on how the two compare.
    /// </summary>
    public bool DependsOnSize => A.Size.Count > 0 || B is { Size.Count: > 0 };

    public IntimacyRole GetRole(IntimacyRoleSlot slot)
    {
        return slot == IntimacyRoleSlot.A ? A : B ?? A;
    }
}

[DataDefinition]
public sealed partial class IntimacyRole
{
    [DataField(required: true)]
    public LocId Name;

    [DataField]
    public IntimacyPosture Posture = IntimacyPosture.Standing;

    /// <summary>
    ///     How this side sees the partner. Null: however the partner actually faces them in the game.
    /// </summary>
    [DataField]
    public IntimacyView? View;

    /// <summary>
    ///     What this side reaches on the partner, per angle the partner is seen from.
    ///     Fixed views only need their own angle.
    /// </summary>
    [DataField]
    public Dictionary<IntimacyAngle, IntimacyReach> Reach = new();

    /// <summary>
    ///     This side has to be sitting (buckled into a chair, bed or similar).
    /// </summary>
    [DataField]
    public bool RequiresSeat;

    /// <summary>
    ///     This side has to be right next to a wall, window or door.
    /// </summary>
    [DataField]
    public bool RequiresWall;

    /// <summary>
    ///     How whoever takes this side has to compare to the partner in size; all of them must hold. Lifting someone
    ///     needs enough weight behind it, a lap has to be big enough to sit in... Positions that need a big size
    ///     difference stay locked, with the reason shown, until the right two partners try them.
    /// </summary>
    [DataField]
    public List<IntimacySizeRequirement> Size = new();

    /// <summary>
    ///     Zones of whoever takes this side that have to be bare (or reachable under or past their clothes).
    /// </summary>
    [DataField]
    public List<ProtoId<IntimacyZonePrototype>> RequiresBare = new();

    /// <summary>
    ///     Whoever takes this side decides how deep a cock goes here, whoever leads: the one riding, on top, behind,
    ///     pinning, lifting. A dominant partner still overrides it.
    /// </summary>
    [DataField]
    public bool DecidesDepth;
}

/// <summary>
///     Claw Command - a size condition on one side of a position. Ratios are this side's measure divided by the
///     partner's: <c>atLeast: 1.5</c> on <c>Weight</c> means at least half again as heavy as the partner.
/// </summary>
[DataDefinition]
public sealed partial class IntimacySizeRequirement
{
    [DataField]
    public IntimacySizeAxis Axis = IntimacySizeAxis.Overall;

    /// <summary>
    ///     This side has to be at least this many times the partner's measure.
    /// </summary>
    [DataField]
    public float? AtLeast;

    /// <summary>
    ///     This side can be at most this many times the partner's measure.
    /// </summary>
    [DataField]
    public float? AtMost;

    /// <summary>
    ///     Shown when the one who would take this side doesn't meet it, e.g. "{target} is too heavy for you to hold
    ///     up." Without it, a plain line by axis is used. Argument: <c>target</c>, the partner.
    /// </summary>
    [DataField]
    public LocId? Reason;

    /// <summary>
    ///     The same, shown when it's the partner who would take this side and doesn't meet it.
    /// </summary>
    [DataField]
    public LocId? PartnerReason;

    /// <summary>
    ///     Whether a ratio (this side's measure over the partner's) passes.
    /// </summary>
    public bool Passes(float ratio)
    {
        return (AtLeast is not { } least || ratio >= least) && (AtMost is not { } most || ratio <= most);
    }
}

[DataDefinition]
public sealed partial class IntimacyReach
{
    [DataField]
    public List<ProtoId<IntimacyZonePrototype>> Hands = new();

    [DataField]
    public List<ProtoId<IntimacyZonePrototype>> Mouth = new();

    [DataField]
    public List<ProtoId<IntimacyZonePrototype>> Body = new();

    [DataField]
    public List<ProtoId<IntimacyZonePrototype>> Tail = new();

    [DataField]
    public List<ProtoId<IntimacyZonePrototype>> Feet = new();

    public List<ProtoId<IntimacyZonePrototype>> Get(IntimacyMeans means)
    {
        return means switch
        {
            IntimacyMeans.Hands => Hands,
            IntimacyMeans.Mouth => Mouth,
            IntimacyMeans.Body => Body,
            IntimacyMeans.Feet => Feet,
            _ => Tail,
        };
    }
}

[DataDefinition]
public sealed partial class IntimacyPositionActivity
{
    [DataField(required: true)]
    public ProtoId<IntimacyActivityPrototype> Activity;

    /// <summary>
    ///     Which side can lead it.
    /// </summary>
    [DataField]
    public List<IntimacyRoleSlot> Leads = new() { IntimacyRoleSlot.A, IntimacyRoleSlot.B };

    /// <summary>
    ///     Only while the partner is seen from this angle (positions that follow the partner's facing).
    /// </summary>
    [DataField]
    public IntimacyAngle? RequiresAngle;
}

/// <summary>
///     Claw Command - something two partners do together for a while, at a pace either of them can change.
///     Narration comes from "intimacy-activity-[id]-..." locale strings.
/// </summary>
[Prototype]
public sealed partial class IntimacyActivityPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public LocId Description;

    [DataField]
    public List<IntimacyPace> Paces = new()
    {
        IntimacyPace.Slow,
        IntimacyPace.Steady,
        IntimacyPace.Fast,
        IntimacyPace.Frantic,
    };

    /// <summary>
    ///     Seconds between narration lines at each pace (slow, steady, fast, frantic).
    /// </summary>
    [DataField]
    public List<float> LineIntervals = new() { 10f, 8.5f, 7f, 6f };

    /// <summary>
    ///     Rhythm sound, played on every beat.
    /// </summary>
    [DataField]
    public SoundSpecifier? BeatSound;

    /// <summary>
    ///     Seconds between beats at each pace.
    /// </summary>
    [DataField]
    public List<float> BeatIntervals = new() { 1.5f, 1.05f, 0.75f, 0.55f };

    /// <summary>
    ///     Beat volume in dB at each pace.
    /// </summary>
    [DataField]
    public List<float> BeatVolumes = new() { -10f, -8f, -6f, -5f };

    /// <summary>
    ///     Played with some narration lines (kisses, licks).
    /// </summary>
    [DataField]
    public SoundSpecifier? LineSound;

    [DataField]
    public float LineSoundChance = 0.6f;

    /// <summary>
    ///     Chance per line that the partner reacts, at each pace. The leader reacts less often.
    /// </summary>
    [DataField]
    public List<float> ReactionChances = new() { 0.3f, 0.4f, 0.55f, 0.7f };

    /// <summary>
    ///     Both partners can climax during it.
    /// </summary>
    [DataField]
    public bool Climax;

    /// <summary>
    ///     The feeling reactions lean towards when the partner's mood doesn't say otherwise.
    /// </summary>
    [DataField]
    public IntimacyFeeling Feeling = IntimacyFeeling.Pleasure;

    /// <summary>
    ///     Neither side leads: both react equally.
    /// </summary>
    [DataField]
    public bool Mutual;

    /// <summary>
    ///     Entity effects applied on every narrated beat: <c>user</c> to the leader, <c>target</c> to the partner.
    /// </summary>
    [DataField]
    public IntimacyEffects? TickEffects;

    /// <summary>
    ///     Entity effects applied when someone climaxes during it: <c>user</c> to them, <c>target</c> to the partner.
    /// </summary>
    [DataField]
    public IntimacyEffects? ClimaxEffects;

    /// <summary>
    ///     Which size difference its narration looks at first, like <see cref="IntimacyPositionPrototype.SizeBy"/>.
    /// </summary>
    [DataField]
    public IntimacySizeAxis SizeBy = IntimacySizeAxis.Overall;

    /// <summary>
    ///     Whose body its species lines ("intimacy-activity-[id]-pads-N") describe: the partner's (a foot rub) or the
    ///     lead's own (playing with their own feet).
    /// </summary>
    [DataField]
    public IntimacyActivitySide AnatomyOf = IntimacyActivitySide.Partner;

    /// <summary>
    ///     Offered in every position where the lead reaches the partner like this, on top of the positions that list
    ///     it. Either side can lead it, whoever has the reach.
    /// </summary>
    [DataField]
    public IntimacyActivityReach? AnyPosition;

    /// <summary>
    ///     Genitals the lead has to have, all of them (a penis to take someone with).
    /// </summary>
    [DataField]
    public List<IntimacyGenitalPart> LeadParts = new();

    /// <summary>
    ///     Genitals the partner has to have, all of them.
    /// </summary>
    [DataField]
    public List<IntimacyGenitalPart> PartnerParts = new();

    /// <summary>
    ///     Zones of the lead that have to be bare (or reachable under or past their clothes).
    /// </summary>
    [DataField]
    public List<ProtoId<IntimacyZonePrototype>> LeadBare = new();

    /// <summary>
    ///     Zones of the partner that have to be bare (or reachable under or past their clothes).
    /// </summary>
    [DataField]
    public List<ProtoId<IntimacyZonePrototype>> PartnerBare = new();

    /// <summary>
    ///     Lines for particular bodies, first match wins: "intimacy-activity-[id]-[key]-..." when the lead and
    ///     partner have the listed genitals. Without a match the plain lines are used.
    /// </summary>
    [DataField]
    public List<IntimacyAnatomyLines> AnatomyLines = new();

    [DataField]
    public int Order;

    public float Pick(List<float> perPace, IntimacyPace pace, float fallback)
    {
        var i = (int) pace;
        return i < perPace.Count ? perPace[i] : perPace.Count > 0 ? perPace[^1] : fallback;
    }
}

/// <summary>
///     Claw Command - a sound a participant can make, by hand from the panel or as a reaction.
///     Either one of the character's own emote sounds (purrs, whines, chirps...) or a sound set of its own (moans).
/// </summary>
[Prototype]
public sealed partial class IntimacyVoicePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    /// <summary>
    ///     Play this emote from the character's own voice. The voice is only offered if their voice has it.
    /// </summary>
    [DataField]
    public ProtoId<EmotePrototype>? Emote;

    [DataField]
    public SoundSpecifier? Feminine;

    [DataField]
    public SoundSpecifier? Masculine;

    [DataField]
    public SoundSpecifier? FeminineHeated;

    [DataField]
    public SoundSpecifier? MasculineHeated;

    [DataField]
    public List<IntimacyFeeling> Feelings = new();

    [DataField]
    public int Order;
}

/// <summary>
///     Claw Command - how a participant feels. Players pick one in the panel; it changes how they react to being
///     touched (how often, how loudly, which feeling the reaction expresses) and colours their reaction lines
///     ("intimacy-react-[key]-N") and the line said when they switch to it ("intimacy-mood-[key]-N").
/// </summary>
[Prototype]
public sealed partial class IntimacyMoodPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public LocId Description;

    /// <summary>
    ///     The feeling behind touches made in this mood (tender, teasing, playful, hungry): the panel uses it, so the
    ///     player sets a mood once instead of picking a feeling for every touch.
    /// </summary>
    [DataField]
    public IntimacyIntent Intent = IntimacyIntent.Tender;

    [DataField]
    public int Order;

    /// <summary>
    ///     The mood everyone starts in. No reaction lines of its own: the touch decides how a reaction feels.
    ///     Exactly one mood should have this.
    /// </summary>
    [DataField]
    public bool Default;

    /// <summary>
    ///     Switched to automatically after climaxing. At most one mood should have this.
    /// </summary>
    [DataField]
    public bool AfterClimax;

    /// <summary>
    ///     Multiplies the chance to react at all.
    /// </summary>
    [DataField]
    public float ReactionChance = 1f;

    /// <summary>
    ///     Added to how heated reactions are (above 0.7, moans use their heated sounds).
    /// </summary>
    [DataField]
    public float Heat;

    /// <summary>
    ///     Sounds made by hand from the panel use their heated versions.
    /// </summary>
    [DataField]
    public bool Heated;

    /// <summary>
    ///     The feelings reactions express in this mood, weighted. Empty: the touch decides.
    /// </summary>
    [DataField]
    public Dictionary<IntimacyFeeling, float> Feelings = new();

    /// <summary>
    ///     Key used in locale strings. Defaults to the ID in lower case.
    /// </summary>
    [DataField]
    public string? TextKey;

    public string Key => TextKey ?? ID.ToLowerInvariant();
}

/// <summary>
///     Claw Command - entity effects (the same ones reagents use: mood, status effects, chemicals, healing...)
///     applied by intimacy actions, positions and activities.
/// </summary>
[DataDefinition]
public sealed partial class IntimacyEffects
{
    /// <summary>
    ///     Applied to whoever does it (the actor, side A of a position, the leader, the one climaxing).
    /// </summary>
    [DataField]
    public EntityEffect[] User = [];

    /// <summary>
    ///     Applied to their partner.
    /// </summary>
    [DataField]
    public EntityEffect[] Target = [];
}

/// <summary>
///     Claw Command - how a species' body reads in the intimacy panel: what its parts are called (footpaws, talons,
///     a beak) and which features narration can dwell on (pads, claws, fur, scales, feathers...).
/// </summary>
/// <remarks>
///     Tags pick extra lines wherever text for them exists: <c>intimacy-act-[action]-[zone]-[tag]-N</c> when the
///     partner's body has it, <c>intimacy-anatomy-[means]-[tag]-N</c> for what the actor touches with,
///     <c>intimacy-anatomy-on-[tag]-N</c> for bare skin (fur, scales...) under the actor's hands, and
///     <c>intimacy-activity-[id]-[tag]-N</c>. A species without an anatomy just uses the plain names.
/// </remarks>
[Prototype]
public sealed partial class IntimacyAnatomyPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public List<ProtoId<SpeciesPrototype>> Species = new();

    /// <summary>
    ///     What zones are called on this species ("footpaws" instead of "feet"). Wins over marking-based names.
    /// </summary>
    [DataField]
    public Dictionary<ProtoId<IntimacyZonePrototype>, LocId> Names = new();

    /// <summary>
    ///     Body features narration can pick lines for, lower case: <c>pads</c>, <c>claws</c>, <c>fur</c>...
    /// </summary>
    [DataField]
    public List<string> Tags = new();

    /// <summary>
    ///     Of <see cref="Tags"/>, the ones that describe the body's surface (fur, scales, feathers): used for touches
    ///     on bare skin anywhere, not just a particular zone.
    /// </summary>
    [DataField]
    public List<string> Surface = new();
}

/// <summary>
///     Claw Command - reach an activity needs (<see cref="IntimacyActivityPrototype.AnyPosition"/>): the lead touches
///     any of <see cref="Zones"/> on the partner with <see cref="Means"/>.
/// </summary>
[DataDefinition]
public sealed partial class IntimacyActivityReach
{
    [DataField(required: true)]
    public IntimacyMeans Means;

    [DataField(required: true)]
    public List<ProtoId<IntimacyZonePrototype>> Zones = new();
}

/// <summary>
///     Claw Command - a set of activity lines for particular bodies, see <see cref="IntimacyActivityPrototype.AnatomyLines"/>.
/// </summary>
[DataDefinition]
public sealed partial class IntimacyAnatomyLines
{
    /// <summary>
    ///     Goes into the line keys: "intimacy-activity-[id]-[key]-slow-N", "-[key]-partner-N", "-[key]-start-N"...
    /// </summary>
    [DataField(required: true)]
    public string Key = string.Empty;

    /// <summary>
    ///     Genitals the lead has to have, all of them.
    /// </summary>
    [DataField]
    public List<IntimacyGenitalPart> Lead = new();

    /// <summary>
    ///     Genitals the partner has to have, all of them.
    /// </summary>
    [DataField]
    public List<IntimacyGenitalPart> Partner = new();

    /// <summary>
    ///     Whose cock goes inside the other in this version, if anyone's: then one of the two decides how deep
    ///     (<see cref="IntimacyDepth"/>), and narration has lines per depth.
    /// </summary>
    [DataField]
    public IntimacyActivitySide? Penetrator;

    /// <summary>
    ///     Where it goes: <c>Body</c> (pussy or ass) or <c>Mouth</c>.
    /// </summary>
    [DataField]
    public IntimacyPenetration Into = IntimacyPenetration.Body;
}

/// <summary>
///     Claw Command - what a set of genital markings is: which part, how big next to the other markings of that part
///     (measured on the sprites), and its features for narration (knot, sheath, hard...). A character's markings
///     decide which genital zones they have and how those are named and described.
/// </summary>
/// <remarks>
///     Size goes into narration as "small" (1), "big" (one below the top size of the part and up) or "huge" (the top
///     size): <c>intimacy-act-[action]-[zone]-[size or feature]-N</c>, <c>intimacy-part-[part]-[size or feature]-N</c>.
/// </remarks>
[Prototype]
public sealed partial class IntimacyGenitalPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public IntimacyGenitalPart Part;

    /// <summary>
    ///     1 is the smallest marking of the part.
    /// </summary>
    [DataField]
    public int Size = 1;

    /// <summary>
    ///     Features narration can pick lines for, lower case: <c>knot</c>, <c>sheath</c>, <c>hard</c>, <c>furred</c>...
    /// </summary>
    [DataField]
    public List<string> Tags = new();

    [DataField(required: true)]
    public List<ProtoId<MarkingPrototype>> Markings = new();
}

/// <summary>
///     Claw Command - a kind of clothing as intimacy narration names it ("skirt", "boots", "panties"), with how hands
///     get past it. Worn items are matched by their tags and the words of their prototype ID and name, so thousands
///     of items share a few dozen kinds; the highest priority match wins. Colour and material are added on top
///     ("black leather boots"), see <see cref="IntimacyClothingWordPrototype"/>.
/// </summary>
[Prototype]
public sealed partial class IntimacyGarmentPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    /// <summary>
    ///     Inventory slots it applies to. Empty: any slot.
    /// </summary>
    [DataField]
    public List<string> Slots = new();

    /// <summary>
    ///     Any of these matches. A keyword of several words needs all of them ("lab coat").
    /// </summary>
    [DataField]
    public List<string> Keywords = new();

    /// <summary>
    ///     Any of these entity tags matches.
    /// </summary>
    [DataField]
    public List<ProtoId<TagPrototype>> Tags = new();

    /// <summary>
    ///     Higher wins. Slot defaults (matching everything in a slot) sit at 0.
    /// </summary>
    [DataField]
    public int Priority;

    /// <summary>
    ///     The body regions this kind names the item for. A shirt-and-jeans outfit is a "shirt" on the chest and
    ///     "jeans" below the waist. Empty: everywhere.
    /// </summary>
    [DataField]
    public List<IntimacyZoneRegion> Regions = new();

    [DataField]
    public IntimacyGarmentAccess Access = IntimacyGarmentAccess.None;

    /// <summary>
    ///     The body regions <see cref="Access"/> works for (a skirt only lets hands under it to the hips and thighs, a
    ///     jacket only to the chest). Empty: everywhere it covers.
    /// </summary>
    [DataField]
    public List<IntimacyZoneRegion> AccessRegions = new();

    /// <summary>
    ///     Nothing gets through it: hardsuits, armour, sealed helmets.
    /// </summary>
    [DataField]
    public bool Sealed;

    /// <summary>
    ///     Body regions it leaves bare despite its slot (shorts: legs; a crop top: nothing below the chest is zone-wise
    ///     its business, so list the zones instead).
    /// </summary>
    [DataField]
    public List<IntimacyZoneRegion> Exposes = new();

    /// <summary>
    ///     Zones it leaves bare despite its slot.
    /// </summary>
    [DataField]
    public List<ProtoId<IntimacyZonePrototype>> ExposesZones = new();
}

/// <summary>
///     Claw Command - a colour or material clothing narration can mention ("black", "leather"), found in an item's
///     prototype ID or name, or (colours) nearest to the colour it was painted.
/// </summary>
[Prototype]
public sealed partial class IntimacyClothingWordPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    /// <summary>
    ///     A material ("leather") rather than a colour.
    /// </summary>
    [DataField]
    public bool Material;

    /// <summary>
    ///     Words that mean it, lower case.
    /// </summary>
    [DataField]
    public List<string> Words = new();

    /// <summary>
    ///     For colours: the shade painted clothing is matched against (nearest wins).
    /// </summary>
    [DataField]
    public Color? Shade;
}
