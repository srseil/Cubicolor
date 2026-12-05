using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using Cubicolor.Utilities;

namespace Cubicolor.Platform.Linux;

// Game controllers through evdev (/dev/input/event*, which the desktop opens to the user at the seat for anything
// udev calls a joystick). A device is a pad when it has the south face button and a left stick. Polled once a frame;
// new devices are looked for every two seconds.
//
// One controller is read, as with XInput: the last one used, else the first. Under Steam, Steam Input presents every
// pad as a virtual Xbox pad and says which real ones it stands in for (SDL_GAMECONTROLLER_IGNORE_DEVICES), so those
// are left out rather than read twice.
//
// The kernel's face-button codes name positions (BTN_SOUTH, BTN_EAST, ...), but the Xbox driver, and Steam's virtual
// pad after it, report X and Y as BTN_NORTH and BTN_WEST; the PlayStation and Nintendo drivers follow the positions.
internal sealed unsafe partial class EvdevPads : IDisposable
{
    private const ushort EvKey = 0x01, EvAbs = 0x03;
    private const int BtnSouth = 0x130, BtnEast = 0x131, BtnNorth = 0x133, BtnWest = 0x134, BtnTl = 0x136, BtnTr = 0x137,
        BtnSelect = 0x13a, BtnStart = 0x13b, BtnDpadUp = 0x220, BtnDpadDown = 0x221, BtnDpadLeft = 0x222, BtnDpadRight = 0x223;
    private const int AbsX = 0x00, AbsY = 0x01, AbsHat0X = 0x10, AbsHat0Y = 0x11;
    private const ushort Sony = 0x054c, Nintendo = 0x057e;

    private sealed class Pad(string path, int fd, string name, PadFamily family, Axis x, Axis y)
    {
        public string Path { get; } = path;
        public int Fd { get; } = fd;
        public string Name { get; } = name;
        public PadFamily Family { get; } = family;
        public bool Positional => Family != PadFamily.Xbox;   // face buttons by position (PlayStation, Nintendo), not Xbox letters
        public (int Min, int Max) RangeX { get; } = (x.Min, x.Max);
        public (int Min, int Max) RangeY { get; } = (y.Min, y.Max);
        public GamepadButtons Buttons;
        public int HatX, HatY;
        // Where the stick is when the pad is opened, not 0: for a stick from 0 to 65535 that would be pushed to a corner.
        public int StickX = x.Value, StickY = y.Value;
    }

    private readonly List<Pad> _pads = [];
    private readonly HashSet<string> _skipped = [];   // devices looked at that aren't pads, or are ignored
    private readonly HashSet<(ushort, ushort)> _ignored;
    private long _nextScan;
    private Pad? _current;
    private string? _announced = "";
    private GamepadButtons _previous;

    public EvdevPads() => _ignored = IgnoredDevices(Environment.GetEnvironmentVariable("SDL_GAMECONTROLLER_IGNORE_DEVICES"));

    // "0x045e/0x028e,0x054c/0x0ce6": the vendor and product IDs of the pads Steam Input stands in for.
    public static HashSet<(ushort, ushort)> IgnoredDevices(string? list)
    {
        var devices = new HashSet<(ushort, ushort)>();
        foreach (string entry in (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] ids = entry.Split('/');
            if (ids.Length == 2 && TryHex(ids[0], out ushort vendor) && TryHex(ids[1], out ushort product)) devices.Add((vendor, product));
        }
        return devices;

        static bool TryHex(string text, out ushort value) =>
            ushort.TryParse(text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text,
                System.Globalization.NumberStyles.HexNumber, null, out value);
    }

    // Who made the pad in use, by whose marks its buttons are shown; Xbox's without one. Steam Input's virtual pad
    // is an Xbox pad, whatever it stands in for.
    public PadFamily Family => _current?.Family ?? PadFamily.Xbox;

    public GamepadState Read()
    {
        long now = Environment.TickCount64;
        if (now >= _nextScan)
        {
            _nextScan = now + 2000;
            Scan();
        }
        foreach (Pad pad in _pads.ToArray()) Drain(pad);
        if (_current == null && _pads.Count > 0) _current = _pads[0];
        if (_current?.Name != _announced)
        {
            _announced = _current?.Name;
            Log.Info(_current == null ? "Game controller: none" : $"Game controller: {_current.Name}");
        }
        if (_current == null)
        {
            _previous = GamepadButtons.None;
            return GamepadState.None;
        }

        Pad p = _current;
        GamepadButtons held = p.Buttons;
        if (p.HatY < 0) held |= GamepadButtons.Up;
        if (p.HatY > 0) held |= GamepadButtons.Down;
        if (p.HatX < 0) held |= GamepadButtons.Left;
        if (p.HatX > 0) held |= GamepadButtons.Right;
        // evdev's y grows downwards; the stick's up is positive.
        held |= GamepadState.StickButtons(new Vector2(Normalize(p.StickX, p.RangeX), -Normalize(p.StickY, p.RangeY)));
        GamepadButtons pressed = held & ~_previous;
        _previous = held;
        return new GamepadState(held, pressed) { Connected = true };
    }

    private static float Normalize(int value, (int Min, int Max) range) =>
        range.Max <= range.Min ? 0 : Math.Clamp((value - range.Min) * 2f / (range.Max - range.Min) - 1, -1, 1);

