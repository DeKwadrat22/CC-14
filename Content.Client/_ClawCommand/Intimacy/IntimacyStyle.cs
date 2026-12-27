// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Resources;
using Content.Shared._ClawCommand.Intimacy;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - the intimacy panel's look: text first, each kind of thing in its own colour everywhere, and a
///     few colour icons on small obvious buttons (stop, accept, climax...): a handful of Twemoji in
///     <c>intimacy_icons.rsi</c>, looked up by their emoji; one without a picture falls back to the emoji font.
/// </summary>
public static class IntimacyStyle
{
    // Sections: each kind of thing keeps its colour everywhere in the panel.
    public static readonly Color Touch = Color.FromHex("#FF7EB0");
    public static readonly Color Together = Color.FromHex("#FF5C7A");
    public static readonly Color Positions = Color.FromHex("#B48CFF");
    public static readonly Color Climax = Color.FromHex("#FF4FA0");
    public static readonly Color Group = Color.FromHex("#4FD1C5");
    public static readonly Color Me = Color.FromHex("#FFC857");
    public static readonly Color Ask = Color.FromHex("#FFB86B");

    public static readonly Color Text = Color.FromHex("#FFE4EF");
    public static readonly Color SubText = Color.FromHex("#B9A9B4");
    public static readonly Color Dim = Color.FromHex("#6E6A78");
    public static readonly Color Empty = Color.FromHex("#4A4656");

    /// <summary>
    ///     A meter's fill, from its gentle end to its hot end.
    /// </summary>
    public static readonly Color MeterCold = Color.FromHex("#A0527A");
    public static readonly Color MeterHot = Color.FromHex("#E0245A");

    /// <summary>
    ///     What every button's colour is mixed into: the panel's dark base.
    /// </summary>
    public static readonly Color ButtonBase = Color.FromHex("#1F1C25");

    /// <summary>
    ///     The colour of a button that belongs to no section (and of the unchosen ones in a choice).
    /// </summary>
    public static readonly Color Neutral = Color.FromHex("#8A8494");

    private static readonly ResPath IconRsi = new("/Textures/_ClawCommand/Interface/intimacy_icons.rsi");

    private static readonly string[] RegularStack =
    {
        "/Fonts/NotoSans/NotoSans-Regular.ttf",
        "/Fonts/NotoSans/NotoSansSymbols-Regular.ttf",
        "/Fonts/NotoSans/NotoSansSymbols2-Regular.ttf",
        "/Fonts/NotoEmoji.ttf",
    };

    private static readonly string[] BoldStack =
    {
        "/Fonts/NotoSans/NotoSans-Bold.ttf",
        "/Fonts/NotoSans/NotoSansSymbols-Regular.ttf",
        "/Fonts/NotoSans/NotoSansSymbols2-Regular.ttf",
        "/Fonts/NotoEmoji.ttf",
    };

    private static readonly Dictionary<(int, bool), Font> Fonts = new();
    private static readonly Dictionary<string, Texture?> Icons = new();

    /// <summary>
    ///     The panel's font at <paramref name="size"/>: the game's sans with symbols and emoji behind it.
    /// </summary>
    public static Font Font(int size = 12, bool bold = false)
    {
        if (Fonts.TryGetValue((size, bold), out var font))
            return font;

        var cache = IoCManager.Resolve<IResourceCache>();
        font = cache.GetFont(bold ? BoldStack : RegularStack, size);
        Fonts[(size, bold)] = font;
        return font;
    }

    /// <summary>
    ///     The colour picture for an emoji ("💦" is the state "1f4a6"), or null when the set doesn't have it.
    /// </summary>
    public static Texture? Icon(string? emoji)
    {
        if (string.IsNullOrEmpty(emoji))
            return null;

        if (Icons.TryGetValue(emoji, out var cached))
            return cached;

        Texture? texture = null;
        var cache = IoCManager.Resolve<IResourceCache>();
        if (cache.TryGetResource<RSIResource>(IconRsi, out var rsi) && rsi.RSI.TryGetState(StateName(emoji), out var state))
            texture = state.Frame0;

        Icons[emoji] = texture;
        return texture;
    }

