// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._ClawCommand.Intimacy;
using JetBrains.Annotations;

namespace Content.Client._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - the intimacy panel on one partner (<see cref="BoundUserInterface.Owner"/>). The player can have
///     it open on several people at once; <see cref="IntimacySystem"/> shows them all in one window. Closing it on
///     someone ends the moment with them, for both.
/// </summary>
[UsedImplicitly]
public sealed class IntimacyBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private IntimacySystem? _system;

    protected override void Open()
    {
        base.Open();

        _system = EntMan.System<IntimacySystem>();
        _system.Attach(this);
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);

        // The server sends the first state in the same tick it opens the panel, which can arrive before Open() runs:
        // the system keeps it until the panel is attached, instead of the window staying blank.
        _system ??= EntMan.System<IntimacySystem>();
        switch (message)
        {
            case IntimacyStateMessage state:
                _system.ReceiveState(Owner, state.State);
                break;
            case IntimacyLogMessage log:
                _system.ReceiveLog(log.Text);
                break;
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
            _system?.Detach(this);
    }
}
