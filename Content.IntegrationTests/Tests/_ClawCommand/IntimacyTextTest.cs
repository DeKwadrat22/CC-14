using System;
using System.Collections.Generic;
using System.Linq;
using Content.Shared._ClawCommand.Intimacy;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ClawCommand;

/// <summary>
///     Claw Command - every intimacy prototype has the text the panel shows for it, and the framework's
///     one-of-a-kind flags (default position, default mood) are set exactly once. Cheap, so extending the
///     intimacy panel with new data can't quietly ship blank buttons.
/// </summary>
[TestFixture]
public sealed class IntimacyTextTest
{
    [Test]
    public async Task EveryIntimacyPrototypeHasText()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var loc = server.ResolveDependency<ILocalizationManager>();

        await server.WaitAssertion(() =>
        {
            var missing = new List<string>();

            void Check(string owner, string key)
            {
                if (!loc.HasString(key))
                    missing.Add($"{owner}: {key}");
            }

            foreach (var zone in proto.EnumeratePrototypes<IntimacyZonePrototype>())
            {
                Check(zone.ID, zone.Name);
                foreach (var variant in zone.NameVariants)
                    Check(zone.ID, variant.Name);
            }

            foreach (var action in proto.EnumeratePrototypes<IntimacyActionPrototype>())
                Check(action.ID, action.Name);

            foreach (var position in proto.EnumeratePrototypes<IntimacyPositionPrototype>())
            {
                Check(position.ID, position.Name);
                Check(position.ID, position.Description);
                Check(position.ID, position.Category);
                foreach (var role in new[] { position.A, position.B })
                {
                    if (role == null)
                        continue;

                    Check(position.ID, role.Name);

                    // The reasons a size-locked side shows on hover.
                    foreach (var requirement in role.Size)
                    {
                        if (requirement.Reason is { } reason)
                            Check(position.ID, reason);

                        if (requirement.PartnerReason is { } partnerReason)
                            Check(position.ID, partnerReason);
                    }
                }
            }

            foreach (var anatomy in proto.EnumeratePrototypes<IntimacyAnatomyPrototype>())
            {
                foreach (var name in anatomy.Names.Values)
                    Check(anatomy.ID, name);
            }

            foreach (var activity in proto.EnumeratePrototypes<IntimacyActivityPrototype>())
            {
                Check(activity.ID, activity.Name);
                Check(activity.ID, activity.Description);

                // Versions where a cock goes inside need lines for every depth it can be at.
                foreach (var lines in activity.AnatomyLines)
                {
                    if (lines.Penetrator == null)
                        continue;

                    foreach (var depth in Enum.GetValues<IntimacyDepth>())
                    {
                        if (depth == IntimacyDepth.Knot && lines.Into == IntimacyPenetration.Mouth)
                            continue;

                        // The knot depth is "tied" in running lines ("-knot-" means a knotted cock at any depth).
                        var word = depth == IntimacyDepth.Knot ? "tied" : depth.ToString().ToLowerInvariant();
                        Check(activity.ID, $"intimacy-activity-{activity.ID.ToLowerInvariant()}-{lines.Key}-{word}-1");
                    }
                }
            }

            // The depth meter's names, and the generic lines for changing depth.
            foreach (var depth in Enum.GetValues<IntimacyDepth>())
            {
                var key = depth.ToString().ToLowerInvariant();
                Check("depth", $"intimacy-depth-name-{key}");
                foreach (var role in new[] { "giving", "taking" })
                {
                    Check("depth", $"intimacy-depth-body-{key}-{role}-1");
                    if (depth != IntimacyDepth.Knot)
                        Check("depth", $"intimacy-depth-mouth-{key}-{role}-1");
                }
            }

            foreach (var mood in proto.EnumeratePrototypes<IntimacyMoodPrototype>())
            {
                Check(mood.ID, mood.Name);
                Check(mood.ID, mood.Description);
            }

            foreach (var voice in proto.EnumeratePrototypes<IntimacyVoicePrototype>())
                Check(voice.ID, voice.Name);

            // Clothing kinds and the colours and materials in front of them.
            foreach (var garment in proto.EnumeratePrototypes<IntimacyGarmentPrototype>())
                Check(garment.ID, garment.Name);

            foreach (var word in proto.EnumeratePrototypes<IntimacyClothingWordPrototype>())
                Check(word.ID, word.Name);

            // Every genital needs a plain name in narration, and one per feature it has.
            foreach (var genital in proto.EnumeratePrototypes<IntimacyGenitalPrototype>())
            {
                var part = genital.Part.ToString().ToLowerInvariant();
                Check(genital.ID, $"intimacy-part-{part}-1");
                foreach (var tag in genital.Tags)
                    Check(genital.ID, $"intimacy-part-{part}-{tag}-1");
            }

            // Groups: arrangements, their places and what they do together, each with its own narration.
            foreach (var arrangement in proto.EnumeratePrototypes<IntimacyArrangementPrototype>())
            {
                Check(arrangement.ID, arrangement.Name);
                Check(arrangement.ID, arrangement.Description);
                Check(arrangement.ID, $"intimacy-arr-{arrangement.ID.ToLowerInvariant()}-1");
                foreach (var slot in arrangement.Slots)
                    Check(arrangement.ID, slot.Name);
            }

            foreach (var activity in proto.EnumeratePrototypes<IntimacyGroupActivityPrototype>())
            {
                Check(activity.ID, activity.Name);
                Check(activity.ID, activity.Description);
                var id = activity.ID.ToLowerInvariant();
                Check(activity.ID, $"intimacy-gact-{id}-start-1");
                foreach (var pace in activity.Paces)
                    Check(activity.ID, $"intimacy-gact-{id}-{pace.ToString().ToLowerInvariant()}-1");
            }

            // Ways to finish: a button and a line each.
            foreach (var finish in proto.EnumeratePrototypes<IntimacyFinishPrototype>())
            {
                Check(finish.ID, finish.Name);
                if (finish.Description is { } description)
                    Check(finish.ID, description);

                Check(finish.ID, $"intimacy-finish-{finish.ID.ToLowerInvariant()}-1");
            }

            Assert.That(missing, Is.Empty, "Intimacy prototypes with missing locale strings:\n" + string.Join("\n", missing));

            Assert.That(proto.EnumeratePrototypes<IntimacyPositionPrototype>().Count(p => p.Default), Is.EqualTo(1),
                "exactly one intimacyPosition needs default: true");
            Assert.That(proto.EnumeratePrototypes<IntimacyMoodPrototype>().Count(m => m.Default), Is.EqualTo(1),
                "exactly one intimacyMood needs default: true");
            Assert.That(proto.EnumeratePrototypes<IntimacyMoodPrototype>().Count(m => m.AfterClimax), Is.LessThanOrEqualTo(1),
                "at most one intimacyMood can have afterClimax: true");
        });

        await pair.CleanReturnAsync();
    }
}
