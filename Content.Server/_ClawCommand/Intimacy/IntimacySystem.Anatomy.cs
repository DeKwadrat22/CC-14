// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Species anatomy (<see cref="IntimacyAnatomyPrototype"/>): what a body's parts are called (a vulpkanin has
///     footpaws, a vox a beak) and the features narration can dwell on (soft pads, claws, scales, feathers).
/// </summary>
public sealed partial class IntimacySystem
{
    private static readonly ProtoId<IntimacyZonePrototype> FeetZone = "Feet";
    private static readonly ProtoId<IntimacyZonePrototype> HandsZone = "Hands";
    private static readonly ProtoId<IntimacyZonePrototype> LipsZone = "Lips";
    private static readonly ProtoId<IntimacyZonePrototype> BellyZone = "Belly";
    private static readonly ProtoId<IntimacyZonePrototype> BreastsZone = "Breasts";
    private static readonly ProtoId<IntimacyZonePrototype> PenisZone = "Penis";
    private static readonly ProtoId<IntimacyZonePrototype> BallsZone = "Balls";
    private static readonly ProtoId<IntimacyZonePrototype> VaginaZone = "Vagina";

    // How often a line goes for the species when one fits.
    private const float SpeciesActionLineChance = 0.5f;
    private const float SpeciesFlourishChance = 0.22f;
    private const float SpeciesSurfaceChance = 0.2f;
    private const float SpeciesActivityChance = 0.35f;

    private Dictionary<ProtoId<SpeciesPrototype>, IntimacyAnatomyPrototype>? _anatomies;

    private Dictionary<ProtoId<SpeciesPrototype>, IntimacyAnatomyPrototype> Anatomies
    {
        get
        {
            if (_anatomies != null)
                return _anatomies;

            _anatomies = new Dictionary<ProtoId<SpeciesPrototype>, IntimacyAnatomyPrototype>();
            foreach (var anatomy in _proto.EnumeratePrototypes<IntimacyAnatomyPrototype>().OrderBy(a => a.ID))
            {
                foreach (var species in anatomy.Species)
                {
                    if (!_anatomies.TryAdd(species, anatomy))
                        Log.Warning($"Species {species} has more than one intimacyAnatomy; using {_anatomies[species].ID}.");
                }
            }

            return _anatomies;
        }
    }

    /// <summary>
    ///     The anatomy of <paramref name="uid"/>'s species, if it has one.
    /// </summary>
    public IntimacyAnatomyPrototype? AnatomyOf(EntityUid uid)
    {
        return TryComp<HumanoidProfileComponent>(uid, out var profile)
            ? Anatomies.GetValueOrDefault(profile.Species)
            : null;
    }

    private IReadOnlyList<string> AnatomyTags(EntityUid uid)
    {
        return AnatomyOf(uid)?.Tags ?? (IReadOnlyList<string>) Array.Empty<string>();
    }

    private IReadOnlyList<string> SurfaceTags(EntityUid uid)
    {
        return AnatomyOf(uid)?.Surface ?? (IReadOnlyList<string>) Array.Empty<string>();
    }

    /// <summary>
    ///     Keys for a body's features in random order, so every feature gets its turn.
    /// </summary>
    private List<string> TagKeys(string prefix, IReadOnlyList<string> tags)
    {
        var keys = new List<string>(tags.Count);
        foreach (var tag in tags)
        {
            keys.Add($"{prefix}-{tag}");
        }

        _random.Shuffle(keys);
        return keys;
    }

    /// <summary>
    ///     What a zone is called on <paramref name="uid"/>: their species' name for it, a marking's (a snout makes
    ///     lips a muzzle), or the plain one.
    /// </summary>
    private string ZoneName(IntimacyZonePrototype zone, EntityUid uid)
    {
        if (AnatomyOf(uid) is { } anatomy && anatomy.Names.TryGetValue(zone.ID, out var speciesName))
            return Loc.GetString(speciesName);

        if (zone.NameVariants.Count > 0)
        {
            var layers = MarkedLayers(uid);
            foreach (var variant in zone.NameVariants)
            {
                if (layers.Contains(variant.Layer))
                    return Loc.GetString(variant.Name);
            }
        }

        return Loc.GetString(zone.Name);
    }

    private string PartName(EntityUid uid, ProtoId<IntimacyZonePrototype> zone)
    {
        return _proto.TryIndex(zone, out var proto) ? ZoneName(proto, uid) : zone.Id.ToLowerInvariant();
    }

    /// <summary>
    ///     Arguments for position lines: the two sides, and their bodies (see <see cref="AddBodyArgs"/>) as
    ///     <c>$afeet</c>, <c>$bcock</c>...
    /// </summary>
    private (string, object)[] PositionArgs(EntityUid a, EntityUid b)
    {
        var args = new List<(string, object)>(18) { ("a", Ident(a)), ("b", Ident(b)) };
        AddBodyArgs(args, "a", a);
        AddBodyArgs(args, "b", b);
        return args.ToArray();
    }

    /// <summary>
    ///     Arguments for activity lines: who it's about, the other one, and their bodies.
    /// </summary>
    private (string, object)[] ActivityArgs(EntityUid user, EntityUid target)
    {
        return PairArgs(user, target);
    }

    /// <summary>
    ///     <c>$user</c> and <c>$target</c> plus both bodies, as <c>$u...</c> and <c>$t...</c>
    ///     (see <see cref="AddBodyArgs"/>), then <paramref name="extra"/>.
    /// </summary>
    private (string, object)[] PairArgs(EntityUid user, EntityUid target, params (string, object)[] extra)
    {
        var args = new List<(string, object)>(18 + extra.Length) { ("user", Ident(user)), ("target", Ident(target)) };
        AddBodyArgs(args, "u", user);
        AddBodyArgs(args, "t", target);
        args.AddRange(extra);
        return args.ToArray();
    }

    /// <summary>
    ///     What narration can say about one character's body, each argument named <paramref name="prefix"/> plus:
    ///     <c>feet</c>, <c>hands</c>, <c>mouth</c> (their species' words: footpaws, paws, muzzle, beak...) and
    ///     <c>cock</c>, <c>balls</c>, <c>pussy</c>, <c>breasts</c>: their own genitals as their markings describe
    ///     them, now and then by size or feature ("thick knotted cock", "heavy breasts"). A character without one
    ///     gets the plain word, so only use those in lines whose keys already say the part is there.
    /// </summary>
    private void AddBodyArgs(List<(string, object)> args, string prefix, EntityUid uid)
    {
        args.Add(($"{prefix}feet", PartName(uid, FeetZone)));
        args.Add(($"{prefix}hands", PartName(uid, HandsZone)));
        args.Add(($"{prefix}mouth", PartName(uid, LipsZone)));
        args.Add(($"{prefix}cock", GenitalArg(uid, PenisZone)));
        args.Add(($"{prefix}balls", GenitalArg(uid, BallsZone)));
        args.Add(($"{prefix}pussy", GenitalArg(uid, VaginaZone)));
        args.Add(($"{prefix}breasts", GenitalArg(uid, BreastsZone)));
    }

    private string GenitalArg(EntityUid uid, ProtoId<IntimacyZonePrototype> zoneId)
    {
        if (!_proto.TryIndex(zoneId, out var zone))
            return zoneId.Id.ToLowerInvariant();

        // Never "soft" here: these names go into lines about it being used, where a flaccid word reads wrong.
        return GenitalName(zone, uid, skipTag: "soft") ?? (zone.Genital is { } part
            ? Loc.GetString($"intimacy-part-{Key(part)}-1")
            : Loc.GetString(zone.Name));
    }
}
