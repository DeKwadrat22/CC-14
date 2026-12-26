// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._ClawCommand.CCVar;
using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.Database;
using Content.Shared.Humanoid;
using Content.Shared.Popups;
using Content.Shared.Speech.Components;
using Robust.Shared.Audio;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Touches, voices, reactions, stance and mood, turning the partner around and climaxing.
/// </summary>
public sealed partial class IntimacySystem
{
    private static readonly TimeSpan ActionCooldown = TimeSpan.FromSeconds(1.2);
    private static readonly TimeSpan VoiceCooldown = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReactionVoiceCooldown = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan StatusCooldown = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan TurnCooldown = TimeSpan.FromSeconds(1.5);

    private static readonly ProtoId<IntimacyVoicePrototype> MoanVoice = "Moan";

    // Heard about as far as the narration is read (emote range): voices all the way, softer sounds a little less.
    private static readonly AudioParams VoiceParams = AudioParams.Default.WithVolume(-3f).WithMaxDistance(10f).WithVariation(0.05f);
    private static readonly AudioParams ActionSoundParams = AudioParams.Default.WithVolume(-5f).WithMaxDistance(8f).WithVariation(0.08f);

    private void OnAct(EntityUid target, IntimacyPanelComponent comp, IntimacyActMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session)
            || !Enum.IsDefined(msg.Firmness)
            || !Enum.IsDefined(msg.Intent)
            || !_proto.TryIndex(msg.Zone, out var zone)
            || !_proto.TryIndex(msg.Action, out var action)
            || !action.Zones.Contains(zone.ID)
            || !ZonePresent(zone, target))
        {
            return;
        }

        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        if (now < me.NextAction)
            return;

        var view = GetView(actor, target, session);
        var reach = GetReach(GetRole(session, actor), view);
        var cover = CoverLayers(zone, target);
        if ((ActionBlocked(actor, action, zone, reach, cover, GetAbilities(actor), target, StandingHeightTier(session, actor, target))
             ?? ActionDenied(actor, target, action, zone)) is { } blocked)
        {
            _popup.PopupEntity(blocked, actor, actor, PopupType.SmallCaution);
            return;
        }

        me.NextAction = now + ActionCooldown;

        Narrate(session, actor, ComposeActionLine(session, actor, target, action, zone, msg.Firmness, msg.Intent, cover));

        if (action.Sound != null)
            _audio.PlayPvs(action.Sound, target, ActionSoundParams);

        var feeling = PickFeeling(target, action.Feeling, msg.Firmness, IntimacyFeeling.Pleasure);
        if (_random.Prob(ReactionChance(target, zone, action, msg.Firmness)))
        {
            var heat = 0.25f + 0.2f * (int) msg.Firmness + zone.Sensitivity * 0.3f;
            React(session, target, actor, feeling, heat, NarrationName(zone, target), _random.Prob(0.6f));
        }

        ApplyEffects(action.Effects, actor, target);
        var performed = new IntimacyActionPerformedEvent(actor, target, action.ID, zone.ID, msg.Firmness, msg.Intent);
        RaiseLocalEvent(actor, ref performed);
        RaiseLocalEvent(target, ref performed);
    }

    private float ReactionChance(EntityUid reactor, IntimacyZonePrototype zone, IntimacyActionPrototype action, IntimacyFirmness firmness)
    {
        var chance = 0.2f + zone.Sensitivity * 0.3f + action.Intensity * 0.2f + 0.08f * (int) firmness;
        chance *= MoodOf(reactor).ReactionChance;

        return Math.Clamp(chance, 0.05f, 0.9f);
    }

    /// <summary>
    ///     What a reaction expresses: the action's own feeling if it has one, else whatever the reactor's mood and
    ///     stance say, else <paramref name="fallback"/>.
    /// </summary>
    private IntimacyFeeling PickFeeling(EntityUid reactor, IntimacyFeeling? actionFeeling, IntimacyFirmness firmness, IntimacyFeeling fallback)
    {
        if (actionFeeling is { } forced && _random.Prob(0.75f))
            return forced;

        // The mood decides, if it leans towards any feelings.
        if (PickWeighted(MoodOf(reactor).Feelings) is { } moodFeeling)
            return moodFeeling;

        if (TryComp<IntimacyParticipantComponent>(reactor, out var participant)
            && participant.Stance == IntimacyStance.Dominant
            && _random.Prob(0.35f))
        {
            return IntimacyFeeling.Assertive;
        }

        if (firmness == IntimacyFirmness.Rough)
            return IntimacyFeeling.Pleasure;

        return fallback;
    }

    /// <summary>
    ///     <paramref name="reactor"/> reacts to <paramref name="toward"/>: a sound from their own voice and, when
    ///     <paramref name="allowLine"/>, a short line. Nothing at all if their player turned reactions off.
    /// </summary>
    private void React(Session session, EntityUid reactor, EntityUid toward, IntimacyFeeling feeling, float heat, string? part, bool allowLine)
    {
        if (!AutoReacts(reactor))
            return;

        var me = EnsureComp<IntimacyParticipantComponent>(reactor);
        var now = _timing.CurTime;
        var mood = MoodOf(reactor);
        heat += mood.Heat;

        IntimacyVoicePrototype? voice = null;
        if (now >= me.NextReactionVoice)
        {
            voice = PickVoice(reactor, feeling);
            if (voice != null)
            {
                PlayVoice(reactor, voice, heat >= 0.7f);
                me.NextReactionVoice = now + ReactionVoiceCooldown;
            }
        }

        if (!allowLine)
            return;

        var args = new (string, object)[]
        {
            ("user", Ident(reactor)),
            ("target", Ident(toward)),
            ("part", part ?? string.Empty),
        };

        var keys = new List<string>(4);
        if (voice != null && _random.Prob(0.5f))
            keys.Add($"intimacy-voice-{Key(voice.ID)}");

        if (StanceKey(toward) is { } theirStance && StanceKey(reactor) is { } myStance && _random.Prob(0.4f))
            keys.Add($"intimacy-react-{theirStance}-{myStance}");

        // Feeling small and treasured in someone's arms, or big and careful with them.
        var sizeWords = SizeWords(reactor, toward, IntimacySizeAxis.Overall, standing: false);
        if (RollSize(sizeWords, SizeReactionChance, cap: 0.6f))
            keys.AddRange(SizeKeys("intimacy-react-size", sizeWords));

        // A set mood colours every reaction; without one, the feeling of the touch does (giggles for tickles).
        if (!mood.Default)
            keys.Add($"intimacy-react-{mood.Key}");

        keys.Add($"intimacy-react-{Key(feeling)}");
        keys.Add("intimacy-react-neutral");

        Narrate(session, reactor, PickLine(keys, args));
    }

    /// <summary>
    ///     A voice of <paramref name="uid"/> that fits <paramref name="feeling"/>. Their own species sounds are
    ///     preferred over the shared sets now and then, so a fox whines and a cat purrs.
    /// </summary>
    private IntimacyVoicePrototype? PickVoice(EntityUid uid, IntimacyFeeling feeling)
    {
        var available = AvailableVoices(uid).ToList();
        var fitting = available.Where(v => v.Feelings.Contains(feeling)).ToList();
        if (fitting.Count == 0)
            fitting = available.Where(v => v.Feelings.Contains(IntimacyFeeling.Pleasure)).ToList();

        if (fitting.Count == 0)
            return null;

        var own = fitting.Where(v => v.Emote != null).ToList();
        if (own.Count > 0 && _random.Prob(0.55f))
            return _random.Pick(own);

        return _random.Pick(fitting);
    }

    private void PlayVoice(EntityUid uid, IntimacyVoicePrototype voice, bool heated)
    {
        if (voice.Emote is { } emote)
        {
            if (TryComp<VocalComponent>(uid, out var vocal)
                && vocal.EmoteSounds is { } soundsId
                && _proto.TryIndex(soundsId, out var sounds))
            {
                _chat.TryPlayEmoteSound(uid, sounds, emote.Id, VoiceParams);
            }

            return;
        }

        var feminine = IsFeminineVoice(uid);
        var sound = feminine
            ? (heated ? voice.FeminineHeated ?? voice.Feminine : voice.Feminine)
            : (heated ? voice.MasculineHeated ?? voice.Masculine : voice.Masculine);

        sound ??= voice.Feminine ?? voice.Masculine;
        if (sound != null)
            _audio.PlayPvs(sound, uid, VoiceParams);
    }

    /// <summary>
    ///     Goes by the voice picked in the character editor, then by sex and gender.
    /// </summary>
    private bool IsFeminineVoice(EntityUid uid)
    {
        if (!TryComp<HumanoidProfileComponent>(uid, out var profile))
            return false;

        var voice = profile.Voice.Id;
        if (voice.Contains("Female", StringComparison.Ordinal))
            return true;

        if (voice.Contains("Male", StringComparison.Ordinal))
            return false;

        return profile.Sex == Sex.Female || profile.Sex != Sex.Male && profile.Gender == Gender.Female;
    }

    private void OnVoice(EntityUid target, IntimacyPanelComponent comp, IntimacyVoiceMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session)
            || !_proto.TryIndex(msg.Voice, out var voice)
            || !AvailableVoices(actor).Contains(voice))
        {
            return;
        }

        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        if (now < me.NextVoice)
            return;

        me.NextVoice = now + VoiceCooldown;
        me.NextReactionVoice = now + ReactionVoiceCooldown;

        var heated = MoodOf(actor).Heated
                     || session.Activity is { Pace: >= IntimacyPace.Fast };

        PlayVoice(actor, voice, heated);
        Narrate(session, actor, PickLine(new[] { $"intimacy-voice-{Key(voice.ID)}" },
            ("user", Ident(actor)), ("target", Ident(target))));
    }

    private void OnSetStatus(EntityUid target, IntimacyPanelComponent comp, IntimacySetStatusMessage msg)
    {
        var actor = msg.Actor;
        if (!IsOpenOn(actor, target)
            || !Enum.IsDefined(msg.Stance) || !_proto.TryIndex(msg.Mood, out var newMood))
        {
            return;
        }

        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        if (now < me.NextStatus)
            return;

        me.NextStatus = now + StatusCooldown;

        var stanceChanged = me.Stance != msg.Stance;
        var moodChanged = MoodOf(actor).ID != newMood.ID;
        me.Stance = msg.Stance;
        me.Mood = newMood.ID;

        if (!TryGetSession(actor, target, out var session))
        {
            RefreshPanel(actor, force: true);
            return;
        }

        var args = new (string, object)[] { ("user", Ident(actor)), ("target", Ident(target)) };
        if (stanceChanged && msg.Stance != IntimacyStance.None)
            Narrate(session, actor, PickLine(new[] { $"intimacy-stance-{Key(msg.Stance)}" }, args));

        if (moodChanged && !newMood.Default)
            Narrate(session, actor, PickLine(new[] { $"intimacy-mood-{newMood.Key}" }, args));

        RefreshBoth(session);
    }

    private void OnTurnPartner(EntityUid target, IntimacyPanelComponent comp, IntimacyTurnPartnerMessage msg)
    {
        var actor = msg.Actor;
        if (!TryGetSession(actor, target, out var session) || !_proto.Index(session.Position).CanTurnPartner)
            return;

        var me = EnsureComp<IntimacyParticipantComponent>(actor);
        var now = _timing.CurTime;
        if (now < me.NextTurn)
            return;

        me.NextTurn = now + TurnCooldown;

        var view = GetLiveView(actor, target);
        var toActor = XformSystem.GetWorldPosition(actor) - XformSystem.GetWorldPosition(target);
        if (toActor.LengthSquared() < 0.0001f)
            return;

        var facing = view == IntimacyView.Back;
        var angle = Angle.FromWorldVec(toActor);
        if (!facing)
            angle += Math.PI;

        if (!_rotate.TryFaceAngle(target, angle))
        {
            _popup.PopupEntity(Loc.GetString("intimacy-turn-failed", ("target", Ident(target))), actor, actor, PopupType.SmallCaution);
            return;
        }

        // Turning someone much lighter around takes nothing at all; someone much heavier has to let themselves be turned.
        var turnKey = facing ? "intimacy-turn-face" : "intimacy-turn-away";
        var keys = new List<string>(8);
        var sizeWords = SizeWords(actor, target, IntimacySizeAxis.Weight, standing: false);
        if (RollSize(sizeWords, SizeTurnChance))
            keys.AddRange(SizeKeys(turnKey, sizeWords));

        keys.Add(turnKey);
        Narrate(session, actor, PickLine(keys, ("user", Ident(actor)), ("target", Ident(target))));

        RefreshBoth(session);
    }

    private bool LowerBodyExposed(EntityUid uid)
    {
        if (_inventory.TryGetSlotEntity(uid, "jumpsuit", out _))
            return false;

        return !_hideable.IsLayerHidden(uid, HumanoidVisualLayers.Genital)
               && !_hideable.IsLayerHidden(uid, HumanoidVisualLayers.Penis);
    }
}
