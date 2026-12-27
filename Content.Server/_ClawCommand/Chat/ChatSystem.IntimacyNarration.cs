// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Chat;
using Content.Shared.Ghost.Components;
using Robust.Shared.Utility;

namespace Content.Server.Chat.Systems;

public sealed partial class ChatSystem
{
    /// <summary>
    ///     Claw Command - sends a finished narration line (from the intimacy panel) on the subtle channel to living
    ///     players who can see <paramref name="source"/>, with line of sight: as far as an emote reaches
    ///     (<see cref="VoiceRange"/>) when <paramref name="far"/>, else only right beside them like a subtle message
    ///     (<see cref="WhisperClearRange"/>). Each player picks which for the lines they cause. Ghosts (observers and
    ///     admin ghosts alike) always get it when they're right beside them (<see cref="WhisperClearRange"/>,
    ///     whatever the setting and whether or not walls are in the way), never from further away. It isn't recorded
    ///     for replays; the admin log keeps the record.
    ///     Unlike a subtle message it isn't prefixed with a name, because the line already names everyone in it.
    /// </summary>
    public void SendIntimacyNarration(EntityUid source, string message, bool far = true)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        var wrappedMessage = Loc.GetString("intimacy-narration-wrap", ("message", FormattedMessage.EscapeText(message)));

        var range = far ? VoiceRange : WhisperClearRange;
        foreach (var (session, data) in GetRecipients(source, range))
        {
            if (session.AttachedEntity is not { Valid: true } listener)
                continue;

            // Ghosts (observers, admin ghosts) read it only right beside them, always, walls or not.
            if (data.Observer || HasComp<GhostComponent>(listener))
            {
                if (data.Range >= 0 && data.Range <= WhisperClearRange)
                    _chatManager.ChatMessageToOne(ChatChannel.Subtle, message, wrappedMessage, source, false, session.Channel);

                continue;
            }

            // Someone watching through another entity sees from there: a station AI through its eye, standing in for its
            // hologram while it projects itself at a holopad.
            var viewer = TryComp<EyeComponent>(listener, out var eye) && eye.Target is { } watched && Exists(watched)
                ? watched
                : listener;

            if (data.Range <= range && _examineSystem.InRangeUnOccluded(source, viewer, range))
                _chatManager.ChatMessageToOne(ChatChannel.Subtle, message, wrappedMessage, source, false, session.Channel);
        }
    }
}