    private void Scan()
    {
        string[] devices;
        try
        {
            devices = Directory.GetFiles("/dev/input", "event*");
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        foreach (string path in devices)
        {
            if (_skipped.Contains(path) || _pads.Exists(p => p.Path == path)) continue;
            Pad? pad = Open(path);
            if (pad == null) continue;
            _pads.Add(pad);
            Log.Info($"Game controller connected: {pad.Name}");
        }
    }

    private Pad? Open(string path)
    {
        int fd = open(path, 0x800 /* O_RDONLY | O_NONBLOCK */ | 0x80000 /* O_CLOEXEC */);
        if (fd < 0)
        {
            // Not ours to read (a keyboard, unless the user is in the input group): never a pad, not looked at again.
            _skipped.Add(path);
            return null;
        }
        byte* keys = stackalloc byte[0x300 / 8];
        byte* axes = stackalloc byte[0x40 / 8];
        new Span<byte>(keys, 0x300 / 8).Clear();
        new Span<byte>(axes, 0x40 / 8).Clear();
        ushort* id = stackalloc ushort[4];   // input_id: bus, vendor, product, version
        bool pad = ioctl(fd, Ioc(0x20 + EvKey, 0x300 / 8), keys) >= 0 && ioctl(fd, Ioc(0x20 + EvAbs, 0x40 / 8), axes) >= 0
                   && Has(keys, BtnSouth) && Has(axes, AbsX) && Has(axes, AbsY) && ioctl(fd, Ioc(0x02, 8), id) >= 0;
        if (!pad || _ignored.Contains((id[1], id[2])))
        {
            close(fd);
            _skipped.Add(path);
            return null;
        }
        byte* name = stackalloc byte[128];
        new Span<byte>(name, 128).Clear();
        ioctl(fd, Ioc(0x06, 127), name);
        PadFamily family = id[1] switch { Sony => PadFamily.PlayStation, Nintendo => PadFamily.Nintendo, _ => PadFamily.Xbox };
        return new Pad(path, fd, Marshal.PtrToStringUTF8((IntPtr) name) ?? "?", family, Range(fd, AbsX), Range(fd, AbsY));
    }

    private static bool Has(byte* bits, int code) => (bits[code / 8] & (1 << (code % 8))) != 0;

    // _IOC(_IOC_READ, 'E', number, size)
    private static nuint Ioc(int number, int size) => (nuint) (2u << 30 | (uint) size << 16 | 'E' << 8 | (uint) number);

    private readonly record struct Axis(int Value, int Min, int Max);

    private static Axis Range(int fd, int axis)
    {
        int* info = stackalloc int[6];   // input_absinfo: value, minimum, maximum, fuzz, flat, resolution
        return ioctl(fd, Ioc(0x40 + axis, 24), info) >= 0 ? new Axis(info[0], info[1], info[2]) : new Axis(0, -32768, 32767);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputEvent
    {
        public long Seconds, Microseconds;
        public ushort Type, Code;
        public int Value;
    }

    // Everything the pad sent since the last frame.
    private void Drain(Pad pad)
    {
        InputEvent* events = stackalloc InputEvent[64];
        while (true)
        {
            nint bytes = read(pad.Fd, events, (nuint) (64 * sizeof(InputEvent)));
            if (bytes < 0)
            {
                if (Marshal.GetLastPInvokeError() == 11 /* EAGAIN */) return;
                // Unplugged (ENODEV), or gone some other way.
                close(pad.Fd);
                _pads.Remove(pad);
                if (_current == pad) _current = null;
                Log.Info($"Game controller disconnected: {pad.Name}");
                return;
            }
            int count = (int) bytes / sizeof(InputEvent);
            for (int i = 0; i < count; i++) Apply(pad, events[i]);
            if (count < 64) return;
        }
    }

    private void Apply(Pad pad, InputEvent e)
    {
        if (e.Type == EvKey)
        {
            GamepadButtons button = e.Code switch
            {
                BtnSouth => GamepadButtons.South,
                BtnEast => GamepadButtons.East,
                BtnNorth => pad.Positional ? GamepadButtons.North : GamepadButtons.West,
                BtnWest => pad.Positional ? GamepadButtons.West : GamepadButtons.North,
                BtnTl => GamepadButtons.LeftShoulder,
                BtnTr => GamepadButtons.RightShoulder,
                BtnSelect => GamepadButtons.Options,
                BtnStart => GamepadButtons.Menu,
                BtnDpadUp => GamepadButtons.Up,
                BtnDpadDown => GamepadButtons.Down,
                BtnDpadLeft => GamepadButtons.Left,
                BtnDpadRight => GamepadButtons.Right,
                _ => GamepadButtons.None,
            };
            if (button == GamepadButtons.None) return;
            if (e.Value != 0) pad.Buttons |= button;
            else pad.Buttons &= ~button;
            if (e.Value == 1) Use(pad);
        }
        else if (e.Type == EvAbs)
        {
            switch (e.Code)
            {
                case AbsX: pad.StickX = e.Value; break;
                case AbsY: pad.StickY = e.Value; break;
                case AbsHat0X: pad.HatX = e.Value; if (e.Value != 0) Use(pad); break;
                case AbsHat0Y: pad.HatY = e.Value; if (e.Value != 0) Use(pad); break;
            }
        }
    }

    // A button pressed on it: it is the one in use.
    private void Use(Pad pad) => _current = pad;

    public void Dispose()
    {
        foreach (Pad pad in _pads) close(pad.Fd);
        _pads.Clear();
    }

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int open(string path, int flags);
    [LibraryImport("libc", SetLastError = true)] private static partial nint read(int fd, void* buffer, nuint count);
    [LibraryImport("libc")] private static partial int close(int fd);
    [LibraryImport("libc", SetLastError = true)] private static partial int ioctl(int fd, nuint request, void* argument);
}
