// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Movement.Systems;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Controllers;

namespace Content.Shared._ClawCommand.Silicons.StationAi;

/// <summary>
///     Claw Command - keeps tethered station AI eyes (and the hologram walking with them) within reach of their holopad.
/// </summary>
/// <remarks>
///     Runs after the mover has set this tick's velocity and drops the part of it that would carry the eye past the
///     edge, so walking into the edge slides along it rather than stopping dead. Walls still stop it as usual. Predicted
///     for the AI's own client, which moves its eye.
/// </remarks>
public sealed partial class HoloTetherController : VirtualController
{
    /// <summary>
    ///     How fast an eye that somehow ended up outside (a lag spike, a teleport) is drawn back in, in tiles a second.
    /// </summary>
    private const float ReturnSpeed = 6f;

    public override void Initialize()
    {
        UpdatesAfter.Add(typeof(SharedMoverController));

        base.Initialize();
    }

    public override void UpdateBeforeSolve(bool prediction, float frameTime)
    {
        base.UpdateBeforeSolve(prediction, frameTime);

        if (frameTime <= 0f)
            return;

        var query = EntityQueryEnumerator<HoloTetherComponent, PhysicsComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var tether, out var physics, out var xform))
        {
            if (prediction && !physics.Predict)
                continue;

            if (tether.Anchor is not { } anchor
                || !TryComp(anchor, out TransformComponent? anchorXform)
                || !xform.ParentUid.IsValid()
                || anchorXform.MapID != xform.MapID)
            {
                continue;
            }

            // The eye's velocity lives in its parent's frame, so measure there too.
            var anchorPos = TransformSystem.WithEntityId(anchorXform.Coordinates, xform.ParentUid).Position;
            var offset = xform.LocalPosition - anchorPos;
            var velocity = physics.LinearVelocity;
            var next = offset + velocity * frameTime;
            var radius = tether.Radius;

            if (next.LengthSquared() <= radius * radius)
                continue;

            var outward = next.Length() > 0.0001f ? Vector2.Normalize(next) : Vector2.Zero;
            var radial = Vector2.Dot(velocity, outward);
            if (radial > 0f)
                velocity -= outward * radial;

            // Already past the edge: draw it back in.
            var overshoot = offset.Length() - radius;
            if (overshoot > 0.01f)
                velocity -= outward * MathF.Min(overshoot / frameTime, ReturnSpeed);

            PhysicsSystem.SetLinearVelocity(uid, velocity, body: physics);
        }
    }
}
