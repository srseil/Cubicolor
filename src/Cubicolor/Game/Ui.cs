using System;
using System.Collections.Generic;
using System.Numerics;
using Cubicolor.Platform;
using Cubicolor.Render;
using Cubicolor.Simulation.Levels;

namespace Cubicolor.Game;

// What the UI draws with, in the earlier versions' style: dark rounded buttons with light text, a khaki line
// under the one in focus, light panels with a dark bottom edge.
public static class Style
{
    public static readonly Vector4 Button = Palette.Hex(0x2d2d2d);
    public static readonly Vector4 ButtonText = Palette.Hex(0xd9d9d9);
    public static readonly Vector4 Accent = Palette.Hex(0xa09f93);
    public static readonly Vector4 Panel = Palette.Hex(0xe8e6df);
    public static readonly Vector4 Track = Palette.Hex(0xf2f0ec);
    public static readonly Vector4 Dark = Palette.Hex(0x2d2d2d);
    public static readonly Vector4 Disabled = Palette.Hex(0xd4d2cc);
    public static readonly Vector4 DisabledText = Palette.Hex(0xa8a69f);
}

public enum Align
{
    Centre,
    Left,
    Right,
}

// The player's intent this frame, from keyboard, mouse and controller alike.
public readonly record struct Navigation(Direction? Move, bool Confirm, bool Back);

// A small immediate-mode UI. Each frame, screens call the widget methods in drawing order; each widget draws
// itself and says whether it was activated. One widget has focus: the mouse gives it to whatever it is over,
// and the arrow keys, d-pad or stick move it to the nearest widget in that direction, so every menu works
// with a controller. Sizes are in design units: 1 is a pixel of a 720 pixel high window, scaled to the real
// height.
public sealed class Ui
{
    private readonly Text _text;
    private readonly List<(string Label, Rect Rect)> _widgets = [];
    private List<(string Label, Rect Rect)> _previous = [];
    private string? _focus;
    private HashSet<string> _sliders = [], _previousSliders = [];
    private string? _dragging;
    private bool _mouseMoved;
    private Vector2 _lastMouse;

    public Overlay Overlay { get; } = new();
    // Drawn before the 3D scene, under it: the menus' panels, so a scene can be shown on one.
    public Overlay Underlay { get; } = new();
    // The UI is laid out on a 1280 x 720 design canvas, scaled to fit the window whole and centred in it, so
    // nothing is ever cut off: Scale is pixels per design unit, Origin the canvas's top left in pixels.
    public const float CanvasWidth = 1280, CanvasHeight = 720;
    public float Scale { get; private set; } = 1;
    public Vector2 Origin { get; private set; }
    public Vector2 Size { get; private set; }
    public IInput Input { get; private set; } = null!;
    public Navigation Navigation { get; private set; }
    public bool Dark { get; set; }

    // Set when a widget was activated this frame, for the click sound.
    public bool Clicked { get; private set; }

    // The widgets drawn last frame, by label: what a script can click.
    public IReadOnlyList<(string Label, Rect Rect)> Widgets => _previous;

    public Ui(Text text) => _text = text;

    public Vector4 TextColor => Dark ? Palette.DarkText : Palette.Text;

    public void Begin(IInput input, Navigation navigation, int width, int height, double seconds)
    {
        _seconds = seconds;
        Interactive = true;
        Input = input;
        Navigation = navigation;
        Size = new Vector2(width, height);
        Scale = MathF.Min(height / CanvasHeight, width / CanvasWidth);
        Origin = new Vector2((width - CanvasWidth * Scale) / 2, (height - CanvasHeight * Scale) / 2);
        Overlay.Clear();
        Underlay.Clear();
        Clicked = false;
        _previous = [.. _widgets];
        _widgets.Clear();
        (_previousSliders, _sliders) = (_sliders, _previousSliders);
        _sliders.Clear();
        _mouseMoved = Vector2.DistanceSquared(input.MousePosition, _lastMouse) > 0.5f;
        _lastMouse = input.MousePosition;

        FocusBefore = _focus;
        // Left and right on a slider move the slider, not the focus.
        bool onSlider = _focus != null && _previousSliders.Contains(_focus);
        if (navigation.Move is { } direction && _previous.Count > 0 && !(onSlider && direction is Direction.Left or Direction.Right))
        {
            if (_focus == null || !_previous.Exists(w => w.Label == _focus)) _focus = _previous[0].Label;
            else _focus = Nearest(direction) ?? _focus;
        }
    }

