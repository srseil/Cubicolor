using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Cubicolor.Platform;
using Cubicolor.Platform.Linux;
using Xunit;

namespace Cubicolor.Tests;

// Controllers as the kernel presents them, made through uinput: a virtual pad with a maker's vendor ID, read back by
// EvdevPads. Other programs on the desktop see the pad for a moment, so these run only when CUBICOLOR_UINPUT=1 asks.
public sealed unsafe partial class UinputPadTests
{
    private const ushort EvSyn = 0x00, EvKey = 0x01, EvAbs = 0x03;
    private const ushort BtnSouth = 0x130, BtnEast = 0x131, BtnNorth = 0x133, BtnWest = 0x134, BtnStart = 0x13b;
    private const ushort AbsX = 0x00, AbsY = 0x01, AbsHat0X = 0x10, AbsHat0Y = 0x11;

    [Theory]
    // A DualSense: triangle is north, square west; its sticks run 0 to 255.
    [InlineData((ushort) 0x054c, (ushort) 0x0ce6, "PlayStation", GamepadButtons.North, GamepadButtons.West)]
    // An Xbox pad: the driver reports Y as BTN_WEST and X as BTN_NORTH.
    [InlineData((ushort) 0x045e, (ushort) 0x0b13, "Xbox", GamepadButtons.West, GamepadButtons.North)]
    public void A_pad_is_read_by_its_makers_layout(ushort vendor, ushort product, string family, GamepadButtons fromNorth, GamepadButtons fromWest)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("CUBICOLOR_UINPUT") == "1",
            "Linux with CUBICOLOR_UINPUT=1 only (it makes a virtual controller)");
        using var pad = new VirtualPad(vendor, product, $"Cubicolor test pad {vendor:x4}");
        Thread.Sleep(1000);   // udev makes the device node and gives the user access

        using var pads = new EvdevPads();
        pads.Read();
        // Used, so it is the pad read even with another one plugged in.
        pad.Button(BtnSouth, true);
        GamepadState state = pads.Read();
        Assert.Equal(Enum.Parse<PadFamily>(family), pads.Family);   // PadFamily is internal, so named
        // The stick rests at 128 of 0 to 255: centred, not pushed.
        Assert.Equal(GamepadButtons.South, state.Held);
        pad.Button(BtnSouth, false);

        pad.Button(BtnNorth, true);
        Assert.Equal(fromNorth, pads.Read().Held);
        pad.Button(BtnNorth, false);
        pad.Button(BtnWest, true);
        Assert.Equal(fromWest, pads.Read().Held);
        pad.Button(BtnWest, false);
        pad.Axis(AbsHat0Y, -1);
        Assert.Equal(GamepadButtons.Up, pads.Read().Held);
        pad.Axis(AbsHat0Y, 0);
        pad.Axis(AbsX, 255);
        Assert.True(pads.Read().IsHeld(GamepadButtons.StickRight));
    }

    private sealed class VirtualPad : IDisposable
    {
        private readonly int _fd;

        public VirtualPad(ushort vendor, ushort product, string name)
        {
            _fd = open("/dev/uinput", 0x1 /* O_WRONLY */ | 0x800 /* O_NONBLOCK */);
            Assert.True(_fd >= 0, $"Opening /dev/uinput failed ({Marshal.GetLastPInvokeError()})");
            Check(ioctl(_fd, Iow(100, 4), EvKey), "UI_SET_EVBIT");
            Check(ioctl(_fd, Iow(100, 4), EvAbs), "UI_SET_EVBIT");
            foreach (ushort button in new[] { BtnSouth, BtnEast, BtnNorth, BtnWest, BtnStart }) Check(ioctl(_fd, Iow(101, 4), button), "UI_SET_KEYBIT");
            foreach (ushort axis in new[] { AbsX, AbsY, AbsHat0X, AbsHat0Y })
            {
                Check(ioctl(_fd, Iow(103, 4), axis), "UI_SET_ABSBIT");
                bool hat = axis >= AbsHat0X;
                var abs = new AbsSetup { Code = axis, Value = hat ? 0 : 128, Minimum = hat ? -1 : 0, Maximum = hat ? 1 : 255 };
                Check(ioctl(_fd, Iow(4, sizeof(AbsSetup)), &abs), "UI_ABS_SETUP");
            }
            var setup = new Setup { Bus = 0x03 /* USB */, Vendor = vendor, Product = product, Version = 1 };
            Encoding.ASCII.GetBytes(name).CopyTo(new Span<byte>(setup.Name, 80));
            Check(ioctl(_fd, Iow(3, sizeof(Setup)), &setup), "UI_DEV_SETUP");
            Check(ioctl(_fd, 0x5501 /* UI_DEV_CREATE */, 0), "UI_DEV_CREATE");
        }

        public void Button(ushort code, bool down) => Send(EvKey, code, down ? 1 : 0);
        public void Axis(ushort code, int value) => Send(EvAbs, code, value);

        private void Send(ushort type, ushort code, int value)
        {
            Write(type, code, value);
            Write(EvSyn, 0, 0);
            Thread.Sleep(20);
        }

        private void Write(ushort type, ushort code, int value)
        {
            var e = new InputEvent { Type = type, Code = code, Value = value };
            Assert.Equal(sizeof(InputEvent), (int) write(_fd, &e, (nuint) sizeof(InputEvent)));
        }

        public void Dispose()
        {
            ioctl(_fd, 0x5502 /* UI_DEV_DESTROY */, 0);
            close(_fd);
        }

        private static void Check(int result, string what) => Assert.True(result >= 0, $"{what} failed ({Marshal.GetLastPInvokeError()})");

        // _IOW('U', number, size)
        private static nuint Iow(int number, int size) => (nuint) (1u << 30 | (uint) size << 16 | 'U' << 8 | (uint) number);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Setup   // uinput_setup
    {
        public ushort Bus, Vendor, Product, Version;
        public fixed byte Name[80];
        public uint EffectsMax;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AbsSetup   // uinput_abs_setup: the code, then input_absinfo
    {
        public ushort Code;
        public int Value, Minimum, Maximum, Fuzz, Flat, Resolution;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputEvent
    {
        public long Seconds, Microseconds;
        public ushort Type, Code;
        public int Value;
    }

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int open(string path, int flags);
    [LibraryImport("libc", SetLastError = true)] private static partial nint write(int fd, void* buffer, nuint count);
    [LibraryImport("libc")] private static partial int close(int fd);
    [LibraryImport("libc", SetLastError = true)] private static partial int ioctl(int fd, nuint request, void* argument);
    [LibraryImport("libc", SetLastError = true)] private static partial int ioctl(int fd, nuint request, nint argument);
}
