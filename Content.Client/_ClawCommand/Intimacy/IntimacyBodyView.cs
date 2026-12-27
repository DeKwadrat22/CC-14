// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Shared._ClawCommand.Intimacy;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ClawCommand.Intimacy;

/// <summary>
///     Claw Command - the partner, large: their live sprite (clothes, markings, blinking, wagging and all) with the
///     body zones drawn over it, but only near the mouse. Zones that can be touched glow; the ones near the mouse are
///     named right there, with their icons; clicking picks the one under it, and the wheel switches between parts that
///     overlap. This is the only way to pick a part: there is no list of them to read.
/// </summary>
public sealed class IntimacyBodyView : Control
{
    private static readonly Color ReachableFill = Color.FromHex("#FF4F86").WithAlpha(0.15f);
    private static readonly Color ReachableEdge = Color.FromHex("#FF4F86").WithAlpha(0.55f);
    private static readonly Color HoverFill = Color.FromHex("#FF4F86").WithAlpha(0.32f);
    private static readonly Color UnreachableHover = Color.FromHex("#B0B0C0").WithAlpha(0.18f);
    private static readonly Color SelectedEdge = Color.FromHex("#FFD1E3");

    private readonly IEntityManager _entMan;
    private readonly IPrototypeManager _proto;
    private readonly UprightSpriteView _sprite;
    private readonly ZoneOverlay _overlay;

    private EntityUid? _entity;
    private IntimacyView _view;
    private readonly List<IntimacyZoneState> _zones = new();
    private ProtoId<IntimacyZonePrototype>? _selected;
    private ProtoId<IntimacyZonePrototype>? _hovered;
    private bool _connected;

    /// <summary>
    ///     Where the mouse is over the view, in this control's pixels; null when it's elsewhere. Zones are only drawn
    ///     near it, so the character is shown clean otherwise.
    /// </summary>
    private Vector2? _mouse;

    /// <summary>
    ///     Zones within this many (unscaled) pixels of the mouse are drawn, fading out towards the edge.
    /// </summary>
    private const float RevealRadius = 56f;

    /// <summary>
    ///     At most this many names are written near the mouse at once (the one under it always is).
    /// </summary>
    private const int MaxLabels = 5;

    private static readonly Color LabelBack = Color.Black.WithAlpha(0.72f);
    private static readonly Color LabelText = Color.FromHex("#FFE4EF");
    private static readonly Color LabelHover = Color.FromHex("#FFFFFF");
    private static readonly Color LabelUnreachable = Color.FromHex("#9A9AA8");

    /// <summary>
    ///     Which of the zones under the mouse is picked when several overlap; the wheel moves it along.
    /// </summary>
    private int _cycle;

    /// <summary>
    ///     How many zones overlap under the mouse right now (the wheel cycles through them).
    /// </summary>
    public int OverlapCount { get; private set; }

    public event Action<ProtoId<IntimacyZonePrototype>>? OnZoneClicked;
    public event Action<ProtoId<IntimacyZonePrototype>?>? OnZoneHovered;

    public IntimacyBodyView()
    {
        _entMan = IoCManager.Resolve<IEntityManager>();
        _proto = IoCManager.Resolve<IPrototypeManager>();
        RectClipContent = true;

        _sprite = new UprightSpriteView(_entMan)
        {
            Stretch = SpriteView.StretchMode.None,
            Scale = new Vector2(8, 8),
        };

        _overlay = new ZoneOverlay(this)
        {
            MouseFilter = MouseFilterMode.Stop,
        };

        AddChild(_sprite);
        AddChild(_overlay);
    }

    public ProtoId<IntimacyZonePrototype>? Hovered => _hovered;

    public void SetEntity(EntityUid uid)
    {
        _entity = uid;
        _sprite.SetEntity(uid);
    }

    public void Update(IntimacyView view, bool connected, List<IntimacyZoneState> zones, ProtoId<IntimacyZonePrototype>? selected)
    {
        _view = view;
        _connected = connected;
        _selected = selected;
        _zones.Clear();
        _zones.AddRange(zones);
        _sprite.OverrideDirection = SharedIntimacySystem.GetSpriteDirection(view);
    }

    public void SetSelected(ProtoId<IntimacyZonePrototype>? selected)
    {
        _selected = selected;
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        // The sprite can be drawn bigger than the view; never let it grow the window.
        foreach (var child in Children)
        {
            child.Measure(availableSize);
        }

        return Vector2.Zero;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        var spriteScale = SpriteScale();
        var biggest = MathF.Max(0.5f, MathF.Max(MathF.Abs(spriteScale.X), MathF.Abs(spriteScale.Y)));
        var fit = MathF.Min(Size.X, Size.Y) / (32f * biggest) * 0.94f;
        var scale = Math.Clamp(fit, 1f, 16f);
        if (MathF.Abs(_sprite.Scale.X - scale) > 0.01f)
            _sprite.Scale = new Vector2(scale, scale);
    }

    private Vector2 SpriteScale()
    {
        return _entity != null && _entMan.TryGetComponent<SpriteComponent>(_entity, out var sprite)
            ? sprite.Scale
            : Vector2.One;
    }

