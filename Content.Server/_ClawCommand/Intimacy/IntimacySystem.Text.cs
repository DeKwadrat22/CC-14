// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Robust.Shared.Random;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Narration. Every line is a locale string with numbered variants ("intimacy-act-kiss-gentle-1", "-2", ...);
///     one variant is picked at random, from the most specific key that has any.
/// </summary>
/// <remarks>
///     Arguments: user (who does it), target (to whom), part (the zone's name on the target), through (", through
///     her jumpsuit" or empty), flourish (an intent/stance clause, a size or species clause, or empty), ufeet and
///     uhands (what the actor's own feet and hands are called: "footpaws", "paws").
///     Lines about the two bodies come first when they fit: the partner's species ("-pads", "-scales") and how the
///     two compare in size ("-taller", "-much-smaller"); see IntimacySystem.Size and IntimacySystem.Anatomy.
/// </remarks>
public sealed partial class IntimacySystem
{
    private const int MaxVariants = 24;

    /// <summary>
    ///     How often an action goes for a line written for the position it happens in
    ///     ("intimacy-act-[action]-[zone]-in-[position]-N"), when there is one.
    /// </summary>
    private const float PositionActionLineChance = 0.6f;

    /// <summary>
    ///     How often a touch that doesn't need bare skin goes under or past clothing that allows it, instead of
    ///     through it.
    /// </summary>
    private const float UnderClothesChance = 0.45f;

    private readonly Dictionary<string, int> _variantCounts = new();

    private int VariantCount(string baseKey)
    {
        if (_variantCounts.TryGetValue(baseKey, out var count))
            return count;

        count = 0;
        while (count < MaxVariants && _loc.HasString($"{baseKey}-{count + 1}"))
        {
            count++;
        }

        _variantCounts[baseKey] = count;
        return count;
    }

    private bool HasLines(string baseKey)
    {
        return VariantCount(baseKey) > 0;
    }

    /// <summary>
    ///     A random variant ("...-3") of the first key in <paramref name="baseKeys"/> that has any, or null.
    /// </summary>
    private string? PickKey(IEnumerable<string> baseKeys)
    {
        foreach (var baseKey in baseKeys)
        {
            var count = VariantCount(baseKey);
            if (count > 0)
                return $"{baseKey}-{_random.Next(1, count + 1)}";
        }

        return null;
    }

    /// <summary>
    ///     A random variant of the first key in <paramref name="baseKeys"/> that has any, formatted, or null.
    /// </summary>
    private string? PickLine(IEnumerable<string> baseKeys, params (string, object)[] args)
    {
        return PickKey(baseKeys) is { } key ? Loc.GetString(key, args) : null;
    }

    private static string Key<T>(T value) where T : struct, Enum
    {
        return value.ToString().ToLowerInvariant();
    }

    private static string Key(string id)
    {
        return id.ToLowerInvariant();
    }

    /// <summary>
    ///     "dom" or "sub" for lines that differ by stance; a switch is either, at random. Null without a stance.
    /// </summary>
    private string? StanceKey(EntityUid uid)
    {
        if (!TryComp<IntimacyParticipantComponent>(uid, out var participant))
            return null;

        return participant.Stance switch
        {
            IntimacyStance.Dominant => "dom",
            IntimacyStance.Submissive => "sub",
            IntimacyStance.Switch => _random.Prob(0.5f) ? "dom" : "sub",
            _ => null,
        };
    }

    private IntimacyMoodPrototype MoodOf(EntityUid uid)
    {
        if (TryComp<IntimacyParticipantComponent>(uid, out var participant)
            && participant.Mood is { } mood
            && _proto.TryIndex(mood, out var proto))
        {
            return proto;
        }

        return DefaultMood();
    }

    private EntityUid Ident(EntityUid uid)
    {
        return Identity.Entity(uid, EntityManager);
    }