    /// <summary>
    ///     Twemoji's file naming: the code points in lower-case hex, joined by dashes, without the emoji variation
    ///     selector.
    /// </summary>
    private static string StateName(string emoji)
    {
        var parts = new List<string>(2);
        foreach (var rune in emoji.EnumerateRunes())
        {
            if (rune.Value != 0xFE0F)
                parts.Add(rune.Value.ToString("x"));
        }

        return string.Join("-", parts);
    }

    /// <summary>
    ///     An icon of <paramref name="size"/> pixels: the colour picture, or the emoji drawn by the font if there's
    ///     none, or an empty space.
    /// </summary>
    public static Control IconControl(string? emoji, float size = 18f)
    {
        if (Icon(emoji) is { } texture)
        {
            return new TextureRect
            {
                Texture = texture,
                Stretch = TextureRect.StretchMode.KeepAspectCentered,
                SetSize = new Vector2(size, size),
                VerticalAlignment = Control.VAlignment.Center,
                HorizontalAlignment = Control.HAlignment.Center,
            };
        }

        if (string.IsNullOrEmpty(emoji))
            return new Control { SetSize = new Vector2(0, size) };

        return new Label
        {
            Text = emoji,
            FontOverride = Font((int) MathF.Max(8, size * 0.7f)),
            VerticalAlignment = Control.VAlignment.Center,
        };
    }

    /// <summary>
    ///     An icon and a text side by side. <paramref name="clip"/>: the text may be cut to fit, and the pair takes the
    ///     room it's given (only for long texts in a row of their own: a clipping label has no width of its own).
    /// </summary>
    public static BoxContainer IconLabel(string? icon, string text, Color? color = null, int size = 12, bool bold = false,
        float iconSize = 0f, bool clip = false)
    {
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        if (!string.IsNullOrEmpty(icon))
            box.AddChild(IconControl(icon, iconSize > 0 ? iconSize : size + 6));

        var label = Label(text, color, size, bold);
        label.VerticalAlignment = Control.VAlignment.Center;
        if (clip)
        {
            label.ClipText = true;
            label.HorizontalExpand = true;
            box.HorizontalExpand = true;
        }

        box.AddChild(label);
        return box;
    }

    public static Label Label(string text, Color? color = null, int size = 12, bool bold = false)
    {
        return new Label
        {
            Text = text,
            FontOverride = Font(size, bold),
            FontColorOverride = color ?? Text,
        };
    }

    /// <summary>
    ///     A section header: its name, bold, in the section's colour.
    /// </summary>
    public static Label Header(string text, Color color)
    {
        var header = Label(text, color, 13, bold: true);
        header.Margin = new Thickness(0, 6, 0, 2);
        return header;
    }

    /// <summary>
    ///     A button with a colour icon, tinted in its section's colour so the eye finds it before reading it.
    /// </summary>
    public static IntimacyIconButton Button(string? icon, string text, string? tooltip = null, Color? tint = null, bool expand = true,
        float iconSize = 18f, int fontSize = 12, bool tile = false)
    {
        var button = new IntimacyIconButton(icon, text, iconSize, fontSize, tile, clip: expand)
        {
            ToolTip = tooltip,
            HorizontalExpand = expand,
        };

        if (tint is { } color)
            button.Tint = color;

        return button;
    }

    public static Color MeterColor(int index, int count)
    {
        return count <= 1 ? MeterHot : Color.InterpolateBetween(MeterCold, MeterHot, index / (float) (count - 1));
    }

    /// <summary>
    ///     What an action is done with, as a colour: hands, mouth, body, tail, feet.
    /// </summary>
    public static Color MeansColor(IntimacyMeans means) => means switch
    {
        IntimacyMeans.Hands => Color.FromHex("#FF9EC4"),
        IntimacyMeans.Mouth => Color.FromHex("#FF5C7A"),
        IntimacyMeans.Body => Color.FromHex("#C58BFF"),
        IntimacyMeans.Tail => Color.FromHex("#FFB86B"),
        _ => Color.FromHex("#5FD3C6"),
    };

}

