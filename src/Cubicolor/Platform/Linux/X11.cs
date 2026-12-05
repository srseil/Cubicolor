using System;
using System.Runtime.InteropServices;

namespace Cubicolor.Platform.Linux;

// The part of Xlib the window uses (libX11.so.6, on every Linux desktop and under XWayland and Gamescope). An event
// is read from Xlib's XEvent buffer at its fields' offsets, as 64-bit Linux lays them out (checked against Xlib.h:
// `long` is 8 bytes, so every XID and Time is too).
internal static unsafe partial class X11
{
    private const string Lib = "libX11.so.6";

    // Event types
    public const int KeyPress = 2, KeyRelease = 3, ButtonPress = 4, ButtonRelease = 5, MotionNotify = 6, EnterNotify = 7,
        LeaveNotify = 8, FocusIn = 9, FocusOut = 10, VisibilityNotify = 15, UnmapNotify = 18, MapNotify = 19, ConfigureNotify = 22,
        ClientMessage = 33;

    // Event masks
    public const nint KeyPressMask = 1 << 0, KeyReleaseMask = 1 << 1, ButtonPressMask = 1 << 2, ButtonReleaseMask = 1 << 3,
        EnterWindowMask = 1 << 4, LeaveWindowMask = 1 << 5, PointerMotionMask = 1 << 6, VisibilityChangeMask = 1 << 16,
        StructureNotifyMask = 1 << 17, SubstructureNotifyMask = 1 << 19, SubstructureRedirectMask = 1 << 20, FocusChangeMask = 1 << 21;

    // XEvent: 24 machine words. Every event starts with its type (0) and, after serial, send_event and display, its
    // window (32).
    [StructLayout(LayoutKind.Sequential, Size = 192)]
    public struct Event
    {
        public int Type;

        public nuint Window => Read<nuint>(32);
        // Key, button, motion and crossing events: the pointer in the window, the modifiers and the key or button.
        public int X => Read<int>(64);
        public int Y => Read<int>(68);
        public uint Keycode => Read<uint>(84);
        public uint Button => Read<uint>(84);
        // ConfigureNotify
        public int Width => Read<int>(56);
        public int Height => Read<int>(60);
        // ClientMessage: its type and its first datum (format 32: longs)
        public nuint MessageType => Read<nuint>(40);
        public nint Data0 => Read<nint>(56);
        // FocusIn and FocusOut: NotifyNormal 0, NotifyGrab 1, NotifyUngrab 2
        public int Mode => Read<int>(40);
        // VisibilityNotify: Unobscured 0, PartiallyObscured 1, FullyObscured 2
        public int Visibility => Read<int>(40);

        private T Read<T>(int offset) where T : unmanaged
        {
            fixed (Event* e = &this) return *(T*) ((byte*) e + offset);
        }
    }

    // XSizeHints, for the window's smallest size.
    [StructLayout(LayoutKind.Sequential)]
    public struct SizeHints
    {
        public nint Flags;
        public int X, Y, Width, Height, MinWidth, MinHeight, MaxWidth, MaxHeight, WidthInc, HeightInc;
        public int MinAspectX, MinAspectY, MaxAspectX, MaxAspectY, BaseWidth, BaseHeight, WinGravity;
    }

    public const nint PMinSize = 1 << 4;

    [LibraryImport(Lib)] public static partial int XInitThreads();
    [LibraryImport(Lib)] public static partial IntPtr XOpenDisplay(byte* name);
    [LibraryImport(Lib)] public static partial int XCloseDisplay(IntPtr display);
    [LibraryImport(Lib)] public static partial int XConnectionNumber(IntPtr display);
    [LibraryImport(Lib)] public static partial int XDefaultScreen(IntPtr display);
    [LibraryImport(Lib)] public static partial nuint XRootWindow(IntPtr display, int screen);
    [LibraryImport(Lib)] public static partial nuint XBlackPixel(IntPtr display, int screen);
    [LibraryImport(Lib)] public static partial nuint XCreateSimpleWindow(IntPtr display, nuint parent, int x, int y, uint width, uint height, uint borderWidth, nuint border, nuint background);
    [LibraryImport(Lib)] public static partial int XSetWindowBackgroundPixmap(IntPtr display, nuint window, nuint pixmap);
    [LibraryImport(Lib)] public static partial int XTranslateCoordinates(IntPtr display, nuint source, nuint destination, int x, int y, int* destinationX, int* destinationY, nuint* child);
    [LibraryImport(Lib)] public static partial int XMoveWindow(IntPtr display, nuint window, int x, int y);
    [LibraryImport(Lib)] public static partial int XDestroyWindow(IntPtr display, nuint window);
    [LibraryImport(Lib)] public static partial int XMapWindow(IntPtr display, nuint window);
    [LibraryImport(Lib)] public static partial int XSelectInput(IntPtr display, nuint window, nint mask);
    [LibraryImport(Lib)] public static partial int XFlush(IntPtr display);
    [LibraryImport(Lib)] public static partial int XPending(IntPtr display);
    [LibraryImport(Lib)] public static partial int XNextEvent(IntPtr display, Event* e);
    [LibraryImport(Lib)] public static partial int XSendEvent(IntPtr display, nuint window, int propagate, nint mask, Event* e);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial nuint XInternAtom(IntPtr display, string name, int onlyIfExists);
    [LibraryImport(Lib)] public static partial int XSetWMProtocols(IntPtr display, nuint window, nuint* protocols, int count);
    [LibraryImport(Lib)] public static partial int XChangeProperty(IntPtr display, nuint window, nuint property, nuint type, int format, int mode, void* data, int count);
    [LibraryImport(Lib)] public static partial void XSetWMNormalHints(IntPtr display, nuint window, SizeHints* hints);
    [LibraryImport(Lib)] public static partial nuint XCreateFontCursor(IntPtr display, uint shape);
    [LibraryImport(Lib)] public static partial int XDefineCursor(IntPtr display, nuint window, nuint cursor);
    [LibraryImport(Lib)] public static partial int XFreeCursor(IntPtr display, nuint cursor);
    [LibraryImport(Lib)] public static partial IntPtr XResourceManagerString(IntPtr display);
    [LibraryImport(Lib)] public static partial int XkbSetDetectableAutoRepeat(IntPtr display, int detectable, int* supported);
    [LibraryImport(Lib)] public static partial int XkbGetState(IntPtr display, uint device, byte* state);
    [LibraryImport(Lib)] public static partial nuint XkbKeycodeToKeysym(IntPtr display, byte keycode, int group, int level);

    [LibraryImport("libxkbcommon.so.0")] public static partial uint xkb_keysym_to_utf32(uint keysym);

    [StructLayout(LayoutKind.Sequential)]
    public struct PollFd
    {
        public int Fd;
        public short Events, Revents;
    }

    [LibraryImport("libc", SetLastError = true)] public static partial int poll(PollFd* fds, nuint count, int timeout);
}