    // Puts focus on a widget by label (a screen opening a panel), if nothing has it yet.
    public void Focus(string label, bool force = false)
    {
        if (force || _focus == null) _focus = label;
    }

    public string? Focused => _focus;

    // What had focus before this frame's navigation moved it.
    public string? FocusBefore { get; private set; }

    private string? Nearest(Direction direction)
    {
        Rect from = _previous.Find(w => w.Label == _focus).Rect;
        Vector2 origin = from.Centre;
        string? best = null;
        float bestScore = float.MaxValue;
        foreach (var (label, rect) in _previous)
        {
            if (label == _focus) continue;
            Vector2 d = rect.Centre - origin;
            float along = direction switch
            {
                Direction.Forwards => -d.Y,
                Direction.Backwards => d.Y,
                Direction.Left => -d.X,
                _ => d.X,
            };
            // What lines up with this widget at all comes first (half a row of toggles under a whole row, the
            // toggle beside one), then the nearest, then what is centred on it.
            bool vertical = direction is Direction.Forwards or Direction.Backwards;
            float gap = vertical ? MathF.Max(0, MathF.Max(rect.X - from.Right, from.X - rect.Right))
                                 : MathF.Max(0, MathF.Max(rect.Y - from.Bottom, from.Y - rect.Bottom));
            float across = vertical ? MathF.Abs(d.X) : MathF.Abs(d.Y);
            if (along <= 1f) continue;
            float score = (gap > 0 ? 100_000 : 0) + gap * 2 + along + across * 0.25f;
            if (score < bestScore)
            {
                bestScore = score;
                best = label;
            }
        }
        return best;
    }

    public float Px(float units) => units * Scale;

    // A rectangle and a point on the design canvas, in pixels.
    public Rect R(float x, float y, float width, float height) => new(Origin.X + Px(x), Origin.Y + Px(y), Px(width), Px(height));

    public Vector2 P(float x, float y) => new(Origin.X + Px(x), Origin.Y + Px(y));

    // Back from pixels to the design canvas.
    public float DesignX(float pixels) => (pixels - Origin.X) / Scale;
    public float DesignY(float pixels) => (pixels - Origin.Y) / Scale;

    // --- Text ---

    // Every text the UI is given is English and shows in the current language (see Strings); widgets keep the
    // English as their id.
    public Strings Strings { get; set; } = Strings.English;

    public string Tr(string english) => Strings[english];

    public IReadOnlyList<string> FallbackFonts
    {
        get => _text.Fallbacks;
        set => _text.Fallbacks = value;
    }

    public float TextWidth(string text, float size, FontStyle style = FontStyle.Regular) => _text.Measure(Tr(text), style, Px(size));

    public void Label(string text, Vector2 position, float size, Vector4? color = null, FontStyle style = FontStyle.Regular) =>
        _text.Draw(Overlay, Tr(text), position, style, Px(size), color ?? TextColor);

    // Text in a rectangle: vertically centred, and centred, left or right aligned across it.
    // A translation longer than the English is set smaller until it fits. `translate` false shows the text as it is
    // (a key's name, which the keyboard layout gives).
    public void Label(string text, Rect rect, float size, Vector4? color = null, FontStyle style = FontStyle.Regular, Align align = Align.Centre,
                      bool translate = true)
    {
        if (translate) text = Tr(text);
        float width = _text.Measure(text, style, Px(size));
        float room = rect.Width - Px(align == Align.Centre ? 12 : 0);
        if (width > room && room > 0)
        {
            size *= room / width;
            width = _text.Measure(text, style, Px(size));
        }
        float height = _text.LineHeight(style, Px(size));
        float x = align switch
        {
            Align.Left => rect.X,
            Align.Right => rect.Right - width,
            _ => rect.X + (rect.Width - width) / 2,
        };
        _text.Draw(Overlay, text, new Vector2(x, rect.Y + (rect.Height - height) / 2), style, Px(size), color ?? TextColor);
    }

