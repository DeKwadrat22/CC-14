// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Genitals: which ones a character's markings give them (<see cref="IntimacyGenitalPrototype"/>), and what
///     narration calls them. Size and shape come from the marking ("heavy breasts", "a knotted cock") and pick lines
///     written for them ("intimacy-act-[action]-[zone]-[feature]-N").
/// </summary>
public sealed partial class IntimacySystem
{
    /// <summary>
    ///     Claw Command - the markings on <paramref name="uid"/>'s body (as <see cref="SharedVisualBodySystem.TryGatherMarkingsData"/>
    ///     gives them), or for a station AI's character hologram the ones its character has. <paramref name="visibleOnly"/>
    ///     leaves out what the hologram isn't showing right now: what's worn, not what's there.
    /// </summary>
    private bool TryGetMarkings(EntityUid uid,
        HashSet<HumanoidVisualLayers>? filter,
        bool visibleOnly,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Dictionary<ProtoId<OrganCategoryPrototype>, Dictionary<HumanoidVisualLayers, List<Marking>>>? applied)
    {
        if (_hologram.TryGetHologramMarkings(uid, filter, visibleOnly, out applied))
            return true;

        return _visualBody.TryGatherMarkingsData(uid, filter, out _, out _, out applied);
    }

    private static readonly HashSet<HumanoidVisualLayers> GenitalLayers = new()
    {
        HumanoidVisualLayers.Genital,
        HumanoidVisualLayers.Penis,
        HumanoidVisualLayers.Breasts,
    };

    // How often a genital is named by its size or a feature rather than plainly, and how often an action or activity
    // goes for a line written for one of its features when there is one.
    private const float GenitalNameDetailChance = 0.6f;
    private const float GenitalActionLineChance = 0.55f;
    private const float GenitalActivityLineChance = 0.45f;

    private Dictionary<string, IntimacyGenitalPrototype>? _genitalsByMarking;

    /// <summary>
    ///     What a character with neither a cock nor a pussy among their markings is treated as having, so every
    ///     character has the usual zones, activities and finishes.
    /// </summary>
    private static readonly ProtoId<IntimacyGenitalPrototype> AssumedGenital = "VaginaHuman";

    private readonly Dictionary<EntityUid, (TimeSpan Expires, Dictionary<IntimacyGenitalPart, IntimacyGenitalPrototype> Parts)>
        _genitalCache = new();

    private Dictionary<string, IntimacyGenitalPrototype> GenitalsByMarking
    {
        get
        {
            if (_genitalsByMarking != null)
                return _genitalsByMarking;

            _genitalsByMarking = new Dictionary<string, IntimacyGenitalPrototype>();
            foreach (var genital in _proto.EnumeratePrototypes<IntimacyGenitalPrototype>().OrderBy(g => g.ID))
            {
                foreach (var marking in genital.Markings)
                {
                    if (!_genitalsByMarking.TryAdd(marking, genital))
                        Log.Warning($"Marking {marking} is in more than one intimacyGenital; using {_genitalsByMarking[marking].ID}.");
                }
            }

            return _genitalsByMarking;
        }
    }

    /// <summary>
    ///     The genitals <paramref name="uid"/>'s markings give them, one per part. A character with no cock or pussy
    ///     marking at all is taken to have a human pussy (<see cref="AssumedGenital"/>). Cached briefly: gathering
    ///     markings isn't cheap and panels refresh several times a second.
    /// </summary>
    public IReadOnlyDictionary<IntimacyGenitalPart, IntimacyGenitalPrototype> GenitalsOf(EntityUid uid)
    {
        var now = _timing.CurTime;
        if (_genitalCache.TryGetValue(uid, out var cached) && cached.Expires > now)
            return cached.Parts;

        var parts = new Dictionary<IntimacyGenitalPart, IntimacyGenitalPrototype>();
        if (TryGetMarkings(uid, GenitalLayers, false, out var applied))
        {
            var catalog = GenitalsByMarking;
            foreach (var perOrgan in applied.Values)
            {
                foreach (var markings in perOrgan.Values)
                {
                    foreach (var marking in markings)
                    {
                        if (catalog.TryGetValue(marking.MarkingId, out var genital))
                            parts.TryAdd(genital.Part, genital);
                    }
                }
            }
        }

        if (!parts.ContainsKey(IntimacyGenitalPart.Penis)
            && !parts.ContainsKey(IntimacyGenitalPart.Vagina)
            && HasComp<HumanoidProfileComponent>(uid)
            && _proto.TryIndex(AssumedGenital, out var assumed))
        {
            parts[assumed.Part] = assumed;
        }

        _genitalCache[uid] = (now + LayerCacheLifetime, parts);
        if (_genitalCache.Count > 256)
        {
            foreach (var (key, value) in _genitalCache.ToArray())
            {
                if (value.Expires <= now)
                    _genitalCache.Remove(key);
            }
        }

        return parts;
    }

    public bool HasGenital(EntityUid uid, IntimacyGenitalPart part)
    {
        return GenitalsOf(uid).ContainsKey(part);
    }

    private bool HasAllGenitals(EntityUid uid, List<IntimacyGenitalPart> parts)
    {
        if (parts.Count == 0)
            return true;

        var genitals = GenitalsOf(uid);
        return parts.All(genitals.ContainsKey);
    }

