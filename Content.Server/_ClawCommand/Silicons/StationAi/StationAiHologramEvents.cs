// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Holopad;
using Content.Shared.Silicons.StationAi;

namespace Content.Server._ClawCommand.Silicons.StationAi;

/// <summary>
///     Claw Command - raised on a holopad hologram when the entity it shows changes (<paramref name="Linked"/> is null
///     when it shows nobody).
/// </summary>
[ByRefEvent]
public readonly record struct HolopadHologramLinkedEvent(Entity<HolopadComponent> Holopad, EntityUid? Linked);

/// <summary>
///     Claw Command - broadcast after a station AI switched its view to a holopad to project itself there, once its new
///     eye exists.
/// </summary>
[ByRefEvent]
public readonly record struct StationAiProjectedEvent(Entity<StationAiCoreComponent> Core, Entity<HolopadComponent> Holopad);
