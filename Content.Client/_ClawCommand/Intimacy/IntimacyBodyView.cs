// SPDX-License-Identifier: AGPL-3.0-or-later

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
///     body zones drawn over it. Zones that can be touched right now glow; hovering one names it, clicking selects it.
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

    private IntimacyZoneState? ZoneAt(Vector2 pixelPos)
    {
        IntimacyZoneState? best = null;
        var bestPriority = int.MinValue;
        var bestArea = float.MaxValue;

        foreach (var zone in _zones)
        {
            if (!_proto.TryIndex(zone.Zone, out var proto))
                continue;

            foreach (var rect in ZoneRects(zone))
            {
                if (!rect.Contains(pixelPos))
                    continue;

                var area = rect.Width * rect.Height;
                if (proto.Priority > bestPriority || proto.Priority == bestPriority && area < bestArea)
                {
                    best = zone;
                    bestPriority = proto.Priority;
                    bestArea = area;
                }
            }
        }

        return best;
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
            owner.SetHovered(owner.ZoneAt(args.RelativePixelPosition)?.Zone);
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
