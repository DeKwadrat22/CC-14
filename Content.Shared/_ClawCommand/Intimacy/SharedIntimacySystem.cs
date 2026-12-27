// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._ClawCommand.CCVar;
using Content.Shared._ClawCommand.Silicons.StationAi;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Configuration;
using Robust.Shared.Utility;

namespace Content.Shared._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - the intimacy panel: a close-up of the partner where both players, with the panel open on each
///     other, touch, kiss and hold one another, agree on positions and activities and set their own stance and mood.
/// </summary>
/// <remarks>
///     Nothing happens until both have the panel open on each other, within one tile; closing it on either side or
///     moving apart ends it. Only adult player characters take part.
/// </remarks>
public abstract partial class SharedIntimacySystem : EntitySystem
{
    [Dependency] protected IConfigurationManager Cfg = default!;
    [Dependency] protected SharedTransformSystem XformSystem = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedStationAiHologramSystem _hologram = default!;

    public static readonly SpriteSpecifier HeartIcon =
        new SpriteSpecifier.Texture(new("/Textures/_ClawCommand/Interface/VerbIcons/intimacy.svg.192dpi.png"));

    /// <summary>
    ///     No setting can lower the age limit below this.
    /// </summary>
    public const int AbsoluteMinimumAge = 18;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<HumanoidProfileComponent, GetVerbsEvent<ExamineVerb>>(OnGetExamineVerbs);
    }

    private void OnGetExamineVerbs(Entity<HumanoidProfileComponent> ent, ref GetVerbsEvent<ExamineVerb> args)
    {
        var user = args.User;
        var target = ent.Owner;

        // Claw Command - a station AI takes part through the character hologram it's projecting, and a hologram has no
        // life of its own to check (it goes when its AI does).
        var body = _hologram.BodyOf(user);

        if (user == target || body == target || !Cfg.GetCVar(ClawCCVars.IntimacyEnabled))
            return;

        if (!TryComp<HumanoidProfileComponent>(body, out var userProfile)
            || !IsOldEnough(userProfile)
            || !IsOldEnough(ent.Comp)
            || !_mobState.IsAlive(user)
            || !_hologram.IsCharacterHologram(target) && !_mobState.IsAlive(target))
        {
            return;
        }

        var inRange = InIntimacyRange(body, target);
        args.Verbs.Add(new ExamineVerb
        {
            Act = () => OpenPanel(user, target),
            Text = Loc.GetString("intimacy-verb-text"),
            Message = Loc.GetString(inRange ? "intimacy-verb-message" : "intimacy-verb-too-far"),
            Disabled = !inRange,
            Category = VerbCategory.Examine,
            Priority = -1,
            Icon = HeartIcon,
        });
    }

    /// <summary>
    ///     Opens the panel for <paramref name="user"/> on <paramref name="target"/>. Server only.
    /// </summary>
    protected virtual void OpenPanel(EntityUid user, EntityUid target)
    {
    }

    public int MinimumAge => Math.Max(AbsoluteMinimumAge, Cfg.GetCVar(ClawCCVars.IntimacyMinimumAge));

    public bool IsOldEnough(HumanoidProfileComponent profile)
    {
        return profile.Age >= MinimumAge;
    }

    public float Range => Math.Max(0.5f, Cfg.GetCVar(ClawCCVars.IntimacyRange));

    public bool InIntimacyRange(EntityUid a, EntityUid b)
    {
        return _interaction.InRangeUnobstructed(a, b, Range);
    }

    /// <summary>
    ///     How far apart two people with places in the same group arrangement can be: someone in front and someone
    ///     behind have a third between them.
    /// </summary>
    public float GroupRange => Range + 1.2f;

    public bool InIntimacyRange(EntityUid a, EntityUid b, float range)
    {
        return _interaction.InRangeUnobstructed(a, b, range);
    }

    /// <summary>
    ///     How <paramref name="partner"/> looks to <paramref name="viewer"/> going by where each of them stands and
    ///     which way the partner faces in the game.
    /// </summary>
    public IntimacyView GetLiveView(EntityUid viewer, EntityUid partner)
    {
        var (partnerPos, partnerRot) = XformSystem.GetWorldPositionRotation(partner);
        var viewerPos = XformSystem.GetWorldPosition(viewer);
        return GetRelativeView(partnerRot, partnerPos, viewerPos);
    }

    /// <summary>
    ///     Facing the viewer (within 50 degrees) is the front, facing away (within 50 degrees) the back, anything
    ///     else a side profile. Front and back get a little more room, as they're what people aim for.
    /// </summary>
    public static IntimacyView GetRelativeView(Angle partnerRotation, Vector2 partnerPos, Vector2 viewerPos)
    {
        var toViewer = viewerPos - partnerPos;
        if (toViewer.LengthSquared() < 0.0001f)
            return IntimacyView.Front;

        var towardViewer = Angle.FromWorldVec(toViewer);
        var relative = Math.IEEERemainder((partnerRotation - towardViewer).Degrees, 360.0);

        if (Math.Abs(relative) <= 50)
            return IntimacyView.Front;

        if (Math.Abs(relative) >= 130)
            return IntimacyView.Back;

        // Turned counter-clockwise from facing the viewer: the viewer sees them facing to the right.
        return relative > 0 ? IntimacyView.Right : IntimacyView.Left;
    }

    public static IntimacyAngle GetAngle(IntimacyView view)
    {
        return view switch
        {
            IntimacyView.Front => IntimacyAngle.Front,
            IntimacyView.Back => IntimacyAngle.Back,
            _ => IntimacyAngle.Side,
        };
    }

    public static Direction GetSpriteDirection(IntimacyView view)
    {
        return view switch
        {
            IntimacyView.Front => Direction.South,
            IntimacyView.Back => Direction.North,
            IntimacyView.Right => Direction.East,
            _ => Direction.West,
        };
    }

    /// <summary>
    ///     A zone shape in the given view. Side shapes are drawn facing right; the left view mirrors them.
    /// </summary>
    public static Box2 GetShape(Box2 shape, IntimacyView view)
    {
        if (view != IntimacyView.Left)
            return shape;

        return new Box2(32f - shape.Right, shape.Bottom, 32f - shape.Left, shape.Top);
    }
}