    /// <summary>
    ///     Screen rectangles (in this control's pixels) of a zone in the current view.
    /// </summary>
    private IEnumerable<UIBox2> ZoneRects(IntimacyZoneState zone)
    {
        if (!zone.Visible
            || !_proto.TryIndex(zone.Zone, out var proto)
            || !proto.Shapes.TryGetValue(SharedIntimacySystem.GetAngle(_view), out var shapes))
        {
            yield break;
        }

        var center = PixelSize / 2f;
        var spriteScale = SpriteScale();
        var pixel = _sprite.Scale.X * UIScale;

        foreach (var raw in shapes)
        {
            var shape = SharedIntimacySystem.GetShape(raw, _view);
            // Shapes are x0,y0,x1,y1 on the 32x32 sprite (Left,Bottom,Right,Top hold them), y growing downwards.
            var x0 = center.X + (shape.Left - 16f) * spriteScale.X * pixel;
            var x1 = center.X + (shape.Right - 16f) * spriteScale.X * pixel;
            var y0 = center.Y + (shape.Bottom - 16f) * spriteScale.Y * pixel;
            var y1 = center.Y + (shape.Top - 16f) * spriteScale.Y * pixel;
            yield return new UIBox2(MathF.Min(x0, x1), MathF.Min(y0, y1), MathF.Max(x0, x1), MathF.Max(y0, y1));
        }
    }

    /// <summary>
    ///     Every zone under a point, the most specific first (higher priority, then smaller).
    /// </summary>
    private List<IntimacyZoneState> ZonesAt(Vector2 pixelPos)
    {
        var found = new List<(int Priority, float Area, IntimacyZoneState Zone)>();
        foreach (var zone in _zones)
        {
            if (!_proto.TryIndex(zone.Zone, out var proto))
                continue;

            var bestArea = float.MaxValue;
            foreach (var rect in ZoneRects(zone))
            {
                if (rect.Contains(pixelPos))
                    bestArea = MathF.Min(bestArea, rect.Width * rect.Height);
            }

            if (bestArea < float.MaxValue)
                found.Add((proto.Priority, bestArea, zone));
        }

        found.Sort((a, b) => a.Priority != b.Priority ? b.Priority.CompareTo(a.Priority) : a.Area.CompareTo(b.Area));
        return found.Select(f => f.Zone).ToList();
    }

    /// <summary>
    ///     The zone a click there picks: the most specific one, or the one the wheel moved to.
    /// </summary>
    private IntimacyZoneState? ZoneAt(Vector2 pixelPos)
    {
        var zones = ZonesAt(pixelPos);
        OverlapCount = zones.Count;
        if (zones.Count == 0)
            return null;

        return zones[(_cycle % zones.Count + zones.Count) % zones.Count];
    }

    private void DrawZones(DrawingHandleScreen handle)
    {
        // Nothing over the character unless the mouse is on it.
        if (_mouse is not { } mouse)
            return;

        var radius = RevealRadius * UIScale;
        var ordered = new List<(int Priority, IntimacyZoneState Zone)>();
        foreach (var zone in _zones)
        {
            if (_proto.TryIndex(zone.Zone, out var proto))
                ordered.Add((proto.Priority, zone));
        }

        ordered.Sort((a, b) => a.Priority.CompareTo(b.Priority));

        foreach (var (_, zone) in ordered)
        {
            var hovered = _hovered == zone.Zone;
            var selected = _selected == zone.Zone;
            var reachable = _connected && zone.Reachable;

            foreach (var rect in ZoneRects(zone))
            {
                // Full strength under the mouse, fading out with distance, gone past the radius.
                var fade = hovered ? 1f : Math.Clamp(1f - DistanceTo(rect, mouse) / radius, 0f, 1f);
                if (fade <= 0f)
                    continue;

                if (reachable)
                {
                    handle.DrawRect(rect, Faded(hovered ? HoverFill : ReachableFill, fade));
                    handle.DrawRect(rect, Faded(ReachableEdge, fade), filled: false);
                }
                else if (hovered)
                {
                    handle.DrawRect(rect, UnreachableHover);
                }

                if (selected)
                {
                    var edge = Faded(SelectedEdge, fade);
                    handle.DrawRect(rect, edge, filled: false);
                    handle.DrawRect(new UIBox2(rect.Left + 1, rect.Top + 1, rect.Right - 1, rect.Bottom - 1), edge, filled: false);
                }
            }
        }

        DrawLabels(handle, mouse);
    }

