using System;
using System.Collections.Generic;
using System.IO;
using Cubicolor.Render;
using Cubicolor.Simulation.Input;

namespace Cubicolor.Platform.Linux;

// The kind of controller, by whose maker its buttons are marked: Xbox letters (and every pad that copies them),
// PlayStation shapes, or Nintendo letters in the other positions.
internal enum PadFamily { Xbox, PlayStation, Nintendo }

// The controls screen's symbols on Linux: controller buttons and the keycaps' arrows from PromptFont, which ships in
// assets/fonts, as no icon font is on every desktop. Its glyphs are named here by PromptFont's own names for them.
// Unlike XInput, evdev says who made a pad, so its symbols follow it: a PlayStation pad shows its shapes.
internal static class PromptSymbols
{
    public const string FontFile = "PromptFont.ttf";

    private static readonly Dictionary<string, char> Glyphs = new()
    {
        ["xbox-a"] = '⇓', ["xbox-b"] = '⇒', ["xbox-x"] = '⇐', ["xbox-y"] = '⇑',
        ["xbox-left-shoulder"] = '↘', ["xbox-right-shoulder"] = '↙', ["xbox-menu"] = '⇻', ["xbox-view"] = '⇺',
        ["sony-a"] = '⇣', ["sony-b"] = '⇢', ["sony-x"] = '⇠', ["sony-y"] = '⇡',
        ["sony-left-shoulder"] = '↰', ["sony-right-shoulder"] = '↱',
        ["sony-dualsense-options"] = '∈', ["sony-dualsense-share"] = '∆',
        ["nintendo-left-shoulder"] = '↜', ["nintendo-right-shoulder"] = '↝', ["nintendo-plus"] = '⇾', ["nintendo-minus"] = '⇽',
        ["dpad-up"] = '↟', ["dpad-down"] = '↡', ["dpad-left"] = '↞', ["dpad-right"] = '↠',
        ["icon-arrow-up"] = '↑', ["icon-arrow-down"] = '↓', ["icon-arrow-left"] = '←', ["icon-arrow-right"] = '→',
    };

    // A controller button's symbol. The D-pad's is the same for every pad: PromptFont's Xbox D-pad marks the arm by a
    // notch too small to see at a button's size, its plain one fills the arm.
    public static IReadOnlyList<string> For(GamepadButtons button, PadFamily family)
    {
        string? name = (family, button) switch
        {
            (_, GamepadButtons.Up) => "dpad-up",
            (_, GamepadButtons.Down) => "dpad-down",
            (_, GamepadButtons.Left) => "dpad-left",
            (_, GamepadButtons.Right) => "dpad-right",

            (PadFamily.PlayStation, GamepadButtons.South) => "sony-a",   // cross
            (PadFamily.PlayStation, GamepadButtons.East) => "sony-b",    // circle
            (PadFamily.PlayStation, GamepadButtons.West) => "sony-x",    // square
            (PadFamily.PlayStation, GamepadButtons.North) => "sony-y",   // triangle
            (PadFamily.PlayStation, GamepadButtons.LeftShoulder) => "sony-left-shoulder",
            (PadFamily.PlayStation, GamepadButtons.RightShoulder) => "sony-right-shoulder",
            (PadFamily.PlayStation, GamepadButtons.Menu) => "sony-dualsense-options",
            (PadFamily.PlayStation, GamepadButtons.Options) => "sony-dualsense-share",

            // Nintendo's letters sit where Xbox's mirror: B south, A east, Y west, X north.
            (PadFamily.Nintendo, GamepadButtons.South) => "xbox-b",
            (PadFamily.Nintendo, GamepadButtons.East) => "xbox-a",
            (PadFamily.Nintendo, GamepadButtons.West) => "xbox-y",
            (PadFamily.Nintendo, GamepadButtons.North) => "xbox-x",
            (PadFamily.Nintendo, GamepadButtons.LeftShoulder) => "nintendo-left-shoulder",
            (PadFamily.Nintendo, GamepadButtons.RightShoulder) => "nintendo-right-shoulder",
            (PadFamily.Nintendo, GamepadButtons.Menu) => "nintendo-plus",
            (PadFamily.Nintendo, GamepadButtons.Options) => "nintendo-minus",

            (_, GamepadButtons.South) => "xbox-a",
            (_, GamepadButtons.East) => "xbox-b",
            (_, GamepadButtons.West) => "xbox-x",
            (_, GamepadButtons.North) => "xbox-y",
            (_, GamepadButtons.LeftShoulder) => "xbox-left-shoulder",
            (_, GamepadButtons.RightShoulder) => "xbox-right-shoulder",
            (_, GamepadButtons.Menu) => "xbox-menu",
            (_, GamepadButtons.Options) => "xbox-view",
            _ => null,
        };
        return name != null ? [name] : [];
    }

    // The symbol of an arrow key, the plain arrow its keycap shows; null for the rest, named in text. PromptFont draws
    // Return, Tab, Shift and the like only as whole keycaps, which would sit as a keycap in a keycap on the button.
    public static string? For(Key key) => key switch
    {
        Key.Up => "icon-arrow-up",
        Key.Down => "icon-arrow-down",
        Key.Left => "icon-arrow-left",
        Key.Right => "icon-arrow-right",
        _ => null,
    };

    // The symbol `name`, `pixels` high (an arrow a little less), cropped to its ink; null for an unknown name or a
    // missing font. SF Symbols and Segoe's icons fill most of their size; PromptFont's ink is a varying part of its em,
    // so the glyph is measured once and drawn again at the size that gives it that height.
    public static GlyphInk? Rasterize(string fonts, string name, float pixels)
    {
        string path = Path.Combine(fonts, FontFile);
        if (!Glyphs.TryGetValue(name, out char character) || !File.Exists(path)) return null;
        float height = name.StartsWith("icon-arrow-", StringComparison.Ordinal) ? pixels * 0.75f : pixels;
        GlyphInk? measured = Ink(path, character, pixels);
        return measured == null ? null : Ink(path, character, pixels * height / measured.Height);
    }

    private static GlyphInk? Ink(string path, char character, float pixels)
    {
        using var face = new FreeTypeFont(path, pixels);
        ushort glyph = face.GlyphFor(character);
        return glyph == 0 ? null : face.Rasterize(glyph);
    }
}
