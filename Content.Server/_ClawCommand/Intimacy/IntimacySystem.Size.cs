// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._ClawCommand.Body;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared._ClawCommand.SizeManipulation;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Robust.Shared.Random;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Size: how the two partners compare in height and weight, and what that changes. Narration picks lines that
///     fit (rising up on tiptoe, being scooped up, one big hand doing the work of two small ones), and positions are
///     locked or unlocked by the size requirements on their sides. Always the current size: growth and shrinking
///     count just like the character's own height and build.
/// </summary>
public sealed partial class IntimacySystem
{
    [Dependency] private SizeManipulationSystem _size = default!;

    /// <summary>
    ///     A size word narration keys use ("much-taller") and how strong a difference it stands for (1 to 3).
    /// </summary>
    private readonly record struct SizeWord(string Word, int Tier);

    // How often each kind of narration reaches for a size line when one fits, before SizeEmphasis scales it.
    private const float SizeActionLineChance = 0.35f;
    private const float SizeFlourishChance = 0.3f;
    private const float SizePositionChance = 0.6f;
    private const float SizeActivityStartChance = 0.55f;
    private const float SizeActivityChance = 0.4f;
    private const float SizeReactionChance = 0.22f;
    private const float SizeClimaxChance = 0.5f;
    private const float SizeTurnChance = 0.65f;
    private const float SizeMeetingChance = 0.8f;

    #region Public API

    /// <summary>
    ///     How tall <paramref name="uid"/> stands and what they weigh right now, size changes included.
    /// </summary>
    public bool TryGetBuild(EntityUid uid, out IntimacyBuild build)
    {
        if (TryComp<BodyWeightComponent>(uid, out var weight) && weight.HeightCm > 0f && weight.Weight > 0f)
        {
            build = new IntimacyBuild(weight.HeightCm, weight.Weight);
            return true;
        }

        // The weight hasn't been worked out yet: the same figures, straight from the profile.
        if (TryComp<HumanoidProfileComponent>(uid, out var profile) && _proto.TryIndex(profile.Species, out var species))
        {
            var size = _size.GetMultiplier(uid);
            var height = profile.Height * size;
            var width = profile.Width * size;
            build = new IntimacyBuild(
                BodyWeight.GetHeightCm(species.BaseHeightCm, height),
                BodyWeight.GetWeight(species.BaseWeight, height, width));
            return true;
        }

        build = default;
        return false;
    }

    /// <summary>
    ///     How <paramref name="subject"/> measures up against <paramref name="other"/>.
    /// </summary>
    public IntimacySizeComparison CompareSize(EntityUid subject, EntityUid other)
    {
        return TryGetBuild(subject, out var mine) && TryGetBuild(other, out var theirs)
            ? IntimacySize.Compare(mine, theirs)
            : IntimacySizeComparison.Same;
    }

    #endregion

    /// <summary>
    ///     The size words for lines about <paramref name="subject"/> next to <paramref name="other"/>, best first:
    ///     the preferred axis, then overall size, then height while both stand. Empty when they're about the same.
    /// </summary>
    private List<SizeWord> SizeWords(EntityUid subject, EntityUid other, IntimacySizeAxis prefer, bool standing)
    {
        var words = new List<SizeWord>(6);
        var comparison = CompareSize(subject, other);

        if (prefer == IntimacySizeAxis.Weight)
            AddSizeWords(words, comparison, IntimacySizeAxis.Weight);

        if (prefer == IntimacySizeAxis.Height && standing)
            AddSizeWords(words, comparison, IntimacySizeAxis.Height);

        AddSizeWords(words, comparison, IntimacySizeAxis.Overall);

        if (prefer != IntimacySizeAxis.Height && standing)
            AddSizeWords(words, comparison, IntimacySizeAxis.Height);

        return words;
    }

    private static void AddSizeWords(List<SizeWord> words, IntimacySizeComparison comparison, IntimacySizeAxis axis)
    {
        var tier = IntimacySize.Tier(comparison, axis);
        var step = Math.Sign(tier);
        for (var t = tier; t != 0; t -= step)
        {
            if (IntimacySize.Word(axis, t) is { } word)
                words.Add(new SizeWord(word, Math.Abs(t)));
        }
    }

    /// <summary>
    ///     Scales the chance of a size line by how big the difference is: a slight one now and then, a huge one
    ///     most of the time.
    /// </summary>
    private bool RollSize(List<SizeWord> words, float chance, float cap = 0.9f)
    {
        if (words.Count == 0)
            return false;

        var emphasis = words.Max(w => w.Tier) switch
        {
            1 => 0.65f,
            2 => 1f,
            _ => 1.3f,
        };

        return _random.Prob(Math.Min(cap, chance * emphasis));
    }

