// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Text;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared._ClawCommand.Paint;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Clothing: what covers each zone (worn items and underwear worn as a marking), what narration calls it ("black
///     leather boots", grouped into a few dozen kinds instead of a name per item), and how hands get past it to bare
///     skin: under a skirt, pushing panties aside, or not at all until it comes off.
/// </summary>
public sealed partial class IntimacySystem
{
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private MarkingManager _markingManager = default!;

    private static readonly ProtoId<TagPrototype> ShirtlessTag = "ShirtlessClothing";
    private static readonly ProtoId<TagPrototype> BottomlessTag = "BottomlessClothing";
    private static readonly ProtoId<TagPrototype> BottomAccessibleTag = "BottomAccessibleClothing";

    /// <summary>
    ///     The inventory slot whose garment kinds name underwear worn as a marking on each layer.
    /// </summary>
    private static readonly Dictionary<HumanoidVisualLayers, string> MarkingUnderwearSlots = new()
    {
        { HumanoidVisualLayers.UndergarmentTop, "undergarmentTop" },
        { HumanoidVisualLayers.UndergarmentBottom, "undergarmentBottom" },
    };

    /// <summary>
    ///     What narration makes of one piece of clothing.
    /// </summary>
    private sealed record GarmentInfo(
        string Phrase,
        IntimacyGarmentAccess Access,
        HashSet<IntimacyZoneRegion> AccessRegions,
        bool Sealed,
        HashSet<IntimacyZoneRegion> ExposedRegions,
        HashSet<string> ExposedZones);

    /// <summary>
    ///     One layer of clothing over a zone.
    /// </summary>
    private readonly record struct CoverLayer(string Phrase, IntimacyGarmentAccess Access, bool Sealed);

    private List<IntimacyGarmentPrototype>? _garments;
    private List<IntimacyClothingWordPrototype>? _clothingWords;

    private readonly Dictionary<(string Proto, string Slot, IntimacyZoneRegion? Region, Color? Paint), GarmentInfo> _garmentCache = new();

    private readonly Dictionary<EntityUid, (TimeSpan Expires, Dictionary<HumanoidVisualLayers, string> Phrases)>
        _markingUnderwearCache = new();

    private List<IntimacyGarmentPrototype> Garments =>
        _garments ??= _proto.EnumeratePrototypes<IntimacyGarmentPrototype>().OrderByDescending(g => g.Priority).ThenBy(g => g.ID).ToList();

    private List<IntimacyClothingWordPrototype> ClothingWords =>
        _clothingWords ??= _proto.EnumeratePrototypes<IntimacyClothingWordPrototype>().OrderBy(w => w.ID).ToList();

    private void ClearClothingCaches()
    {
        _garments = null;
        _clothingWords = null;
        _garmentCache.Clear();
        _markingUnderwearCache.Clear();
    }

    /// <summary>
    ///     Everything covering <paramref name="zone"/> on <paramref name="uid"/>, outermost first. Empty when bare.
    /// </summary>
    private List<CoverLayer> CoverLayers(IntimacyZonePrototype zone, EntityUid uid)
    {
        var layers = new List<CoverLayer>();

        if (zone.Mouth && !_ingestion.HasMouthAvailable(uid))
        {
            foreach (var slot in new[] { "mask", "head" })
            {
                if (_inventory.TryGetSlotEntity(uid, slot, out var item))
                {
                    layers.Add(new CoverLayer(Garment(item.Value, slot, zone.Region).Phrase, IntimacyGarmentAccess.None, false));
                    return layers;
                }
            }

            layers.Add(new CoverLayer(Loc.GetString("intimacy-covering-generic"), IntimacyGarmentAccess.None, false));
            return layers;
        }

        foreach (var slot in zone.CoveredBy)
        {
            if (!_inventory.TryGetSlotEntity(uid, slot, out var item))
                continue;

            var garment = Garment(item.Value, slot, zone.Region);
            if (garment.ExposedRegions.Contains(zone.Region) || garment.ExposedZones.Contains(zone.ID))
                continue;

            var access = garment.AccessRegions.Count == 0 || garment.AccessRegions.Contains(zone.Region)
                ? garment.Access
                : IntimacyGarmentAccess.None;

            // Clothing the wardrobe marks as reachable underneath (skirts, dresses) lets hands up under it.
            if (access == IntimacyGarmentAccess.None
                && zone.Region is IntimacyZoneRegion.Bottom or IntimacyZoneRegion.Legs
                && _tags.HasTag(item.Value, BottomAccessibleTag))
            {
                access = IntimacyGarmentAccess.Under;
            }

            layers.Add(new CoverLayer(garment.Phrase, access, garment.Sealed));
        }

        foreach (var markingLayer in zone.CoveredByMarkings)
        {
            if (MarkingUnderwear(uid).TryGetValue(markingLayer, out var phrase))
                layers.Add(new CoverLayer(phrase, IntimacyGarmentAccess.Aside, false));
        }

        return layers;
    }

