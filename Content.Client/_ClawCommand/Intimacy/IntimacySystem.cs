// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._ClawCommand.Intimacy;
using Robust.Client.UserInterface;

namespace Content.Client._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - client half of the intimacy panel. The heart button comes from the shared system. Each partner
///     the player opens the panel on is its own <see cref="IntimacyBoundUserInterface"/>; this keeps one
///     <see cref="IntimacyWindow"/> for all of them, so a group is one window with a portrait per partner.
/// </summary>
public sealed partial class IntimacySystem : SharedIntimacySystem
{
    /// <summary>
    ///     How many narration lines are kept for a window that isn't open yet.
    /// </summary>
    private const int MaxPendingLogs = 20;

    [Dependency] private IUserInterfaceManager _uiManager = default!;

    private IntimacyWindow? _window;
    private readonly Dictionary<EntityUid, IntimacyBoundUserInterface> _panels = new();

    /// <summary>
    ///     States and lines that came in before their panel was attached (the server sends the first state in the same
    ///     tick it opens the panel). Shown as soon as it is.
    /// </summary>
    private readonly Dictionary<EntityUid, IntimacyUiState> _pendingStates = new();
    private readonly List<string> _pendingLogs = new();

    public override void Shutdown()
    {
        base.Shutdown();
        CloseWindow();
        _panels.Clear();
        _pendingStates.Clear();
        _pendingLogs.Clear();
    }

    internal void Attach(IntimacyBoundUserInterface panel)
    {
        _panels[panel.Owner] = panel;
        var window = EnsureWindow();
        window.AddPartner(panel.Owner);

        if (_pendingStates.Remove(panel.Owner, out var state))
            window.UpdateState(panel.Owner, state);

        foreach (var line in _pendingLogs)
            window.AddLog(line);

        _pendingLogs.Clear();
    }

    internal void Detach(IntimacyBoundUserInterface panel)
    {
        if (!_panels.TryGetValue(panel.Owner, out var current))
        {
            // Closed before it was ever attached: drop what was kept for it.
            _pendingStates.Remove(panel.Owner);
            return;
        }

        if (current != panel)
            return;

        _panels.Remove(panel.Owner);
        _window?.RemovePartner(panel.Owner);

        if (_panels.Count == 0)
            CloseWindow();
    }

    internal void ReceiveState(EntityUid partner, IntimacyUiState state)
    {
        if (_window == null || !_panels.ContainsKey(partner))
        {
            _pendingStates[partner] = state;
            return;
        }

        _window.UpdateState(partner, state);
    }

    internal void ReceiveLog(string text)
    {
        if (_window == null)
        {
            if (_pendingLogs.Count >= MaxPendingLogs)
                _pendingLogs.RemoveAt(0);

            _pendingLogs.Add(text);
            return;
        }

        _window.AddLog(text);
    }

    private IntimacyWindow EnsureWindow()
    {
        if (_window != null)
            return _window;

        var window = new IntimacyWindow();
        window.OnSend += Send;
        window.OnSendGroup += SendGroup;
        window.OnClosePartner += ClosePartner;
        window.OnClose += OnWindowClosed;
        _window = window;
        window.FitTo(_uiManager.WindowRoot.Size);
        window.OpenCentered();
        return window;
    }

    private void CloseWindow()
    {
        if (_window is not { } window)
            return;

        _window = null;
        window.OnClose -= OnWindowClosed;
        window.ForceClose();
    }

    /// <summary>
    ///     The player closed the window (after saying yes to leaving everyone, if they were with anyone): that ends
    ///     things with everyone in it.
    /// </summary>
    private void OnWindowClosed()
    {
        _window = null;
        foreach (var panel in _panels.Values.ToArray())
        {
            panel.Close();
        }
    }

    private void Send(EntityUid partner, BoundUserInterfaceMessage message)
    {
        if (_panels.TryGetValue(partner, out var panel))
            panel.SendMessage(message);
    }

    /// <summary>
    ///     Group messages go through any of the panels: the server works out the group from the player.
    /// </summary>
    private void SendGroup(BoundUserInterfaceMessage message)
    {
        foreach (var panel in _panels.Values)
        {
            panel.SendMessage(message);
            return;
        }
    }

    private void ClosePartner(EntityUid partner)
    {
        if (_panels.TryGetValue(partner, out var panel))
            panel.Close();
    }
}