    private static IEnumerable<string> SizeKeys(string prefix, List<SizeWord> words)
    {
        foreach (var word in words)
        {
            yield return $"{prefix}-{word.Word}";
        }
    }

    /// <summary>
    ///     Both stand on their own feet, in the position and in the game: the only time height lines (tiptoes,
    ///     stooping) make sense.
    /// </summary>
    private bool BothStanding(Session session)
    {
        if (!_proto.TryIndex(session.Position, out var position))
            return false;

        return position.A.Posture == IntimacyPosture.Standing
               && position.GetRole(IntimacyRoleSlot.B).Posture == IntimacyPosture.Standing
               && !_standing.IsDown(session.First)
               && !_standing.IsDown(session.Second);
    }

    /// <summary>
    ///     Why <paramref name="holder"/> can't take <paramref name="role"/> next to <paramref name="other"/>, or null.
    ///     <paramref name="viewerHolds"/> says whether the one asking would be the holder ("you're too...") or their
    ///     partner would ("{target} is too..."); <paramref name="viewerPartner"/> is named either way.
    /// </summary>
    private string? SizeBlocked(IntimacyRole role, EntityUid holder, EntityUid other, bool viewerHolds, EntityUid viewerPartner)
    {
        if (role.Size.Count == 0)
            return null;

        var comparison = CompareSize(holder, other);
        foreach (var requirement in role.Size)
        {
            var ratio = comparison.Ratio(requirement.Axis);
            if (requirement.Passes(ratio))
                continue;

            var who = Identity.Entity(viewerPartner, EntityManager);
            if ((viewerHolds ? requirement.Reason : requirement.PartnerReason) is { } reason)
                return Loc.GetString(reason, ("target", who));

            var tooBig = requirement.AtMost is { } most && ratio > most;
            return Loc.GetString(
                $"intimacy-blocked-size-{(viewerHolds ? "self" : "partner")}-{Key(requirement.Axis)}-{(tooBig ? "big" : "small")}",
                ("target", who));
        }

        return null;
    }

    /// <summary>
    ///     The partner's height and weight for the panel, and how they compare to the viewer.
    /// </summary>
    private string? DescribeSize(EntityUid viewer, EntityUid partner)
    {
        if (!TryGetBuild(partner, out var theirs))
            return null;

        var comparison = TryGetBuild(viewer, out var mine)
            ? IntimacySize.Compare(theirs, mine)
            : IntimacySizeComparison.Same;

        var heightTier = IntimacySize.Tier(comparison, IntimacySizeAxis.Height);
        var weightTier = IntimacySize.Tier(comparison, IntimacySizeAxis.Weight);

        var parts = new List<string>(2);
        if (IntimacySize.Word(IntimacySizeAxis.Height, heightTier) is { } heightWord)
            parts.Add(Loc.GetString("intimacy-ui-size-height", ("word", heightWord)));

        if (IntimacySize.Word(IntimacySizeAxis.Weight, weightTier) is { } weightWord)
            parts.Add(Loc.GetString("intimacy-ui-size-weight", ("word", weightWord)));

        var compare = parts.Count switch
        {
            0 => Loc.GetString("intimacy-ui-size-same"),
            1 => Loc.GetString("intimacy-ui-size-one", ("a", parts[0])),
            _ => Loc.GetString(Math.Sign(heightTier) == Math.Sign(weightTier) ? "intimacy-ui-size-and" : "intimacy-ui-size-but",
                ("a", parts[0]), ("b", parts[1])),
        };

        return Loc.GetString("intimacy-ui-size",
            ("height", (int) MathF.Round(theirs.HeightCm)),
            ("weight", (int) MathF.Round(theirs.WeightKg)),
            ("compare", compare));
    }

    /// <summary>
    ///     When a session starts with both on their feet, one of them sizes the other up: craning to meet their
    ///     eyes, or looking down at them fondly.
    /// </summary>
    private void NarrateMeeting(Session session)
    {
        if (_standing.IsDown(session.First) || _standing.IsDown(session.Second) || !_random.Prob(SizeMeetingChance))
            return;

        var (subject, other) = _random.Prob(0.5f) ? (session.First, session.Second) : (session.Second, session.First);
        var words = new List<SizeWord>(3);
        AddSizeWords(words, CompareSize(subject, other), IntimacySizeAxis.Height);
        if (words.Count == 0)
            return;

        Narrate(session, subject, PickLine(SizeKeys("intimacy-meet", words), PairArgs(subject, other)));
    }
}
