// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.EntityEffects;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     The public face of the intimacy system for other systems, plus the shared helpers for moods and effects.
///     Hooks go the other way, through the events in <c>IntimacyEvents.cs</c>; see the README next to the shared
///     code for how the pieces fit together.
/// </summary>
public sealed partial class IntimacySystem
{
    [Dependency] private SharedEntityEffectsSystem _effects = default!;

    private List<IntimacyMoodPrototype>? _moods;

    private List<IntimacyMoodPrototype> Moods =>
        _moods ??= _proto.EnumeratePrototypes<IntimacyMoodPrototype>().OrderBy(m => m.Order).ThenBy(m => m.ID).ToList();

    #region Public API

    /// <summary>
    ///     Whether <paramref name="uid"/> shares a session right now, and with whom. In a group: the partner they do
    ///     something with right now, else the first; see <see cref="GetPartners"/> for all of them.
    /// </summary>
    public bool TryGetPartner(EntityUid uid, [NotNullWhen(true)] out EntityUid? partner)
    {
        partner = null;
        if (MainSession(uid) is not { } session)
            return false;

        partner = session.Other(uid);
        return true;
    }

    /// <summary>
    ///     Everyone <paramref name="uid"/> shares a session with (up to three, in a group).
    /// </summary>
    public List<EntityUid> GetPartners(EntityUid uid)
    {
        var partners = new List<EntityUid>(MaxGroupSize - 1);
        foreach (var session in SessionsOf(uid))
        {
            if (!session.Ended)
                partners.Add(session.Other(uid));
        }

        return partners;
    }

