using System.ComponentModel;
using System.Runtime.InteropServices;
using Saraj.Core.Actions;
using Saraj.Platform.Native;

namespace Saraj.Platform.Input;

/// <summary>
/// Sends mouse and keyboard input through Windows' SendInput. Every event carries <see cref="InputTag"/> in its
/// extra info, so Saraj's input hooks (milestone 6) can tell its own input from yours. Windows doesn't deliver
/// this input to apps running as administrator; the target guard checks for those first.
/// </summary>
public sealed unsafe class SendInputSink : IInputSink
{
    /// <summary>"SRAJ": marks input Saraj sent itself.</summary>
    public const nint InputTag = 0x5352414A;

    private static readonly HashSet<ushort> ExtendedKeys =
    [
        VirtualKeys.Left, VirtualKeys.Right, VirtualKeys.Up, VirtualKeys.Down, VirtualKeys.Insert, VirtualKeys.Delete,
        VirtualKeys.Home, VirtualKeys.End, VirtualKeys.PageUp, VirtualKeys.PageDown, VirtualKeys.NumLock,
        VirtualKeys.LeftWin, 0x5C /* right Win */, VirtualKeys.Apps, VirtualKeys.PrintScreen, 0x6F /* numpad divide */,
        0xA3 /* right Ctrl */, 0xA5 /* right Alt */,
        VirtualKeys.VolumeMute, VirtualKeys.VolumeDown, VirtualKeys.VolumeUp, VirtualKeys.MediaNext,
        VirtualKeys.MediaPrevious, VirtualKeys.MediaStop, VirtualKeys.MediaPlayPause,
        VirtualKeys.BrowserBack, VirtualKeys.BrowserForward, VirtualKeys.BrowserRefresh,
    ];

    /// <summary>Extra modifiers pressed to make a character, released with it.</summary>
    private readonly Dictionary<char, List<ushort>> characterShifts = [];

    public ScreenPoint Cursor => NativeMethods.GetCursorPos(out var p) ? new ScreenPoint(p.X, p.Y) : default;

    public void MoveTo(ScreenPoint point)
    {
        var left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        var top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        var width = Math.Max(2, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN));
        var height = Math.Max(2, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));
        var input = Mouse(
            NativeMethods.MOUSEEVENTF_MOVE | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK,
            dx: (int)(((long)(point.X - left) * 65535 + ((width - 1) / 2)) / (width - 1)),
            dy: (int)(((long)(point.Y - top) * 65535 + ((height - 1) / 2)) / (height - 1)));
        Send(input);

        // Normalized coordinates can land a pixel off on some layouts; settle the last pixel exactly.
        if (Cursor != point)
        {
            NativeMethods.SetCursorPos(point.X, point.Y);
        }
    }

    public void Button(MouseButton button, bool down) => Send(Mouse(button switch
    {
        MouseButton.Right => down ? NativeMethods.MOUSEEVENTF_RIGHTDOWN : NativeMethods.MOUSEEVENTF_RIGHTUP,
        MouseButton.Middle => down ? NativeMethods.MOUSEEVENTF_MIDDLEDOWN : NativeMethods.MOUSEEVENTF_MIDDLEUP,
        _ => down ? NativeMethods.MOUSEEVENTF_LEFTDOWN : NativeMethods.MOUSEEVENTF_LEFTUP,
    }));

    public void Wheel(int delta, bool horizontal) =>
        Send(Mouse(horizontal ? NativeMethods.MOUSEEVENTF_HWHEEL : NativeMethods.MOUSEEVENTF_WHEEL, data: unchecked((uint)delta)));

    public void Key(ushort virtualKey, bool down)
    {
        var flags = down ? 0u : NativeMethods.KEYEVENTF_KEYUP;
        if (ExtendedKeys.Contains(virtualKey))
        {
            flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;
        }

        Send(Keyboard(virtualKey, (ushort)NativeMethods.MapVirtualKey(virtualKey, NativeMethods.MAPVK_VK_TO_VSC), flags));
    }

    public bool CharacterKey(char character, bool down)
    {
        if (!down)
        {
            if (!characterShifts.Remove(character, out var extras))
            {
                return false;
            }

            var key = Scan(character);
            Key((ushort)(key & 0xFF), down: false);
            for (var i = extras.Count - 1; i >= 0; i--)
            {
                Key(extras[i], down: false);
            }

            return true;
        }

        var scan = Scan(character);
        if (scan == -1)
        {
            return false;
        }

        var shiftState = (scan >> 8) & 0xFF;
        var pressed = new List<ushort>();
        if ((shiftState & 2) != 0)
        {
            pressed.Add(VirtualKeys.Control);
        }

        if ((shiftState & 4) != 0)
        {
            pressed.Add(VirtualKeys.Menu);
        }

        if ((shiftState & 1) != 0)
        {
            pressed.Add(VirtualKeys.Shift);
        }

        foreach (var vk in pressed)
        {
            Key(vk, down: true);
        }

        characterShifts[character] = pressed;
        Key((ushort)(scan & 0xFF), down: true);
        return true;
    }

    public void Unicode(char unit, bool down) =>
        Send(Keyboard(0, unit, NativeMethods.KEYEVENTF_UNICODE | (down ? 0u : NativeMethods.KEYEVENTF_KEYUP)));

    /// <summary>The key and shift state for a character on the active window's keyboard layout.</summary>
    private static short Scan(char character)
    {
        var thread = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out _);
        return NativeMethods.VkKeyScanEx((ushort)character, NativeMethods.GetKeyboardLayout(thread));
    }

    private static INPUT Mouse(uint flags, int dx = 0, int dy = 0, uint data = 0) => new()
    {
        type = NativeMethods.INPUT_MOUSE,
        u = new INPUTUNION { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags, dwExtraInfo = InputTag } },
    };

    private static INPUT Keyboard(ushort vk, ushort scan, uint flags) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = InputTag } },
    };

    private static void Send(INPUT input)
    {
        if (NativeMethods.SendInput(1, &input, sizeof(INPUT)) != 1)
        {
            // Blocked by UIPI (an elevated window took focus) or by the secure desktop (Windows locked).
            throw new DesktopActionException(
                "Windows blocked the input. The active window may be running as administrator, or Windows may be locked.",
                new Win32Exception(Marshal.GetLastPInvokeError()));
        }
    }
}
