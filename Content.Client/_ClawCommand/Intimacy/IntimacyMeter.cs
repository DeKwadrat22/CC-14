// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - a meter you click: joined segments from the gentle end to the hot end, filled up to the current
///     one with a colour that warms as it goes. Reads at a glance (how far along it is) and picks in one click.
///     Used for pace, depth and firmness.
/// </summary>
public sealed class IntimacyMeter : BoxContainer
{
    private string _signature = string.Empty;

    /// <summary>
    ///     A segment was clicked: its index.
    /// </summary>
    public event Action<int>? OnPicked;

    public IntimacyMeter()
    {
        Orientation = LayoutOrientation.Horizontal;
        SeparationOverride = 0;
        HorizontalExpand = true;
    }

    /// <summary>
    ///     Shows the segments, filled up to <paramref name="selected"/>. <paramref name="locked"/> greys the fill a
    ///     little: someone else decides, a click asks them (the tooltips say so).
    /// </summary>
    public void Set(IReadOnlyList<(string Icon, string Text, string Tooltip)> segments, int selected, bool locked = false)
    {
        var signature = $"{string.Join("|", segments.Select(s => string.Concat(s.Icon, s.Text, s.Tooltip)))}|{selected}|{locked}";
        if (signature == _signature)
            return;

        _signature = signature;
        RemoveAllChildren();

        for (var i = 0; i < segments.Count; i++)
        {
            var (icon, text, tooltip) = segments[i];
            var button = new IntimacyIconButton(icon, text, iconSize: 16f, fontSize: 11)
            {
                ToolTip = tooltip,
                HorizontalExpand = true,
                StyleClasses = { i == 0 ? "OpenRight" : i == segments.Count - 1 ? "OpenLeft" : "OpenBoth" },
            };

            var fill = IntimacyStyle.MeterColor(i, segments.Count);
            if (locked)
                fill = Color.InterpolateBetween(fill, IntimacyStyle.Dim, 0.45f);

            // Filled up to where it is, the current one outlined and bold.
            button.Tint = i <= selected ? fill : IntimacyStyle.Neutral;
            button.Strength = i <= selected ? 0.85f : 0.12f;
            button.Selected = i == selected;
            button.TextLabel.Align = Label.AlignMode.Center;
            button.TextLabel.FontOverride = IntimacyStyle.Font(11, bold: i == selected);

            var index = i;
            button.OnPressed += _ => OnPicked?.Invoke(index);
            AddChild(button);
        }
    }
}