    // --- Widgets ---

    // A widget's interaction: registered for focus and scripts, focused by the mouse, activated by a click
    // or by Confirm while focused.
    // While false, widgets draw but cannot be focused or used: a panel fading out.
    public bool Interactive { get; set; } = true;

    private double _seconds;
    // How much of each widget's focus ring shows: it fades in and out over a tenth of a second.
    private readonly Dictionary<string, float> _ring = [];
    private float _ringNow;
    private Rect _hit;   // the last widget's hit area

    // A widget answers to the mouse a little beyond what it draws (`hit`, by default its rectangle grown by 5
    // units on every side), so the gaps between neighbours are not dead space.
    private (bool Focused, bool Activated) Interact(string label, Rect rect, bool enabled, Rect? hit = null)
    {
        _ringNow = 0;
        if (!enabled || !Interactive) return (false, false);
        _widgets.Add((label, rect));
        _hit = hit ?? rect.Inset(-Px(5));
        bool over = _hit.Contains(Input.MousePosition);
        if (over && _mouseMoved) _focus = label;
        bool focused = _focus == label;
        float ring = _ring.GetValueOrDefault(label);
        ring = Math.Clamp(ring + (focused ? 1 : -1) * (float) _seconds / 0.1f, 0, 1);
        _ring[label] = ring;
        _ringNow = ring;
        bool activated = (over && Input.MouseReleased(MouseButton.Left)) || (focused && Navigation.Confirm);
        if (activated) Clicked = true;
        return (focused, activated);
    }

    // The ring around whatever has focus: its own colour, so it never reads as selected or finished, which
    // are shown by the khaki fill and the khaki tick.
    private void FocusRing(Rect rect, float radius)
    {
        if (_ringNow <= 0) return;
        Vector4 color = Dark ? Palette.DarkText : Style.Dark;
        Overlay.RoundedOutline(new Rect(rect.X - Px(3), rect.Y - Px(3), rect.Width + Px(6), rect.Height + Px(6)), radius + Px(3), Px(2.5f),
            color with { W = color.W * _ringNow });
    }

    // `selected` fills it khaki (the current section or difficulty); `done` puts a khaki tick in its corner (a
    // solved level).
    public bool Button(string label, Rect rect, float textSize = 24, bool enabled = true, bool selected = false, string? id = null,
                       bool done = false, Rect? hit = null)
    {
        var (focused, activated) = Interact(id ?? label, rect, enabled, hit);
        float radius = Px(5);
        if (!enabled)
        {
            Overlay.RoundedRectangle(rect, radius, Style.Disabled);
            Label(label, rect, textSize, Style.DisabledText);
            return false;
        }
        // Pressed while the mouse holds it, and on the frame it lets go too: that is when the click lands and the
        // button may become the selected one, which it otherwise only shows a frame later.
        bool pressed = focused && _hit.Contains(Input.MousePosition) && (Input.MouseDown(MouseButton.Left) || activated && Input.MouseReleased(MouseButton.Left));
        FocusRing(rect, radius);
        Overlay.RoundedRectangle(rect, radius, pressed || selected ? Style.Accent : Style.Button);
        if (done)
        {
            float tick = MathF.Min(rect.Width, rect.Height) * 0.36f;
            Tick(new Rect(rect.Right - tick - Px(2), rect.Y + Px(2), tick, tick), Style.Accent);
        }
        Label(label, rect, textSize, pressed || selected ? Style.Dark : Style.ButtonText);
        return activated;
    }