    /// <summary>
    ///     The outermost thing covering a zone, as narration names it, or null when bare.
    /// </summary>
    private static string? Outermost(List<CoverLayer> layers)
    {
        return layers.Count > 0 ? layers[0].Phrase : null;
    }

    /// <summary>
    ///     Whether hands, a mouth, feet or a tail can feel anything of the zone at all.
    /// </summary>
    private static CoverLayer? SealedLayer(List<CoverLayer> layers)
    {
        foreach (var layer in layers)
        {
            if (layer.Sealed)
                return layer;
        }

        return null;
    }

    /// <summary>
    ///     The first layer that has to come off before bare skin can be reached, or null if every layer can be gone
    ///     under or pushed aside (or there is none).
    /// </summary>
    private static CoverLayer? BlockingLayer(List<CoverLayer> layers)
    {
        foreach (var layer in layers)
        {
            if (layer.Sealed || layer.Access == IntimacyGarmentAccess.None)
                return layer;
        }

        return null;
    }

    /// <summary>
    ///     How a touch on bare skin gets past the zone's clothing, as a clause (" under her skirt, pushing her panties
    ///     aside"), or empty when it's bare already.
    /// </summary>
    private string BareVia(List<CoverLayer> layers, EntityUid target, IntimacyZoneRegion region)
    {
        if (layers.Count == 0)
            return string.Empty;

        var who = Ident(target);
        var sb = new StringBuilder();
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            // Opened clothing reads by where: unzipped down the front above the waist, tugged down below it.
            var key = layer.Access switch
            {
                IntimacyGarmentAccess.Under => "intimacy-via-under",
                IntimacyGarmentAccess.Open when region is IntimacyZoneRegion.Top or IntimacyZoneRegion.Arms => "intimacy-via-open-top",
                IntimacyGarmentAccess.Open => "intimacy-via-open-bottom",
                _ => "intimacy-via-aside",
            };
            if (i > 0)
                key += "-then";

            sb.Append(Loc.GetString(key, ("target", who), ("clothing", layer.Phrase)));
        }

