using System;
using Cubicolor.Simulation.Input;

namespace Cubicolor.Platform.Linux;

// The keyboard's evdev codes (linux/input-event-codes.h), which name physical keys whatever the layout, translated
// to Key; an X11 key event's keycode is the evdev code plus 8. And the label the active layout puts on a key, for
// the controls menu.
internal static class LinuxKeys
{
    // evdev code → Key. Unknown where a code names no key.
    private static readonly Key[] Codes = Table(
        (1, Key.Escape), (2, Key.Alpha1), (3, Key.Alpha2), (4, Key.Alpha3), (5, Key.Alpha4), (6, Key.Alpha5), (7, Key.Alpha6),
        (8, Key.Alpha7), (9, Key.Alpha8), (10, Key.Alpha9), (11, Key.Alpha0), (12, Key.Minus), (13, Key.Equals), (14, Key.Backspace),
        (15, Key.Tab), (16, Key.Q), (17, Key.W), (18, Key.E), (19, Key.R), (20, Key.T), (21, Key.Y), (22, Key.U), (23, Key.I),
        (24, Key.O), (25, Key.P), (26, Key.Leftbracket), (27, Key.Rightbracket), (28, Key.Return), (29, Key.LCtrl), (30, Key.A),
        (31, Key.S), (32, Key.D), (33, Key.F), (34, Key.G), (35, Key.H), (36, Key.J), (37, Key.K), (38, Key.L), (39, Key.Semicolon),
        (40, Key.Apostrophe), (41, Key.Grave), (42, Key.LShift), (43, Key.Backslash), (44, Key.Z), (45, Key.X), (46, Key.C),
        (47, Key.V), (48, Key.B), (49, Key.N), (50, Key.M), (51, Key.Comma), (52, Key.Period), (53, Key.Slash), (54, Key.RShift),
        (55, Key.KpMultiply), (56, Key.LAlt), (57, Key.Space), (58, Key.Capslock), (59, Key.F1), (60, Key.F2), (61, Key.F3),
        (62, Key.F4), (63, Key.F5), (64, Key.F6), (65, Key.F7), (66, Key.F8), (67, Key.F9), (68, Key.F10), (69, Key.NumLockClear),
        (70, Key.Scrolllock), (71, Key.Kp7), (72, Key.Kp8), (73, Key.Kp9), (74, Key.KpMinus), (75, Key.Kp4), (76, Key.Kp5),
        (77, Key.Kp6), (78, Key.KpPlus), (79, Key.Kp1), (80, Key.Kp2), (81, Key.Kp3), (82, Key.Kp0), (83, Key.KpPeriod),
        (86, Key.NonUsBackSlash), (87, Key.F11), (88, Key.F12), (89, Key.International1), (96, Key.KpEnter), (97, Key.RCtrl),
        (98, Key.KpDivide), (99, Key.Printscreen), (100, Key.RAlt), (102, Key.Home), (103, Key.Up), (104, Key.Pageup), (105, Key.Left),
        (106, Key.Right), (107, Key.End), (108, Key.Down), (109, Key.Pagedown), (110, Key.Insert), (111, Key.Delete), (113, Key.Mute),
        (114, Key.VolumeDown), (115, Key.VolumeUp), (116, Key.Power), (117, Key.KpEquals), (119, Key.Pause), (121, Key.KpComma),
        (122, Key.Lang1), (123, Key.Lang2), (124, Key.International3), (125, Key.LGUI), (126, Key.RGUI), (127, Key.Application),
        (183, Key.F13), (184, Key.F14), (185, Key.F15), (186, Key.F16), (187, Key.F17), (188, Key.F18), (189, Key.F19),
        (190, Key.F20), (191, Key.F21), (192, Key.F22), (193, Key.F23), (194, Key.F24));

    private static Key[] Table(params (int Code, Key Key)[] entries)
    {
        var table = new Key[256];
        foreach (var (code, key) in entries) table[code] = key;
        return table;
    }

    // The physical key of an X11 key event's keycode.
    public static Key FromKeycode(int keycode) => keycode - 8 is var code and >= 0 and < 256 ? Codes[code] : Key.Unknown;

    // The X11 keycode of a Key; null for none.
    public static int? ToKeycode(Key key)
    {
        if (key == Key.Unknown) return null;
        int code = Array.IndexOf(Codes, key);
        return code > 0 ? code + 8 : null;
    }

    // What the active layout prints on a key (by its X11 keycode), unshifted, or null: set once there is a display to
    // ask (X11Window). Headless runs have none and name keys as a US keyboard prints them.
    public static Func<int, string?>? Layout { get; set; }

    // The key's label for the controls menu: the character the active layout puts on a printing key (upper case, so
    // "Z" on a German board where the US one has Y), else its name as a keyboard prints it.
    public static string Name(Key key)
    {
        string? fixedName = key switch
        {
            Key.Return => "Enter", Key.KpEnter => "Num Enter", Key.Escape => "Esc", Key.Backspace => "Backspace", Key.Tab => "Tab",
            Key.Space => "Space", Key.Delete => "Delete", Key.Insert => "Insert", Key.Capslock => "Caps Lock",
            Key.LCtrl => "Left Ctrl", Key.RCtrl => "Right Ctrl", Key.LShift => "Left Shift", Key.RShift => "Right Shift",
            Key.LAlt => "Alt", Key.RAlt => "Alt Gr", Key.LGUI => "Left Super", Key.RGUI => "Right Super",
            Key.Application => "Menu", Key.Up => "Up", Key.Down => "Down", Key.Left => "Left", Key.Right => "Right",
            Key.Home => "Home", Key.End => "End", Key.Pageup => "Page Up", Key.Pagedown => "Page Down",
            Key.Printscreen => "Print Screen", Key.Scrolllock => "Scroll Lock", Key.Pause => "Pause", Key.NumLockClear => "Num Lock",
            _ => null,
        };
        if (fixedName is not null) return fixedName;
        if (key is >= Key.F1 and <= Key.F12) return $"F{key - Key.F1 + 1}";
        if (key is >= Key.F13 and <= Key.F24) return $"F{key - Key.F13 + 13}";
        if (key is >= Key.Kp1 and <= Key.Kp0) return "Num " + (key == Key.Kp0 ? 0 : key - Key.Kp1 + 1);
        string? printed = ToKeycode(key) is int keycode ? Layout?.Invoke(keycode) ?? UsLayout(key) : null;
        return string.IsNullOrWhiteSpace(printed) ? key.ToString() : printed.ToUpperInvariant();
    }

    private static string? UsLayout(Key key) => key switch
    {
        >= Key.A and <= Key.Z => key.ToString(),
        >= Key.Alpha1 and <= Key.Alpha9 => ((char) ('1' + (key - Key.Alpha1))).ToString(),
        Key.Alpha0 => "0", Key.Minus => "-", Key.Equals => "=", Key.Leftbracket => "[", Key.Rightbracket => "]", Key.Backslash => "\\",
        Key.Semicolon => ";", Key.Apostrophe => "'", Key.Grave => "`", Key.Comma => ",", Key.Period => ".", Key.Slash => "/",
        _ => null,
    };
}
