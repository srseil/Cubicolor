using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Cubicolor.Utilities;
using static Cubicolor.Platform.Linux.X11;

namespace Cubicolor.Platform.Linux;

// The game's window: a plain X11 window the Vulkan swap chain draws into, resizable, and fullscreen through the window
// manager (_NET_WM_STATE_FULLSCREEN: nothing changes the display mode). Under Wayland it is an XWayland window. The
// client area is in pixels; Width and Height are those divided by the desktop's scale, which X11 says through the
// resource database's Xft.dpi (192 at 200%), as GTK and Qt read it.
internal sealed unsafe class X11Window : IWindow
{
    public IntPtr Display { get; }
    public nuint Handle { get; }

    // The client area in pixels, which is what the renderer draws.
    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }

    public int Width => Math.Max(1, (int) MathF.Round(PixelWidth / PixelDensity));
    public int Height => Math.Max(1, (int) MathF.Round(PixelHeight / PixelDensity));
    public float PixelDensity { get; }
    public bool CloseRequested { get; private set; }
    public bool IsFocused { get; private set; }
    public bool IsVisible => _mapped && !_obscured;
    public bool IsFullscreen { get; private set; }

    // Sees every event the window gets (LinuxInput); set once, after construction.
    public Action<IntPtr>? Observe { get; set; }

    private readonly nuint _deleteWindow, _netWmState, _netWmStateFullscreen, _cursor;
    private readonly int _connection;
    private bool _mapped, _obscured;
    // The monitor's area the window filled as it left fullscreen, until the window manager has put it back.
    private (int X, int Y, int Width, int Height)? _leftFullscreen;

    private const int MinWidth = 480, MinHeight = 360;

    // `show` false keeps the window unmapped, for tests that must not put a window on the screen.
    public X11Window(int width, int height, string title, string? iconPath, bool show = true)
    {
        // Vulkan's driver may talk to the display from its own threads.
        XInitThreads();
        Display = XOpenDisplay(null);
        if (Display == IntPtr.Zero) throw new InvalidOperationException("No X11 display (is DISPLAY set? Under Wayland, XWayland gives one)");
        _connection = XConnectionNumber(Display);
        PixelDensity = Scale(Display);
        int screen = XDefaultScreen(Display);
        nuint root = XRootWindow(Display, screen);
        int w = (int) MathF.Round(width * PixelDensity), h = (int) MathF.Round(height * PixelDensity);
        Handle = XCreateSimpleWindow(Display, root, 0, 0, (uint) w, (uint) h, 0, 0, XBlackPixel(Display, screen));
        if (Handle == 0) throw new InvalidOperationException("XCreateSimpleWindow failed");
        // No background: X would fill the window with it at every step of a resize, before the frame for the new size is
        // drawn, and the window would flicker black.
        XSetWindowBackgroundPixmap(Display, Handle, 0 /* None */);
        (PixelWidth, PixelHeight) = (w, h);
        XSelectInput(Display, Handle, KeyPressMask | KeyReleaseMask | ButtonPressMask | ButtonReleaseMask | EnterWindowMask | LeaveWindowMask
                                      | PointerMotionMask | VisibilityChangeMask | StructureNotifyMask | FocusChangeMask);

        // The close button asks; it doesn't kill the connection.
        _deleteWindow = XInternAtom(Display, "WM_DELETE_WINDOW", 0);
        nuint protocols = _deleteWindow;
        XSetWMProtocols(Display, Handle, &protocols, 1);
        _netWmState = XInternAtom(Display, "_NET_WM_STATE", 0);
        _netWmStateFullscreen = XInternAtom(Display, "_NET_WM_STATE_FULLSCREEN", 0);

        // The title in UTF-8 for today's window managers, and in Latin-1 for the old ones.
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(title);
        nuint utf8String = XInternAtom(Display, "UTF8_STRING", 0);
        fixed (byte* t = utf8)
        {
            XChangeProperty(Display, Handle, XInternAtom(Display, "_NET_WM_NAME", 0), utf8String, 8, 0 /* replace */, t, utf8.Length);
            XChangeProperty(Display, Handle, 39 /* WM_NAME */, 31 /* STRING */, 8, 0, t, utf8.Length);
        }
        // The class names the game to the desktop (its .desktop file's StartupWMClass) and to Steam.
        byte[] wmClass = "cubicolor\0Cubicolor\0"u8.ToArray();
        fixed (byte* c = wmClass) XChangeProperty(Display, Handle, 67 /* WM_CLASS */, 31 /* STRING */, 8, 0, c, wmClass.Length);
        nint pid = Environment.ProcessId;
        XChangeProperty(Display, Handle, XInternAtom(Display, "_NET_WM_PID", 0), 6 /* CARDINAL */, 32, 0, &pid, 1);
        if (iconPath != null) SetIcon(iconPath);

        var hints = new SizeHints
        {
            Flags = PMinSize, MinWidth = (int) MathF.Round(MinWidth * PixelDensity), MinHeight = (int) MathF.Round(MinHeight * PixelDensity),
        };
        XSetWMNormalHints(Display, Handle, &hints);
        _cursor = XCreateFontCursor(Display, 68 /* XC_left_ptr */);
        XDefineCursor(Display, Handle, _cursor);

        // Repeats come as presses without the releases in between, so a held key reads as held.
        int supported;
        XkbSetDetectableAutoRepeat(Display, 1, &supported);
        LinuxKeys.Layout = LayoutCharacter;

        if (show) XMapWindow(Display, Handle);
        XFlush(Display);
        Log.Info(FormattableString.Invariant($"Window created: {Width}x{Height} points, {PixelWidth}x{PixelHeight} pixels (scale {PixelDensity})"));
    }

    // The desktop's scale: Xft.dpi over 96, in quarter steps; 1 where it isn't set.
    private static float Scale(IntPtr display)
    {
        string? resources = Marshal.PtrToStringUTF8(XResourceManagerString(display));
        foreach (string line in (resources ?? "").Split('\n'))
        {
            if (!line.StartsWith("Xft.dpi:", StringComparison.Ordinal)) continue;
            if (float.TryParse(line["Xft.dpi:".Length..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float dpi) && dpi > 0)
                return Math.Max(1, MathF.Round(dpi / 96 * 4) / 4);
        }
        return 1;
    }

    // _NET_WM_ICON: the icon in a few sizes, each width, height and then ARGB pixels, one to a CARDINAL (a long).
    private void SetIcon(string path)
    {
        if (!File.Exists(path)) return;
        var (pixels, width, height) = Png.Read(path);
        int[] sizes = [16, 32, 48, 64, 128, 256];
        int total = 0;
        foreach (int size in sizes) total += 2 + size * size;
        var data = new nint[total];
        int at = 0;
        foreach (int size in sizes)
        {
            data[at++] = size;
            data[at++] = size;
            // A box filter over the source pixels each icon pixel covers, in premultiplied alpha.
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int x0 = x * width / size, x1 = (x + 1) * width / size, y0 = y * height / size, y1 = (y + 1) * height / size;
                    long r = 0, g = 0, b = 0, a = 0, n = 0;
                    for (int sy = y0; sy < y1; sy++)
                        for (int sx = x0; sx < x1; sx++)
                        {
                            int p = (sy * width + sx) * 4;
                            int alpha = pixels[p + 3];
                            r += pixels[p] * alpha;
                            g += pixels[p + 1] * alpha;
                            b += pixels[p + 2] * alpha;
                            a += alpha;
                            n++;
                        }
                    uint pixel = a == 0 ? 0 : (uint) (a / n) << 24 | (uint) (r / a) << 16 | (uint) (g / a) << 8 | (uint) (b / a);
                    data[at++] = (nint) pixel;
                }
        }
        fixed (nint* d = data) XChangeProperty(Display, Handle, XInternAtom(Display, "_NET_WM_ICON", 0), 6 /* CARDINAL */, 32, 0, d, data.Length);
    }

    // What the active layout prints on a key, unshifted (a dead key its own mark), or null.
    private string? LayoutCharacter(int keycode)
    {
        if (keycode is < 8 or > 255) return null;
        byte* state = stackalloc byte[18];   // XkbStateRec, whose first byte is the active group
        int group = XkbGetState(Display, 0x100 /* XkbUseCoreKbd */, state) == 0 ? state[0] : 0;
        uint keysym = (uint) XkbKeycodeToKeysym(Display, (byte) keycode, group, 0);
        if (keysym == 0) return null;
        string? dead = keysym switch
        {
            0xFE50 => "`", 0xFE51 => "´", 0xFE52 => "^", 0xFE53 => "~", 0xFE57 => "¨", 0xFE58 => "°", 0xFE5B => "¸",
            _ => null,
        };
        if (dead != null) return dead;
        uint character = xkb_keysym_to_utf32(keysym);
        return character is 0 or < 32 ? null : char.ConvertFromUtf32((int) character);
    }

    // Every event waiting, each to the input. Called once a frame, by the input.
    public void Pump()
    {
        Event e;
        while (XPending(Display) > 0)
        {
            XNextEvent(Display, &e);
            switch (e.Type)
            {
                case ConfigureNotify:
                    (PixelWidth, PixelHeight) = (Math.Max(1, e.Width), Math.Max(1, e.Height));
                    if (_leftFullscreen is { } area && (e.Width, e.Height) != (area.Width, area.Height)) ReturnTo(area);
                    break;
                case MapNotify: _mapped = true; break;
                case UnmapNotify: _mapped = false; break;
                case VisibilityNotify: _obscured = e.Visibility == 2; break;
                case FocusIn: IsFocused = true; break;
                case FocusOut: IsFocused = false; break;
                case ClientMessage when (nuint) e.Data0 == _deleteWindow:
                    // The loop ends the run and disposes the window.
                    CloseRequested = true;
                    break;
            }
            Observe?.Invoke((IntPtr) (&e));
        }
    }

    // Returns when an event arrives or after `seconds`, whichever is first.
    public void WaitForEvent(double seconds)
    {
        XFlush(Display);
        if (XPending(Display) > 0) return;
        var fd = new PollFd { Fd = _connection, Events = 1 /* POLLIN */ };
        poll(&fd, 1, (int) Math.Max(0, seconds * 1000));
    }

    public void SetFullscreen(bool fullscreen)
    {
        if (fullscreen == IsFullscreen) return;
        IsFullscreen = fullscreen;
        _leftFullscreen = fullscreen ? null : Area();
        // The window manager's own fullscreen, asked for as the EWMH says: a message to the root window.
        Event e = default;
        byte* p = (byte*) &e;
        *(int*) p = ClientMessage;
        *(int*) (p + 16) = 1;             // send_event
        *(IntPtr*) (p + 24) = Display;
        *(nuint*) (p + 32) = Handle;
        *(nuint*) (p + 40) = _netWmState;
        *(int*) (p + 48) = 32;            // format
        *(nint*) (p + 56) = fullscreen ? 1 : 0;   // _NET_WM_STATE_ADD or _REMOVE
        *(nuint*) (p + 64) = _netWmStateFullscreen;
        *(nint*) (p + 80) = 1;            // from an application
        XSendEvent(Display, XRootWindow(Display, XDefaultScreen(Display)), 0, SubstructureNotifyMask | SubstructureRedirectMask, &e);
        XFlush(Display);
    }

    // The window on the screen, in pixels from the top-left of the whole desktop.
    private (int X, int Y, int Width, int Height) Area()
    {
        int x, y;
        nuint child;
        XTranslateCoordinates(Display, Handle, XRootWindow(Display, XDefaultScreen(Display)), 0, 0, &x, &y, &child);
        return (x, y, PixelWidth, PixelHeight);
    }

    // Out of fullscreen, the window back on the monitor it was fullscreen on. Mutter puts it where it was before
    // fullscreen, even when the player has since moved it to another monitor (Super+Shift+arrow); then it is moved
    // back, centred on that monitor, at the size it came back with.
    private void ReturnTo((int X, int Y, int Width, int Height) monitor)
    {
        _leftFullscreen = null;
        var (x, y, width, height) = Area();
        int centreX = x + width / 2, centreY = y + height / 2;
        bool on = centreX >= monitor.X && centreX < monitor.X + monitor.Width && centreY >= monitor.Y && centreY < monitor.Y + monitor.Height;
        if (!on) XMoveWindow(Display, Handle, monitor.X + (monitor.Width - width) / 2, monitor.Y + (monitor.Height - height) / 2);
    }

    public void Dispose()
    {
        LinuxKeys.Layout = null;
        XFreeCursor(Display, _cursor);
        XDestroyWindow(Display, Handle);
        XCloseDisplay(Display);
    }
}