        return sb.ToString();
    }

    /// <summary>
    ///     Why a zone of <paramref name="uid"/> isn't bare enough, or null if it is (or can be reached under or past
    ///     its clothing).
    /// </summary>
    private string? NotBare(IntimacyZonePrototype zone, EntityUid uid, EntityUid viewer)
    {
        if (!ZonePresent(zone, uid))
            return null;

        if (BlockingLayer(CoverLayers(zone, uid)) is not { } layer)
            return null;

        return uid == viewer
            ? Loc.GetString("intimacy-blocked-bare-self", ("clothing", layer.Phrase), ("part", ZoneName(zone, uid)))
            : Loc.GetString("intimacy-blocked-bare-partner", ("target", Ident(uid)), ("clothing", layer.Phrase),
                ("part", ZoneName(zone, uid)));
    }

    /// <summary>
    ///     What narration makes of an item worn in <paramref name="slot"/>: its kind, colour and material, how hands
    ///     get past it, and the body it leaves bare. Cached per prototype.
    /// </summary>
    private GarmentInfo Garment(EntityUid item, string slot, IntimacyZoneRegion? region = null)
    {
        var meta = MetaData(item);
        var protoId = meta.EntityPrototype?.ID ?? string.Empty;
        Color? paint = TryComp<ColorPaintedComponent>(item, out var painted) ? painted.Color : null;

        var key = (protoId, slot, region, paint);
        if (_garmentCache.TryGetValue(key, out var cached))
            return cached;

        var words = Words(protoId, meta.EntityPrototype?.Name ?? meta.EntityName);
        var kind = MatchGarment(slot, region, words, tag => _tags.HasTag(item, tag));

        var exposedRegions = new HashSet<IntimacyZoneRegion>(kind?.Exposes ?? new List<IntimacyZoneRegion>());
        var exposedZones = new HashSet<string>((kind?.ExposesZones ?? new List<ProtoId<IntimacyZonePrototype>>()).Select(z => z.Id));

        // The wardrobe's own tags: clothing made to be worn shirtless or without a bottom leaves that part bare.
        if (_tags.HasTag(item, ShirtlessTag))
        {
            exposedRegions.Add(IntimacyZoneRegion.Top);
            exposedRegions.Add(IntimacyZoneRegion.Arms);
        }

        if (_tags.HasTag(item, BottomlessTag))
        {
            exposedRegions.Add(IntimacyZoneRegion.Bottom);
            exposedRegions.Add(IntimacyZoneRegion.Legs);
        }

        var name = kind != null ? Loc.GetString(kind.Name) : meta.EntityPrototype?.Name ?? meta.EntityName;
        var info = new GarmentInfo(
            Describe(name, words, paint),
            kind?.Access ?? IntimacyGarmentAccess.None,
            new HashSet<IntimacyZoneRegion>(kind?.AccessRegions ?? new List<IntimacyZoneRegion>()),
            kind?.Sealed ?? false,
            exposedRegions,
            exposedZones);

        _garmentCache[key] = info;
        return info;
    }

    /// <summary>
    ///     The highest priority garment kind for <paramref name="slot"/> that matches the item's words or tags.
    /// </summary>
    private IntimacyGarmentPrototype? MatchGarment(
        string slot,
        IntimacyZoneRegion? region,
        HashSet<string> words,
        Func<ProtoId<TagPrototype>, bool>? hasTag)
    {
        foreach (var kind in Garments)
        {
            if (kind.Slots.Count > 0 && !kind.Slots.Contains(slot))
                continue;

            if (region != null && kind.Regions.Count > 0 && !kind.Regions.Contains(region.Value))
                continue;

            // A slot default: no words or tags to match.
            if (kind.Keywords.Count == 0 && kind.Tags.Count == 0)
                return kind;

            if (hasTag != null && kind.Tags.Any(hasTag))
                return kind;

            foreach (var keyword in kind.Keywords)
            {
                if (keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(words.Contains))
                    return kind;
            }
        }

        return null;
    }

    /// <summary>
    ///     "black leather boots": the colour (painted, else named in the item) and material (named in the item) in
    ///     front of the kind's name.
    /// </summary>
    private string Describe(string kindName, HashSet<string> words, Color? paint)
    {
        IntimacyClothingWordPrototype? colour = null;
        IntimacyClothingWordPrototype? material = null;

        if (paint is { } shade)
            colour = NearestColour(shade);

        foreach (var word in ClothingWords)
        {
            if (word.Material ? material != null : colour != null)
                continue;

            if (word.Words.Any(words.Contains))
            {
                if (word.Material)
                    material = word;
                else
                    colour = word;
            }
        }

        var parts = new List<string>(3);
        if (colour != null)
            parts.Add(Loc.GetString(colour.Name));

        // Don't say "leather leather jacket" when the kind already names it.
        if (material != null)
        {
            var materialName = Loc.GetString(material.Name);
            if (!kindName.Contains(materialName, StringComparison.OrdinalIgnoreCase))
                parts.Add(materialName);
        }

        parts.Add(kindName);
        return string.Join(' ', parts);
    }

    /// <summary>
    ///     The named colour closest to a painted shade (white is the unpainted default, so it says nothing).
    /// </summary>
    private IntimacyClothingWordPrototype? NearestColour(Color shade)
    {
        if (shade.R > 0.97f && shade.G > 0.97f && shade.B > 0.97f)
            return null;

        IntimacyClothingWordPrototype? best = null;
        var bestDistance = float.MaxValue;
        foreach (var word in ClothingWords)
        {
            if (word.Material || word.Shade is not { } reference)
                continue;

            var dr = shade.R - reference.R;
            var dg = shade.G - reference.G;
            var db = shade.B - reference.B;
            // Weighted towards how the eye sees it: green differences stand out most.
            var distance = 0.3f * dr * dr + 0.59f * dg * dg + 0.11f * db * db;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = word;
            }
        }

        return best;
    }

    /// <summary>
    ///     Underwear <paramref name="uid"/> wears as a marking, by layer, as narration names it ("pink panties").
    ///     Cached briefly.
    /// </summary>
    private Dictionary<HumanoidVisualLayers, string> MarkingUnderwear(EntityUid uid)
    {
        var now = _timing.CurTime;
        if (_markingUnderwearCache.TryGetValue(uid, out var cached) && cached.Expires > now)
            return cached.Phrases;

        var phrases = new Dictionary<HumanoidVisualLayers, string>();
        var filter = new HashSet<HumanoidVisualLayers>(MarkingUnderwearSlots.Keys);
        if (TryGetMarkings(uid, filter, true, out var applied))
        {
            foreach (var perOrgan in applied.Values)
            {
                foreach (var (layer, markings) in perOrgan)
                {
                    if (phrases.ContainsKey(layer)
                        || markings.Count == 0
                        || !MarkingUnderwearSlots.TryGetValue(layer, out var slot))
                    {
                        continue;
                    }

                    var marking = markings[0];
                    var id = marking.MarkingId.Id;
                    var name = Loc.TryGetString($"marking-{id}", out var localized) ? localized : id;
                    var words = Words(id, name);
                    var kind = MatchGarment(slot, null, words, null);
                    var kindName = kind != null ? Loc.GetString(kind.Name) : name;
                    Color? colour = marking.MarkingColors.Count > 0 ? marking.MarkingColors[0] : null;
                    phrases[layer] = Describe(kindName, words, colour);
                }
            }
        }

        _markingUnderwearCache[uid] = (now + LayerCacheLifetime, phrases);
        if (_markingUnderwearCache.Count > 256)
        {
            foreach (var (key, value) in _markingUnderwearCache.ToArray())
            {
                if (value.Expires <= now)
                    _markingUnderwearCache.Remove(key);
            }
        }

        return phrases;
    }

    /// <summary>
    ///     The lower case words of a prototype ID ("ClothingShoesBootsJackRed": clothing, shoes, boots, jack, red) and
    ///     of a name.
    /// </summary>
    private static HashSet<string> Words(string id, string? name)
    {
        var words = new HashSet<string>();
        var current = new StringBuilder();

        void Flush()
        {
            if (current.Length > 0)
                words.Add(current.ToString().ToLowerInvariant());

            current.Clear();
        }

        for (var i = 0; i < id.Length; i++)
        {
            var c = id[i];
            if (!char.IsLetter(c))
            {
                Flush();
                continue;
            }

            // A new word starts at an upper case letter after a lower case one ("BootsJack"), or at the last capital
            // of a run followed by lower case ("HUDSecurity" -> HUD, Security).
            if (char.IsUpper(c) && current.Length > 0
                && (char.IsLower(id[i - 1]) || i + 1 < id.Length && char.IsLower(id[i + 1])))
            {
                Flush();
            }

            current.Append(c);
        }

        Flush();

        if (name != null)
        {
            foreach (var word in name.Split(new[] { ' ', '-', '\'', '(', ')', ',', '.', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                words.Add(word.ToLowerInvariant());
            }
        }

        return words;
    }
}