    /// <summary>
    ///     The features narration can dwell on for one of <paramref name="uid"/>'s genitals ("knot", "big"...).
    /// </summary>
    private IReadOnlyList<string> GenitalTags(EntityUid uid, IntimacyGenitalPart part)
    {
        return GenitalsOf(uid).TryGetValue(part, out var genital) ? genital.Tags : Array.Empty<string>();
    }

    /// <summary>
    ///     What narration calls a genital zone on <paramref name="uid"/>: now and then by a feature or its size
    ///     ("intimacy-part-penis-knot-N", "intimacy-part-breasts-huge-N"), otherwise plainly ("intimacy-part-penis-N").
    ///     Null for zones that aren't genitals, or that this character's markings don't describe.
    /// </summary>
    private string? GenitalName(IntimacyZonePrototype zone, EntityUid uid, string? skipTag = null)
    {
        if (zone.Genital is not { } part || !GenitalsOf(uid).TryGetValue(part, out var genital))
            return null;

        var partKey = $"intimacy-part-{Key(part)}";
        var keys = new List<string>(genital.Tags.Count + 1);
        if (_random.Prob(GenitalNameDetailChance))
        {
            foreach (var tag in genital.Tags)
            {
                if (tag != skipTag)
                    keys.Add($"{partKey}-{tag}");
            }

            _random.Shuffle(keys);
        }

        keys.Add(partKey);
        return PickLine(keys);
    }

    /// <summary>
    ///     A zone's name for narration: its genital description when it is one, else its plain or species name.
    /// </summary>
    private string NarrationName(IntimacyZonePrototype zone, EntityUid uid)
    {
        return GenitalName(zone, uid) ?? ZoneName(zone, uid);
    }

    /// <summary>
    ///     The <see cref="IntimacyAnatomyLines"/> of an activity that fit these two bodies, if any.
    /// </summary>
    private IntimacyAnatomyLines? AnatomyLinesFor(IntimacyActivityPrototype activity, EntityUid lead, EntityUid partner)
    {
        foreach (var lines in activity.AnatomyLines)
        {
            if (HasAllGenitals(lead, lines.Lead) && HasAllGenitals(partner, lines.Partner))
                return lines;
        }

        return null;
    }

    /// <summary>
    ///     The anatomy lines of a running activity: the version the two picked, else the first that fits.
    /// </summary>
    private IntimacyAnatomyLines? AnatomyFor(Session session, RunningActivity running)
    {
        if (!_proto.TryIndex(running.Id, out var activity))
            return null;

        var partner = session.Other(running.Lead);
        if (running.Variant is { } variant)
        {
            foreach (var lines in activity.AnatomyLines)
            {
                if (lines.Key == variant && HasAllGenitals(running.Lead, lines.Lead) && HasAllGenitals(partner, lines.Partner))
                    return lines;
            }
        }

        return AnatomyLinesFor(activity, running.Lead, partner);
    }

    /// <summary>
    ///     The versions of <paramref name="activity"/> these two bodies could mean, when there's more than one:
    ///     oral on someone with both a cock and a pussy is two different things. Versions that only say less than
    ///     another fitting one (a plain "penis" next to "vaginal") are left out. Empty when there's no choice to make.
    /// </summary>
    private List<IntimacyAnatomyLines> ActivityVariants(IntimacyActivityPrototype activity, EntityUid lead, EntityUid partner)
    {
        var fitting = new List<IntimacyAnatomyLines>();
        foreach (var lines in activity.AnatomyLines)
        {
            if (HasAllGenitals(lead, lines.Lead) && HasAllGenitals(partner, lines.Partner))
                fitting.Add(lines);
        }

        fitting.RemoveAll(lines => fitting.Any(other => other != lines && SaysMore(other, lines)));
        if (fitting.Count < 2)
            fitting.Clear();

        return fitting;
    }

    /// <summary>
    ///     <paramref name="more"/> asks for everything <paramref name="less"/> does and something on top.
    /// </summary>
    private static bool SaysMore(IntimacyAnatomyLines more, IntimacyAnatomyLines less)
    {
        return less.Lead.All(more.Lead.Contains)
               && less.Partner.All(more.Partner.Contains)
               && more.Lead.Count + more.Partner.Count > less.Lead.Count + less.Partner.Count;
    }

    /// <summary>
    ///     How a version is named next to the activity: "intimacy-variant-[activity]-[key]", else
    ///     "intimacy-variant-[key]".
    /// </summary>
    private string VariantName(IntimacyActivityPrototype activity, string key)
    {
        var specific = $"intimacy-variant-{Key(activity.ID)}-{key}";
        return Loc.GetString(_loc.HasString(specific) ? specific : $"intimacy-variant-{key}");
    }

    /// <summary>
    ///     Feature keys ("intimacy-activity-oral-penis-knot") for the genitals an anatomy line set is about, in random
    ///     order: the lead's listed parts and the partner's.
    /// </summary>
    private List<string> AnatomyFeatureKeys(string prefix, IntimacyAnatomyLines lines, EntityUid lead, EntityUid partner)
    {
        var keys = new List<string>();
        foreach (var part in lines.Lead)
        {
            foreach (var tag in GenitalTags(lead, part))
                keys.Add($"{prefix}-{tag}");
        }

        foreach (var part in lines.Partner)
        {
            foreach (var tag in GenitalTags(partner, part))
                keys.Add($"{prefix}-{tag}");
        }

        _random.Shuffle(keys);
        return keys;
    }
}
