// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._ClawCommand.Silicons.StationAi;

/// <summary>
///     Claw Command - raised on a station AI's brain when it picks a different hologram in its customization menu.
/// </summary>
[ByRefEvent]
public readonly record struct StationAiHologramChoiceChangedEvent;
