using System;
using System.Collections.Generic;
using System.IO;
using Cubicolor.Render;
using Cubicolor.Simulation.Input;

namespace Cubicolor.Platform.Windows;

// The controls screen's symbols on Windows: the Xbox buttons and the keycaps' arrows, from the icon font Windows
// draws its own with (Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on 10; the same code points in both),
// as SF Symbols are on macOS. XInput only knows the Xbox layout, so its buttons are always named in it.
internal static class SegoeSymbols
{
    private static readonly string Fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
    private static readonly string? FontPath = Array.Find([Path.Combine(Fonts, "SegoeIcons.ttf"), Path.Combine(Fonts, "segmdl2.ttf")], File.Exists);

    // A symbol's characters: one glyph, or for a D-pad direction the cross and the arrow beside it, as the font
    // has no single glyph for one arm.
    private static readonly Dictionary<string, string> Glyphs = new()
    {
        ["button.a"] = "", ["button.b"] = "", ["button.y"] = "", ["button.x"] = "",
        ["bumper.left"] = "", ["bumper.right"] = "", ["button.menu"] = "", ["button.view"] = "",
        ["dpad.up"] = "", ["dpad.down"] = "", ["dpad.left"] = "", ["dpad.right"] = "",
        ["arrow.up"] = "", ["arrow.down"] = "", ["arrow.left"] = "", ["arrow.right"] = "",
        ["return"] = "", ["backspace"] = "", ["tab"] = "", ["shift"] = "", ["capslock"] = "",
    };

    private static readonly Dictionary<GamepadButtons, string> Buttons = new()
    {
        [GamepadButtons.South] = "button.a", [GamepadButtons.East] = "button.b",
        [GamepadButtons.West] = "button.x", [GamepadButtons.North] = "button.y",
        [GamepadButtons.LeftShoulder] = "bumper.left", [GamepadButtons.RightShoulder] = "bumper.right",
        [GamepadButtons.Menu] = "button.menu", [GamepadButtons.Options] = "button.view",
        [GamepadButtons.Up] = "dpad.up", [GamepadButtons.Down] = "dpad.down",
        [GamepadButtons.Left] = "dpad.left", [GamepadButtons.Right] = "dpad.right",
    };

    public static IReadOnlyList<string> For(GamepadButtons button) => Buttons.TryGetValue(button, out string? name) ? [name] : [];

    // The symbol of a key whose keycap shows one rather than a word; null for the rest, named in text.
    public static string? For(Key key) => key switch
    {
        Key.Up => "arrow.up",
        Key.Down => "arrow.down",
        Key.Left => "arrow.left",
        Key.Right => "arrow.right",
        Key.Return or Key.KpEnter => "return",
        Key.Backspace => "backspace",
        Key.Tab => "tab",
        Key.LShift or Key.RShift => "shift",
        Key.Capslock => "capslock",
        _ => null,
    };

    // The symbol `name` at `pixels` (the font's size), cropped to its ink; null for an unknown name or a Windows
    // without the font. For a D-pad direction the font's cross, drawn smaller than its buttons, is set a quarter larger,
    // and the arrow at half the size beside it.
    public static GlyphInk? Rasterize(string name, float pixels)
    {
        if (FontPath == null || !Glyphs.TryGetValue(name, out string? characters)) return null;
        GlyphInk? first = Ink(characters[0], characters.Length == 1 ? pixels : pixels * 1.25f);
        if (first == null || characters.Length == 1) return first;
        GlyphInk? second = Ink(characters[1], pixels * 0.6f);
        if (second == null) return first;
        int gap = Math.Max(1, (int) MathF.Round(pixels * 0.12f));
        int width = first.Width + gap + second.Width, height = Math.Max(first.Height, second.Height);
        var coverage = new byte[width * height];
        Blit(first, 0, (height - first.Height) / 2);
        Blit(second, first.Width + gap, (height - second.Height) / 2);
        return new GlyphInk(width, height, coverage, 0, height);

        void Blit(GlyphInk ink, int left, int top)
        {
            for (int y = 0; y < ink.Height; y++)
                ink.Coverage.AsSpan(y * ink.Width, ink.Width).CopyTo(coverage.AsSpan((top + y) * width + left));
        }
    }

    private static GlyphInk? Ink(char character, float pixels)
    {
        using var face = new DirectWriteFont(FontPath!, pixels);
        ushort glyph = face.GlyphFor(character);
        return glyph == 0 ? null : face.Rasterize(glyph);
    }
}
