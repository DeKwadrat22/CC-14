// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._ClawCommand.Intimacy;
using Content.Shared.IdentityManagement;

namespace Content.Server._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - the panel's "right now" summary: what's going on between the two of them at a glance, so nobody
///     has to read back through the narration to know where things stand. Stance and mood aren't repeated here: the
///     panel already shows them by each name.
/// </summary>
public sealed partial class IntimacySystem
{
    /// <summary>
    ///     How long a touch stays in the summary.
    /// </summary>
    private static readonly TimeSpan NowTouchTime = TimeSpan.FromSeconds(12);

    /// <summary>
    ///     How long a climax stays in the summary.
    /// </summary>
    private static readonly TimeSpan NowClimaxTime = TimeSpan.FromSeconds(30);

    private void BuildNow(IntimacyUiState state, Session session, EntityUid actor, EntityUid partner)
    {
        var now = _timing.CurTime;
        var partnerName = Identity.Name(partner, EntityManager, actor);
        string Who(EntityUid uid) => uid == actor ? Loc.GetString("intimacy-now-you") : Identity.Name(uid, EntityManager, actor);

        // With more than one partner, the lines about this one say who they're about.
        var inGroup = GroupMembers(actor).Count > 2;
        string With(string text) => inGroup ? Loc.GetString("intimacy-now-with", ("name", partnerName), ("text", text)) : text;

        // Where they are.
        var position = _proto.Index(session.Position);
        var positionName = Loc.GetString(position.Name);
        Add(state, IntimacyNowKind.Position, With(position.Symmetric
            ? positionName
            : Loc.GetString("intimacy-now-position",
                ("position", positionName),
                ("mine", Loc.GetString(position.GetRole(session.RoleOf(actor)).Name)),
                ("partner", partnerName),
                ("theirs", Loc.GetString(position.GetRole(session.RoleOf(partner)).Name)))));

        // What they're doing together.
        if (session.Activity is { } running && _proto.TryIndex(running.Id, out var activity))
        {
            var name = Loc.GetString(activity.Name);
            if (state.Running?.VariantName is { } variant)
                name = Loc.GetString("intimacy-now-variant", ("activity", name), ("variant", variant));

            var pace = Loc.GetString($"intimacy-pace-name-{running.Pace.ToString().ToLowerInvariant()}");
            var lead = running.Lead == actor
                ? Loc.GetString("intimacy-now-lead-you")
                : Loc.GetString("intimacy-now-lead-them", ("name", Identity.Name(running.Lead, EntityManager, actor)));
            Add(state, IntimacyNowKind.Doing, With(TryGetDepthInfo(session, running, out var depthInfo)
                ? Loc.GetString("intimacy-now-doing-depth", ("activity", name), ("lead", lead), ("pace", pace),
                    ("depth", DepthName(running.Depth, depthInfo.Into)))
                : Loc.GetString("intimacy-now-doing", ("activity", name), ("lead", lead), ("pace", pace))));
        }
        else
        {
            Add(state, IntimacyNowKind.Doing, With(Loc.GetString("intimacy-now-nothing")));
        }

        // The latest touches, newest first, while they're fresh.
        var touches = new List<(EntityUid Who, LastTouch Touch)>();
        foreach (var (who, touch) in session.Touches)
        {
            if (now - touch.At < NowTouchTime)
                touches.Add((who, touch));
        }

        touches.Sort((a, b) => b.Touch.At.CompareTo(a.Touch.At));
        foreach (var (who, touch) in touches)
        {
            if (!_proto.TryIndex(touch.Action, out var action) || !_proto.TryIndex(touch.Zone, out var zone))
                continue;

            var toucher = who;
            var touched = session.Other(toucher);
            var zoneName = ZoneName(zone, touched);
            var where = touched == actor
                ? Loc.GetString("intimacy-now-zone-yours", ("zone", zoneName))
                : Loc.GetString("intimacy-now-zone-theirs", ("name", Identity.Name(touched, EntityManager, actor)), ("zone", zoneName));

            Add(state, IntimacyNowKind.Touch, Loc.GetString("intimacy-now-touch",
                ("who", Who(toucher)),
                ("where", where),
                ("action", Loc.GetString(action.Name)),
                ("firmness", Loc.GetString($"intimacy-firmness-name-{touch.Firmness.ToString().ToLowerInvariant()}"))));
        }

        // A climax just now.
        if (session.Climax is { } climax && now - climax.At < NowClimaxTime && _proto.TryIndex(climax.Finish, out var finish))
        {
            Add(state, IntimacyNowKind.Climax, finish.Release == IntimacyRelease.None
                ? Loc.GetString("intimacy-now-edge", ("who", Who(climax.Who)))
                : Loc.GetString("intimacy-now-climax", ("who", Who(climax.Who)),
                    ("finish", Loc.GetString(finish.Name, ("target", Ident(session.Other(climax.Who)))))));
        }

        // Everyone else in the group, pair by pair.
        var seen = new HashSet<Session> { session };
        foreach (var member in GroupMembers(actor))
        {
            foreach (var other in SessionsOf(member))
            {
                if (other.Ended || !seen.Add(other))
                    continue;

                string what;
                if (other.Activity is { } otherRunning && _proto.TryIndex(otherRunning.Id, out var otherActivity))
                {
                    what = Loc.GetString("intimacy-now-group-doing", ("activity", Loc.GetString(otherActivity.Name)),
                        ("pace", Loc.GetString($"intimacy-pace-name-{otherRunning.Pace.ToString().ToLowerInvariant()}")));
                }
                else
                {
                    what = Loc.GetString(_proto.Index(other.Position).Name);
                }

                Add(state, IntimacyNowKind.Group, Loc.GetString("intimacy-now-group",
                    ("a", Who(other.First)), ("b", Who(other.Second)), ("what", what)));
            }
        }
    }

    private static void Add(IntimacyUiState state, IntimacyNowKind kind, string text)
    {
        state.Now.Add(new IntimacyNowLine { Kind = kind, Text = text });
    }
}