    public bool Toggle(string label, Rect rect, ref bool value, float textSize = 24, string? id = null)
    {
        var (focused, activated) = Interact(id ?? label, rect, true);
        if (activated) value = !value;
        float box = rect.Height * 0.7f;
        var boxRect = new Rect(rect.X, rect.Y + (rect.Height - box) / 2, box, box);
        FocusRing(boxRect, Px(5));
        Overlay.RoundedRectangle(boxRect, Px(5), Style.Button);
        if (value) Tick(boxRect, Style.ButtonText);
        Label(label, new Vector2(boxRect.Right + Px(12), rect.Y + (rect.Height - _text.LineHeight(FontStyle.Regular, Px(textSize))) / 2), textSize);
        return activated;
    }

    // Uses up this frame's move: focus has gone where it should, and no widget is to step with it too.
    public void Spend() => Navigation = Navigation with { Move = null };

    // Undoes this frame's navigation and leaves nothing to be activated: while a binding is being captured, the
    // key or button pressed for it must do nothing else.
    public void Hold()
    {
        _focus = FocusBefore;
        Navigation = default;
        Interactive = false;
    }

    // A button showing symbols (a controller's own, for one of its buttons) instead of a label, or `text` when
    // there are none.
    public bool SymbolButton(string id, Rect rect, IReadOnlyList<string> symbols, string text, bool enabled = true, bool translate = true)
    {
        var (focused, activated) = Interact(id, rect, enabled);
        float radius = Px(5);
        FocusRing(rect, radius);
        Overlay.RoundedRectangle(rect, radius, enabled ? Style.Button : Style.Disabled);
        Vector4 color = enabled ? Style.ButtonText : Style.DisabledText;
        float size = rect.Height * 0.6f, gap = Px(10);
        float x = rect.Centre.X - (symbols.Count * size + (symbols.Count - 1) * gap) / 2 + size / 2;
        bool drawn = symbols.Count > 0;
        foreach (string symbol in symbols)
        {
            drawn &= _text.DrawSymbol(Overlay, symbol, new Vector2(x, rect.Centre.Y), size, color);
            x += size + gap;
        }
        if (!drawn) Label(text, rect, 22, color, translate: translate);
        return activated;
    }

    // A web link: text underlined, activated like a button.
    public bool Link(string text, Rect rect, float textSize = 24)
    {
        var (focused, activated) = Interact(text, rect, true);
        FocusRing(rect, Px(5));
        float width = _text.Measure(text, FontStyle.Regular, Px(textSize));
        float height = _text.LineHeight(FontStyle.Regular, Px(textSize));
        var at = new Vector2(rect.X + (rect.Width - width) / 2, rect.Y + (rect.Height - height) / 2);
        Label(text, at, textSize);
        Overlay.Rectangle(new Rect(at.X, at.Y + height * 0.92f, width, MathF.Max(1, Px(1.5f))), TextColor);
        return activated;
    }

    // A check mark across a box: two strokes, short down and long up.
    private void Tick(Rect box, Vector4 color)
    {
        float w = box.Width;
        Vector2 a = new(box.X + w * 0.24f, box.Y + w * 0.52f), b = new(box.X + w * 0.43f, box.Y + w * 0.72f), c = new(box.X + w * 0.78f, box.Y + w * 0.28f);
        Stroke(a, b, w * 0.13f, color);
        Stroke(b, c, w * 0.13f, color);
    }

    private void Stroke(Vector2 from, Vector2 to, float thickness, Vector4 color)
    {
        Vector2 along = Vector2.Normalize(to - from);
        Vector2 side = new Vector2(-along.Y, along.X) * thickness / 2;
        from -= along * thickness / 2;
        to += along * thickness / 2;
        Overlay.Triangle(from - side, to - side, to + side, color);
        Overlay.Triangle(from - side, to + side, from + side, color);
    }