    /// <summary>
    ///     A closing clause for an action line, flavoured by the intent and the actor's stance. Often empty.
    /// </summary>
    private string PickFlourish(EntityUid actor, EntityUid target, IntimacyIntent intent)
    {
        if (!_random.Prob(0.5f))
            return string.Empty;

        var intentKey = Key(intent);
        var keys = new List<string>(2);
        if (StanceKey(actor) is { } stance && _random.Prob(0.6f))
            keys.Add($"intimacy-flourish-{intentKey}-{stance}");

        keys.Add($"intimacy-flourish-{intentKey}");
        return PickLine(keys, PairArgs(actor, target)) ?? string.Empty;
    }

    /// <summary>
    ///     A closing clause about the two bodies, or null: how their sizes compare (reaching up, bending down, big
    ///     hands), what the actor touches with (claws held back, a cold nose, soft pads) or what's under their hands
    ///     (fur, scales, feathers).
    /// </summary>
    private string? PickBodyFlourish(
        EntityUid actor,
        EntityUid target,
        IntimacyActionPrototype action,
        IntimacyZonePrototype zone,
        bool skin,
        List<SizeWord> sizeWords,
        (string, object)[] args)
    {
        var means = Key(action.Means);

        if (RollSize(sizeWords, SizeFlourishChance, cap: 0.6f))
        {
            var zoneKey = Key(zone.ID);
            var level = Key(zone.Level);
            var keys = new List<string>(sizeWords.Count * 3);
            keys.AddRange(SizeKeys($"intimacy-size-{means}-{zoneKey}", sizeWords));
            keys.AddRange(SizeKeys($"intimacy-size-{means}-{level}", sizeWords));
            keys.AddRange(SizeKeys($"intimacy-size-{means}", sizeWords));
            if (PickLine(keys, args) is { } sized)
                return sized;
        }

        if (_random.Prob(SpeciesFlourishChance)
            && PickLine(TagKeys($"intimacy-anatomy-{means}", AnatomyTags(actor)), args) is { } own)
        {
            return own;
        }

        if (skin
            && action.Means is IntimacyMeans.Hands or IntimacyMeans.Feet
            && !zone.Mouth
            && _random.Prob(SpeciesSurfaceChance)
            && PickLine(TagKeys("intimacy-anatomy-on", SurfaceTags(target)), args) is { } surface)
        {
            return surface;
        }

        return null;
    }

    /// <summary>
    ///     Now and then, in a group: ", even as {other} keeps them busy" when the target is doing something with someone
    ///     else, or ", never missing a beat with {other}" when the actor is. Null otherwise.
    /// </summary>
    private string? GroupFlourish(EntityUid actor, EntityUid target)
    {
        if (GroupMembers(actor).Count < 3 || !_random.Prob(0.35f))
            return null;

        foreach (var (who, key) in new[] { (target, "intimacy-group-flourish-busy"), (actor, "intimacy-group-flourish-self-busy") })
        {
            foreach (var session in SessionsOf(who))
            {
                var other = session.Other(who);
                if (session.Activity == null || other == actor || other == target)
                    continue;

                return PickLine(new[] { key }, PairArgs(actor, target, ("other", Ident(other))));
            }
        }

        return null;
    }