/// <summary>
///     Claw Command - a button showing a colour icon and a text: side by side, or stacked as a tile (icon above). Drawn
///     flat in its section's colour, mixed into the dark base: calm normally, brighter under the mouse, lit when
///     pressed or chosen (<see cref="Selected"/>), grey and faded when disabled.
/// </summary>
public sealed class IntimacyIconButton : Button
{
    // Set after the base constructor, which can already ask for the look: hence nullable underneath.
    private readonly Label? _text;
    private readonly Control? _icon;
    private readonly StyleBoxFlat? _box;
    private Color? _tint;
    private bool _selected;
    private float _strength = 0.3f;

    public Label TextLabel => _text!;
    public Control IconPart => _icon!;

    public IntimacyIconButton(string? icon, string text, float iconSize = 18f, int fontSize = 12, bool tile = false, bool clip = true)
    {
        Label.Visible = false;
        _box = new StyleBoxFlat
        {
            BorderThickness = new Thickness(1),
            ContentMarginLeftOverride = tile ? 4 : 7,
            ContentMarginRightOverride = tile ? 4 : 7,
            ContentMarginTopOverride = tile ? 5 : 3,
            ContentMarginBottomOverride = tile ? 4 : 3,
        };
        StyleBoxOverride = _box;

        var content = new BoxContainer
        {
            Orientation = tile ? BoxContainer.LayoutOrientation.Vertical : BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = tile ? 3 : 6,
            VerticalAlignment = VAlignment.Center,
        };

        _icon = IntimacyStyle.IconControl(icon, iconSize);
        if (tile)
            _icon.HorizontalAlignment = HAlignment.Center;

        if (!string.IsNullOrEmpty(icon))
            content.AddChild(_icon);

        _text = new Label
        {
            Text = text,
            FontOverride = IntimacyStyle.Font(fontSize),
            FontColorOverride = IntimacyStyle.Text,
            VerticalAlignment = VAlignment.Center,
            Align = tile ? Label.AlignMode.Center : Label.AlignMode.Left,
            Visible = !string.IsNullOrEmpty(text),
        };

        // A clipping label has no width of its own: only clip when the button is given its room (a grid cell, a row).
        if (clip)
        {
            _text.ClipText = true;
            _text.HorizontalExpand = true;
        }

        content.AddChild(_text);
        AddChild(content);
        UpdateLook();
    }

    /// <summary>
    ///     The button's section colour. Null: neutral.
    /// </summary>
    public Color? Tint
    {
        get => _tint;
        set
        {
            _tint = value;
            UpdateLook();
        }
    }

    /// <summary>
    ///     Lit as if pressed: the chosen tab, stance, mood, category or current position.
    /// </summary>
    public bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            UpdateLook();
        }
    }

    /// <summary>
    ///     How much of the colour shows when idle (0.3 calm, up to 1 for a meter's fill).
    /// </summary>
    public float Strength
    {
        get => _strength;
        set
        {
            _strength = value;
            UpdateLook();
        }
    }

    protected override void DrawModeChanged()
    {
        base.DrawModeChanged();
        UpdateLook();
    }

    private void UpdateLook()
    {
        if (_text == null || _icon == null || _box == null)
            return;

        var accent = _tint ?? IntimacyStyle.Neutral;
        if (Disabled)
        {
            _box.BackgroundColor = Color.FromHex("#24212A");
            _box.BorderColor = Color.FromHex("#302C37");
            _text.FontColorOverride = IntimacyStyle.Dim;
            _icon.Modulate = Color.White.WithAlpha(0.35f);
            return;
        }

        var lit = _selected || DrawMode == DrawModeEnum.Pressed;
        var hover = DrawMode == DrawModeEnum.Hover;
        var amount = lit ? MathF.Max(0.8f, _strength) : hover ? MathF.Min(1f, _strength + 0.18f) : _strength;
        _box.BackgroundColor = Color.InterpolateBetween(IntimacyStyle.ButtonBase, accent, amount);
        _box.BorderColor = lit
            ? Color.InterpolateBetween(accent, Color.White, 0.45f)
            : hover ? accent : Color.InterpolateBetween(IntimacyStyle.ButtonBase, accent, MathF.Min(1f, amount + 0.25f));
        _box.BorderThickness = new Thickness(lit ? 2 : 1);
        _text.FontColorOverride = lit || hover ? Color.White : IntimacyStyle.Text;
        _icon.Modulate = Color.White;
    }
}