    /// <summary>
    ///     The group arrangement <paramref name="uid"/> has a place in, and which place.
    /// </summary>
    public bool TryGetArrangement(EntityUid uid, out ProtoId<IntimacyArrangementPrototype> arrangement, out string slot)
    {
        arrangement = default;
        slot = string.Empty;
        if (!_groupOf.TryGetValue(uid, out var group) || group.Arrangement is not { } current)
            return false;

        foreach (var (place, who) in current.Cast)
        {
            if (who != uid)
                continue;

            arrangement = current.Id;
            slot = place;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     The position <paramref name="uid"/>'s session is in, and which side of it they have.
    /// </summary>
    public bool TryGetPosition(EntityUid uid, out ProtoId<IntimacyPositionPrototype> position, out IntimacyRoleSlot role)
    {
        position = default;
        role = default;
        if (MainSession(uid) is not { } session)
            return false;

        position = session.Position;
        role = session.RoleOf(uid);
        return true;
    }

    /// <summary>
    ///     The activity running in <paramref name="uid"/>'s session, if any.
    /// </summary>
    public bool TryGetActivity(EntityUid uid, out ProtoId<IntimacyActivityPrototype> activity, out IntimacyPace pace, out bool leading)
    {
        activity = default;
        pace = default;
        leading = false;
        if (MainSession(uid) is not { Activity: { } running })
            return false;

        activity = running.Id;
        pace = running.Pace;
        leading = running.Lead == uid;
        return true;
    }

    public IntimacyStance GetStance(EntityUid uid)
    {
        return TryComp<IntimacyParticipantComponent>(uid, out var participant) ? participant.Stance : IntimacyStance.None;
    }

    public ProtoId<IntimacyMoodPrototype> GetMood(EntityUid uid)
    {
        return MoodOf(uid).ID;
    }

    /// <summary>
    ///     Sets a character's mood from code (a reagent, a trait...). Silent: no narration line.
    /// </summary>
    public void SetMood(EntityUid uid, ProtoId<IntimacyMoodPrototype> mood)
    {
        if (!_proto.HasIndex(mood))
            return;

        EnsureComp<IntimacyParticipantComponent>(uid).Mood = mood;
        RefreshGroupOf(uid);
    }

    /// <summary>
    ///     Ends all of <paramref name="uid"/>'s sessions and closes the panels on both sides, e.g. when something pulls
    ///     them away. The rest of a group carries on without them.
    /// </summary>
    public void StopIntimacy(EntityUid uid)
    {
        // Claw Command - a station AI's sessions belong to its hologram.
        uid = Body(uid);

        foreach (var session in SessionsOf(uid).ToArray())
        {
            var partner = session.Other(uid);
            EndSession(session, null);
            if (!TerminatingOrDeleted(uid))
                _ui.CloseUi(uid, IntimacyUiKey.Key, Player(partner));
        }

        if (_openOn.TryGetValue(uid, out var targets))
        {
            foreach (var target in targets.ToArray())
            {
                if (!TerminatingOrDeleted(target))
                    _ui.CloseUi(target, IntimacyUiKey.Key, Player(uid));
            }
        }
    }

    /// <summary>
    ///     Claw Command - whether <paramref name="uid"/> is using the panel at all: has it open on someone, has someone
    ///     with it open on them, or shares a moment. A station AI's hologram counts this as being in use, so its holopad
    ///     doesn't hang up on it.
    /// </summary>
    public bool IsInvolved(EntityUid uid)
    {
        if (_openOn.ContainsKey(uid) || SessionsOf(uid).Count > 0)
            return true;

        foreach (var targets in _openOn.Values)
        {
            if (targets.Contains(uid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Adds a narration line to <paramref name="uid"/>'s session (subtle chat, both panel logs, admin log).
    ///     Does nothing outside a session.
    /// </summary>
    public bool TryNarrate(EntityUid uid, string text)
    {
        if (MainSession(uid) is not { } session)
            return false;

        Narrate(session, uid, text);
        return true;
    }

    #endregion

    private IntimacyMoodPrototype DefaultMood()
    {
        foreach (var mood in Moods)
        {
            if (mood.Default)
                return mood;
        }

        return Moods[0];
    }

    private IntimacyMoodPrototype? AfterClimaxMood()
    {
        foreach (var mood in Moods)
        {
            if (mood.AfterClimax)
                return mood;
        }

        return null;
    }

    /// <summary>
    ///     A random key, weighted by its value. Null when there's nothing to pick.
    /// </summary>
    private T? PickWeighted<T>(Dictionary<T, float> weights) where T : struct
    {
        var total = 0f;
        foreach (var weight in weights.Values)
            total += MathF.Max(0f, weight);

        if (total <= 0f)
            return null;

        var roll = _random.NextFloat() * total;
        foreach (var (key, weight) in weights)
        {
            roll -= MathF.Max(0f, weight);
            if (roll <= 0f)
                return key;
        }

        return weights.Keys.Last();
    }

    /// <summary>
    ///     Applies data-defined effects: <see cref="IntimacyEffects.User"/> to <paramref name="user"/>,
    ///     <see cref="IntimacyEffects.Target"/> to <paramref name="target"/>.
    /// </summary>
    private void ApplyEffects(IntimacyEffects? effects, EntityUid user, EntityUid target)
    {
        if (effects == null)
            return;

        if (effects.User.Length > 0 && !TerminatingOrDeleted(user))
            _effects.ApplyEffects(user, effects.User, 1f, user);

        if (effects.Target.Length > 0 && !TerminatingOrDeleted(target))
            _effects.ApplyEffects(target, effects.Target, 1f, user);
    }

    /// <summary>
    ///     Points out mistakes in the intimacy prototypes that the YAML linter can't see: missing defaults and
    ///     narration that has no text at all (it would fall back to a generic line).
    /// </summary>
    private void ValidatePrototypes()
    {
        if (Positions.Count(p => p.Default) != 1)
            Log.Error($"Exactly one intimacyPosition needs 'default: true' (found {Positions.Count(p => p.Default)}).");

        if (Moods.Count(m => m.Default) != 1)
            Log.Error($"Exactly one intimacyMood needs 'default: true' (found {Moods.Count(m => m.Default)}).");

        if (Moods.Count(m => m.AfterClimax) > 1)
            Log.Error("At most one intimacyMood can have 'afterClimax: true'.");

        foreach (var action in Actions)
        {
            var a = Key(action.ID);
            if (!HasLines($"intimacy-act-{a}")
                && !Enum.GetValues<IntimacyFirmness>().Any(f => HasLines($"intimacy-act-{a}-{Key(f)}")))
            {
                Log.Warning($"intimacyAction {action.ID} has no narration (intimacy-act-{a}-gentle-1 or intimacy-act-{a}-1).");
            }
        }

        foreach (var position in Positions)
        {
            // Group arrangements narrate the positions they use themselves.
            if (!position.GroupOnly && !HasLines($"intimacy-pos-{Key(position.ID)}"))
                Log.Warning($"intimacyPosition {position.ID} has no narration (intimacy-pos-{Key(position.ID)}-1).");

            foreach (var slot in new[] { IntimacyRoleSlot.A, IntimacyRoleSlot.B })
            {
                foreach (var requirement in position.GetRole(slot).Size)
                {
                    if (requirement.AtLeast == null && requirement.AtMost == null
                        || requirement.AtLeast is { } least && requirement.AtMost is { } most && least > most
                        || requirement.AtLeast <= 0f || requirement.AtMost <= 0f)
                    {
                        Log.Error($"intimacyPosition {position.ID} side {slot}: size requirement on {requirement.Axis} can never be met as written.");
                    }
                }
            }
        }

        foreach (var activity in _proto.EnumeratePrototypes<IntimacyActivityPrototype>())
        {
            var id = Key(activity.ID);
            if (!HasLines($"intimacy-activity-{id}") && !activity.Paces.Any(p => HasLines($"intimacy-activity-{id}-{Key(p)}")))
                Log.Warning($"intimacyActivity {activity.ID} has no narration (intimacy-activity-{id}-slow-1 or intimacy-activity-{id}-1).");

            foreach (var lines in activity.AnatomyLines)
            {
                var anatomyId = $"{id}-{lines.Key}";
                if (!HasLines($"intimacy-activity-{anatomyId}") && !activity.Paces.Any(p => HasLines($"intimacy-activity-{anatomyId}-{Key(p)}")))
                    Log.Warning($"intimacyActivity {activity.ID} anatomy lines '{lines.Key}' have no narration (intimacy-activity-{anatomyId}-slow-1).");
            }
        }

        ValidateGroupPrototypes();

        // Every genital a zone stands for needs a plain name in narration.
        foreach (var zone in Zones)
        {
            if (zone.Genital is { } part && !HasLines($"intimacy-part-{Key(part)}"))
                Log.Warning($"intimacyZone {zone.ID} is a {part}, but there is no intimacy-part-{Key(part)}-1.");
        }
    }
}