    /// <summary>
    ///     Names on the zones near the mouse: the one under it first and brightest, then the closest others that fit
    ///     without covering each other.
    /// </summary>
    private void DrawLabels(DrawingHandleScreen handle, Vector2 mouse)
    {
        var radius = RevealRadius * UIScale;
        var candidates = new List<(float Distance, IntimacyZoneState Zone, UIBox2 Rect)>();
        foreach (var zone in _zones)
        {
            UIBox2? nearest = null;
            var distance = float.MaxValue;
            foreach (var rect in ZoneRects(zone))
            {
                var d = DistanceTo(rect, mouse);
                if (d < distance)
                {
                    distance = d;
                    nearest = rect;
                }
            }

            if (nearest is { } box && (zone.Zone == _hovered || distance < radius * 0.6f))
                candidates.Add((zone.Zone == _hovered ? -1f : distance, zone, box));
        }

        candidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        var font = IntimacyStyle.Font(10);
        var hoverFont = IntimacyStyle.Font(11, bold: true);
        var placed = new List<UIBox2>();
        var pad = 3f * UIScale;
        foreach (var (_, zone, rect) in candidates)
        {
            if (placed.Count >= MaxLabels)
                break;

            var hovered = zone.Zone == _hovered;
            var text = zone.Name;
            var labelFont = hovered ? hoverFont : font;
            var size = handle.GetDimensions(labelFont, text, UIScale);

            // Above the zone if there's room, else below it; kept inside the view.
            var x = Math.Clamp(rect.Center.X - size.X / 2f, pad, MathF.Max(pad, PixelSize.X - size.X - pad));
            var y = rect.Top - size.Y - pad * 2;
            if (y < pad)
                y = rect.Bottom + pad;

            var box = new UIBox2(x - pad, y - pad, x + size.X + pad, y + size.Y + pad);
            if (!hovered && placed.Any(p => p.Intersects(box)))
                continue;

            placed.Add(box);
            handle.DrawRect(box, LabelBack);
            var color = !_connected || zone.Reachable ? (hovered ? LabelHover : LabelText) : LabelUnreachable;
            handle.DrawString(labelFont, new Vector2(x, y), text, UIScale, color);
        }
    }

    private static Color Faded(Color color, float fade)
    {
        return color.WithAlpha(color.A * fade);
    }

    /// <summary>
    ///     How far a point is from a rectangle's edge; zero inside it.
    /// </summary>
    private static float DistanceTo(UIBox2 rect, Vector2 point)
    {
        var dx = MathF.Max(MathF.Max(rect.Left - point.X, 0f), point.X - rect.Right);
        var dy = MathF.Max(MathF.Max(rect.Top - point.Y, 0f), point.Y - rect.Bottom);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private void SetHovered(ProtoId<IntimacyZonePrototype>? zone)
    {
        if (_hovered == zone)
            return;

        _hovered = zone;
        OnZoneHovered?.Invoke(zone);
    }

    /// <summary>
    ///     Draws the partner upright even while they lie down, so the zones always sit where they belong.
    /// </summary>
    private sealed class UprightSpriteView(IEntityManager entMan) : SpriteView(entMan)
    {
        private SpriteSystem? _spriteSystem;

        protected override void Draw(IRenderHandle renderHandle)
        {
            if (Entity is not { } ent)
            {
                base.Draw(renderHandle);
                return;
            }

            _spriteSystem ??= EntMan.System<SpriteSystem>();
            var rotation = ent.Comp1.Rotation;
            if (rotation == Angle.Zero)
            {
                base.Draw(renderHandle);
                return;
            }

            _spriteSystem.SetRotation((ent.Owner, ent.Comp1), Angle.Zero);
            try
            {
                base.Draw(renderHandle);
            }
            finally
            {
                _spriteSystem.SetRotation((ent.Owner, ent.Comp1), rotation);
            }
        }
    }

    /// <summary>
    ///     Sits on top of the sprite: draws the zones and takes the mouse.
    /// </summary>
    private sealed class ZoneOverlay(IntimacyBodyView owner) : Control
    {
        protected override void Draw(DrawingHandleScreen handle)
        {
            base.Draw(handle);
            owner.DrawZones(handle);
        }

        protected override void MouseMove(GUIMouseMoveEventArgs args)
        {
            base.MouseMove(args);
            owner._mouse = args.RelativePixelPosition;

            // A new spot starts at its most specific part again.
            var under = owner.ZonesAt(args.RelativePixelPosition);
            if (owner._hovered is { } current && under.All(z => z.Zone != current))
                owner._cycle = 0;

            owner.SetHovered(owner.ZoneAt(args.RelativePixelPosition)?.Zone);
        }

        protected override void MouseWheel(GUIMouseWheelEventArgs args)
        {
            base.MouseWheel(args);
            if (owner._mouse is not { } mouse || owner.ZonesAt(mouse).Count < 2)
                return;

            // Parts that overlap (groin and what's there, chest and breasts): the wheel picks between them.
            owner._cycle += args.Delta.Y > 0 ? 1 : -1;
            owner.SetHovered(owner.ZoneAt(mouse)?.Zone);
            args.Handle();
        }

        protected override void MouseExited()
        {
            base.MouseExited();
            owner._mouse = null;
            owner.SetHovered(null);
        }

        protected override void KeyBindDown(GUIBoundKeyEventArgs args)
        {
            base.KeyBindDown(args);
            if (args.Function != EngineKeyFunctions.UIClick)
                return;

            if (owner.ZoneAt(args.RelativePixelPosition) is { } zone)
            {
                owner.OnZoneClicked?.Invoke(zone.Zone);
                args.Handle();
            }
        }
    }
}