    // A switch with a slider beside it on one row (music on or off and its volume): one stop for focus, where
    // confirm flips the switch and left and right move the slider in tenths. The mouse flips the switch on the
    // box and its label, and drags the slider on its track. The slider can't move while the switch is off.
    public (bool Switched, bool Moved) ToggleSlider(string label, Rect row, Rect track, ref bool on, ref double value, float textSize = 24)
    {
        var (focused, _) = Interact(label, row, true);
        _sliders.Add(label);
        var toggleArea = new Rect(row.X, row.Y, track.X - row.X - Px(8), row.Height);
        bool switched = (focused && Navigation.Confirm)
                        || (_dragging == null && Input.MouseReleased(MouseButton.Left) && toggleArea.Contains(Input.MousePosition));
        if (switched) on = !on;

        float box = row.Height * 0.7f;
        var boxRect = new Rect(row.X, row.Y + (row.Height - box) / 2, box, box);
        FocusRing(boxRect, Px(5));
        Overlay.RoundedRectangle(boxRect, Px(5), Style.Button);
        if (on) Tick(boxRect, Style.ButtonText);
        Label(label, new Rect(boxRect.Right + Px(12), row.Y, track.X - boxRect.Right - Px(20), row.Height), textSize, align: Align.Left);

        double before = value;
        if (on)
        {
            // Pressed on the track, it follows the mouse until the button is let go, wherever the mouse goes, so
            // both ends are easy to reach.
            if (Input.MousePressed(MouseButton.Left) && track.Inset(-Px(8)).Contains(Input.MousePosition)) _dragging = label;
            if (_dragging == label)
            {
                value = Math.Clamp((Input.MousePosition.X - track.X) / track.Width, 0, 1);
                if (!Input.MouseDown(MouseButton.Left)) _dragging = null;
            }
            if (focused && Navigation.Move == Direction.Left) value = Math.Max(0, Math.Round(value * 10 - 1) / 10);
            if (focused && Navigation.Move == Direction.Right) value = Math.Min(1, Math.Round(value * 10 + 1) / 10);
        }
        Overlay.RoundedRectangle(track, track.Height / 2, Style.Track);
        Overlay.RoundedRectangle(new Rect(track.X, track.Y, MathF.Max(track.Height, track.Width * (float) value), track.Height), track.Height / 2,
            on ? Style.Accent : Style.Disabled);
        return (switched, Math.Abs(before - value) > 1e-9);
    }

    // One of `count` choices, shown as `shown(index)` in a box at the row's left end with the label after it:
    // left and right step through them while the row has focus (and do not move focus away), a click on the box
    // steps forward. Returns whether the choice changed.
    public bool Choice(string label, Rect row, float boxWidth, ref int index, int count, Func<int, string> shown, float textSize = 24)
    {
        var (focused, activated) = Interact(label, row, true);
        _sliders.Add(label);
        int before = index;
        var box = new Rect(row.X, row.Y, boxWidth, row.Height);
        if (focused && Navigation.Move == Direction.Left) index = (index + count - 1) % count;
        if (focused && Navigation.Move == Direction.Right) index = (index + 1) % count;
        if (activated) index = (index + 1) % count;
        Label(label, new Rect(box.Right + Px(12), row.Y, row.Width - boxWidth - Px(12), row.Height), textSize, align: Align.Left);
        float radius = Px(5);
        FocusRing(box, radius);
        Overlay.RoundedRectangle(box, radius, Style.Button);
        float arrow = Px(28);
        Label("‹", new Rect(box.X, box.Y, arrow, box.Height), textSize, Style.ButtonText);
        Label("›", new Rect(box.Right - arrow, box.Y, arrow, box.Height), textSize, Style.ButtonText);
        Label(shown(index), new Rect(box.X + arrow, box.Y, box.Width - 2 * arrow, box.Height), textSize - 2, Style.ButtonText);
        return index != before;
    }

    // A panel behind a group of widgets, outlined all round; `under` puts it beneath the 3D scene.
    public void Panel(Rect rect, bool under = false)
    {
        float radius = Px(5);
        Overlay target = under ? Underlay : Overlay;
        target.RoundedRectangle(rect, radius, Dark ? Palette.Hex(0x4a4a4a) : Style.Panel);
        target.RoundedOutline(rect, radius, Px(2.5f), Style.Dark);
    }
}
