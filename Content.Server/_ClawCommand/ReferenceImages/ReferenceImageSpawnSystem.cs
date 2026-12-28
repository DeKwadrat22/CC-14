// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Threading.Tasks;
using Content.Server.Preferences.Managers;
using Content.Shared._ClawCommand.ReferenceImages;
using Content.Shared.DetailExaminable;
using Content.Shared.GameTicking;
using Content.Shared.Preferences;
using Robust.Shared.Network;

namespace Content.Server._ClawCommand.ReferenceImages;

/// <summary>
/// Claw Command - when a player spawns as one of their characters, puts that character's reference image
/// hashes on its <see cref="DetailExaminableComponent"/> so examining players can fetch them.
/// </summary>
public sealed partial class ReferenceImageSpawnSystem : EntitySystem
{
    [Dependency] private IServerPreferencesManager _prefs = default!;
    [Dependency] private ServerReferenceImageManager _images = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
    }

    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent ev)
    {
        if (FindSlot(ev.Player.UserId, ev.Profile) is not { } slot)
            return;

        _ = AttachAsync(ev.Mob, ev.Player.UserId, slot);
    }

    private int? FindSlot(NetUserId userId, HumanoidCharacterProfile profile)
    {
        if (!_prefs.TryGetCachedPreferences(userId, out var prefs))
            return null;

        foreach (var (slot, character) in prefs.Characters)
        {
            if (ReferenceEquals(character, profile))
                return slot;
        }

        foreach (var (slot, character) in prefs.Characters)
        {
            if (character.MemberwiseEquals(profile))
                return slot;
        }

        return null;
    }

    private async Task AttachAsync(EntityUid mob, NetUserId userId, int slot)
    {
        try
        {
            var hashes = await _images.GetHashesForSlot(userId, slot);
            if (hashes == null || TerminatingOrDeleted(mob))
                return;

            var detail = new List<string>();
            var nsfw = new List<string>();
            for (var i = 0; i < CharacterReferenceImages.SlotCount && i < hashes.Length; i++)
            {
                if (string.IsNullOrEmpty(hashes[i]))
                    continue;

                (CharacterReferenceImages.IsNsfwSlot(i) ? nsfw : detail).Add(hashes[i]);
            }

            if (detail.Count == 0 && nsfw.Count == 0)
                return;

            var comp = EnsureComp<DetailExaminableComponent>(mob);
            comp.DetailImages = detail;
            comp.NsfwImages = nsfw;
            Dirty(mob, comp);

            var ev = new ReferenceImagesAttachedEvent();
            RaiseLocalEvent(mob, ref ev);
        }
        catch (Exception e)
        {
            Log.Error($"Failed to attach reference images to {ToPrettyString(mob)}: {e}");
        }
    }
}

/// <summary>
/// Raised on a character after its reference images were put on its <see cref="DetailExaminableComponent"/>.
/// They arrive a moment after spawning, so anything that copies the details (like a station AI's hologram) refreshes.
/// </summary>
[ByRefEvent]
public readonly record struct ReferenceImagesAttachedEvent;
