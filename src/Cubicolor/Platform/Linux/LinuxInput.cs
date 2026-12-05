using System;
using System.Collections.Generic;
using System.Numerics;
using Cubicolor.Simulation.Input;
using static Cubicolor.Platform.Linux.X11;

namespace Cubicolor.Platform.Linux;

// The live input on Linux: each Poll() pumps the window's events, sees every key, button and pointer event on the way
// through, and snapshots keys and buttons so edge queries (just pressed) work. Everything reads up again when the
// window loses focus, so a key released while another window had it does not stick. Controllers come from evdev.
internal sealed unsafe class LinuxInput : IInput, IDisposable
{
    private readonly X11Window _window;
    private readonly EvdevPads? _pads;

    private readonly bool[] _held = new bool[256];
    private bool[] _current = new bool[256];
    private bool[] _previous = new bool[256];
    // Keys with a (non-repeat) press event this frame, so a key that goes down and up within one frame is still seen
    // as pressed.
    private readonly HashSet<int> _eventPressed = [];

    private Vector2 _mousePosition;
    private int _buttonsHeld, _buttons;
    // Buttons that went down or up during this frame's events: a quick click can do both between two frames.
    private int _buttonsWentDown, _buttonsWentUp;
    private float _scrollDelta;
    private bool _focused;
    private GamepadState _gamepad;

    public LinuxInput(X11Window window, EvdevPads? pads)
    {
        _window = window;
        _pads = pads;
        window.Observe = Observe;
    }

    public Vector2 MousePosition => _mousePosition;
    public float ScrollDelta => _scrollDelta;
    public GamepadState Gamepad => _gamepad;
    public IReadOnlyList<string> SymbolsFor(GamepadButtons button) => PromptSymbols.For(button, _pads?.Family ?? PadFamily.Xbox);

    public void Poll()
    {
        _scrollDelta = 0f;
        _eventPressed.Clear();
        _buttonsWentDown = _buttonsWentUp = 0;

        _window.Pump();

        bool focused = _window.IsFocused;
        if (focused != _focused)
        {
            _focused = focused;
            if (!focused) LetGo();
        }

        (_previous, _current) = (_current, _previous);
        Array.Copy(_held, _current, _held.Length);
        _buttons = _buttonsHeld;
        // A controller moves the game only while it has the focus, as on macOS and Windows.
        GamepadState pad = _pads?.Read() ?? GamepadState.None;
        _gamepad = focused ? pad : GamepadState.None with { Connected = pad.Connected };
    }

    public void Dispose() => _pads?.Dispose();

    private void LetGo()
    {
        Array.Clear(_held);
        _buttonsHeld = 0;
    }

    private void Observe(IntPtr pointer)
    {
        ref Event e = ref *(Event*) pointer;
        switch (e.Type)
        {
            case KeyPress:
            {
                Key key = LinuxKeys.FromKeycode((int) e.Keycode);
                if (key == Key.Unknown) break;
                // With detectable auto-repeat, a repeat is a press of a key already down.
                if (!_held[(int) key]) _eventPressed.Add((int) key);
                _held[(int) key] = true;
                break;
            }
            case KeyRelease:
                _held[(int) LinuxKeys.FromKeycode((int) e.Keycode)] = false;
                break;
            case FocusOut:
                LetGo();
                break;
            case ButtonPress:
                _mousePosition = new Vector2(e.X, e.Y);
                switch (e.Button)
                {
                    case 1: ButtonDown(1); break;
                    case 2: ButtonDown(2); break;
                    case 3: ButtonDown(4); break;
                    // The wheel, in notches, positive away from the user.
                    case 4: _scrollDelta += 1; break;
                    case 5: _scrollDelta -= 1; break;
                }
                break;
            case ButtonRelease:
                _mousePosition = new Vector2(e.X, e.Y);
                switch (e.Button)
                {
                    case 1: ButtonUp(1); break;
                    case 2: ButtonUp(2); break;
                    case 3: ButtonUp(4); break;
                }
                break;
            case MotionNotify or EnterNotify or LeaveNotify:
                _mousePosition = new Vector2(e.X, e.Y);
                break;
        }
    }

    public bool Down(Key key) => _current[(int) key];

    public bool Pressed(Key key) => _eventPressed.Contains((int) key) || (_current[(int) key] && !_previous[(int) key]);

    public IEnumerable<Key> PressedThisFrame()
    {
        foreach (int key in _eventPressed) yield return (Key) key;
    }

    private void ButtonDown(int flag)
    {
        _buttonsHeld |= flag;
        _buttonsWentDown |= flag;
    }

    private void ButtonUp(int flag)
    {
        _buttonsHeld &= ~flag;
        _buttonsWentUp |= flag;
    }

    public bool MouseDown(MouseButton button) => (_buttons & Flag(button)) != 0;
    public bool MousePressed(MouseButton button) => (_buttonsWentDown & Flag(button)) != 0;
    public bool MouseReleased(MouseButton button) => (_buttonsWentUp & Flag(button)) != 0;

    private static int Flag(MouseButton button) => button switch
    {
        MouseButton.Left => 1,
        MouseButton.Middle => 2,
        _ => 4,
    };
}