    private string ComposeActionLine(
        Session session,
        EntityUid actor,
        EntityUid target,
        IntimacyActionPrototype action,
        IntimacyZonePrototype zone,
        IntimacyFirmness firmness,
        IntimacyIntent intent,
        List<CoverLayer> cover)
    {
        var a = Key(action.ID);
        var z = Key(zone.ID);
        var f = Key(action.UsesFirmness ? firmness : IntimacyFirmness.Gentle);
        var user = Ident(actor);
        var who = Ident(target);

        // Through the clothes, or past them to bare skin: under a skirt, panties pushed aside. Touches that need
        // skin always go past them; others do now and then when they can.
        var through = string.Empty;
        var skin = cover.Count == 0;
        if (cover.Count > 0)
        {
            if (BlockingLayer(cover) == null && (action.RequiresBare || _random.Prob(UnderClothesChance)))
            {
                through = BareVia(cover, target, zone.Region);
                skin = true;
            }
            else
            {
                through = Loc.GetString("intimacy-through", ("target", who), ("clothing", cover[0].Phrase));
            }
        }

        var standing = BothStanding(session);
        var sizeWords = SizeWords(actor, target, standing ? IntimacySizeAxis.Height : IntimacySizeAxis.Overall, standing);

        // Whole lines written for these two bodies come first, when they fit: the genital's features, the partner's
        // species (bare skin only, a paw pad doesn't show through a boot), then the size difference.
        var special = new List<string>(16);

        // Lines written for this touch in this very position: holding an ankle while they sit on your shoulders
        // is support, not just a touch.
        if (_random.Prob(PositionActionLineChance))
            special.Add($"intimacy-act-{a}-{z}-in-{Key(session.Position.Id)}");

        // A knot, a sheath, how big: "intimacy-act-suck-penis-knot-N".
        if (skin && zone.Genital is { } genitalPart && _random.Prob(GenitalActionLineChance))
            special.AddRange(TagKeys($"intimacy-act-{a}-{z}", GenitalTags(target, genitalPart)));

        if (skin && _random.Prob(SpeciesActionLineChance))
            special.AddRange(TagKeys($"intimacy-act-{a}-{z}", AnatomyTags(target)));

        if (RollSize(sizeWords, SizeActionLineChance))
        {
            special.AddRange(SizeKeys($"intimacy-act-{a}-{z}", sizeWords));
            special.AddRange(SizeKeys($"intimacy-act-{a}", sizeWords));
        }

        var args = new (string, object)[]
        {
            ("user", user),
            ("target", who),
            ("part", NarrationName(zone, target)),
            ("through", through),
            ("flourish", string.Empty),
        };

        // Both bodies too ($umouth, $tcock...), after the fixed ones so args[4] stays the flourish.
        var bodies = new List<(string, object)>(14);
        AddBodyArgs(bodies, "u", actor);
        AddBodyArgs(bodies, "t", target);
        args = args.Concat(bodies).ToArray();

        var key = PickKey(special);

        // A body line already says something about the bodies; otherwise the closing clause might. In a group, it can
        // be about the others: touching someone who's busy with someone else, or while busy oneself.
        args[4] = ("flourish", GroupFlourish(actor, target) ?? (key == null
            ? PickBodyFlourish(actor, target, action, zone, skin, sizeWords, args) ?? PickFlourish(actor, target, intent)
            : PickFlourish(actor, target, intent)));

        key ??= PickKey(new[]
        {
            $"intimacy-act-{a}-{z}-{f}",
            $"intimacy-act-{a}-{z}",
            $"intimacy-act-{a}-{f}",
            $"intimacy-act-{a}",
        });

        return Loc.GetString(key ?? "intimacy-act-fallback", args);
    }

    /// <summary>
    ///     Says a line about the whole group: subtle chat from <paramref name="source"/>, every member's panel log.
    /// </summary>
    private void NarrateGroup(Group group, EntityUid source, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        _chat.SendIntimacyNarration(source, text, NarratesFar(source));
        foreach (var uid in group.Members)
        {
            SendLog(uid, text);
        }

        _adminLog.Add(LogType.Intimacy, LogImpact.Low, $"{ToPrettyString(Player(source)):player} (intimacy group): {text}");
    }

    /// <summary>
    ///     Says a line to both partners and whoever is close enough to notice (the subtle chat range), puts it in
    ///     both panels' logs, and logs it for admins.
    /// </summary>
    private void Narrate(Session session, EntityUid source, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        _chat.SendIntimacyNarration(source, text, NarratesFar(source));

        // Everyone in the group reads it in their panel, not just the two it's about.
        var readers = new HashSet<EntityUid>(GroupMembers(session.First)) { session.First, session.Second };
        foreach (var uid in readers)
        {
            SendLog(uid, text);
        }

        _adminLog.Add(LogType.Intimacy, LogImpact.Low, $"{ToPrettyString(Player(source)):player} (intimacy): {text}");
    }
}
