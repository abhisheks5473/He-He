using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Saraj.Core.Logging;
using Saraj.Platform.Native;

namespace Saraj.Platform.Input;

/// <summary>What the hooks saw: your mouse or keyboard, never Saraj's own input.</summary>
public readonly record struct UserInputEvent(bool IsKey, bool IsEscape, TimeSpan At);

/// <summary>
/// Low-level mouse and keyboard hooks that notice your input while Saraj is acting, so your input wins at once.
/// Saraj's own input carries <see cref="SendInputSink.InputTag"/> and is ignored. The hooks only note that you
/// pressed a key and whether it was Esc: no key, text or position is kept or logged. They run on their own thread
/// and only while a session with actions on is running.
/// </summary>
public sealed partial class InputHooks : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_MOUSEMOVE = 0x0200;
    private const uint WM_QUIT = 0x0012;
    private const uint VK_ESCAPE = 0x1B;

    /// <summary>Pointer moves smaller than this (in pixels) don't count: some mice and touchpads jitter.</summary>
    private const int MoveThreshold = 3;

    private static InputHooks? active;

    private readonly Channel<UserInputEvent> events = Channel.CreateBounded<UserInputEvent>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Stopwatch clock;
    private readonly Thread thread;
    private readonly Task pump;
    private uint threadId;
    private int lastX = int.MinValue;
    private int lastY = int.MinValue;

    private InputHooks(Stopwatch clock)
    {
        this.clock = clock;
        using var started = new ManualResetEventSlim();
        thread = new Thread(() => Run(started)) { IsBackground = true, Name = "Saraj input hooks" };
        thread.Start();
        started.Wait(TimeSpan.FromSeconds(5));
        pump = Task.Run(PumpAsync);
    }

    /// <summary>Raised off the hook thread for each event you caused.</summary>
    public event EventHandler<UserInputEvent>? Input;

    /// <summary>Installs the hooks. Only one set runs at a time; times are read from <paramref name="clock"/>.</summary>
    public static InputHooks Start(Stopwatch clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (Volatile.Read(ref active) is not null)
        {
            throw new InvalidOperationException("Input hooks are already running.");
        }

        return new InputHooks(clock);
    }

    /// <summary>True for input Saraj sent itself.</summary>
    public static bool IsSarajs(nint extraInfo) => extraInfo == SendInputSink.InputTag;

    public void Dispose()
    {
        if (threadId != 0)
        {
            PostThreadMessage(threadId, WM_QUIT, 0, 0);
        }

        thread.Join(TimeSpan.FromSeconds(2));
        events.Writer.TryComplete();
        pump.Wait(TimeSpan.FromSeconds(2));
    }

    private unsafe void Run(ManualResetEventSlim started)
    {
        threadId = GetCurrentThreadId();
        Volatile.Write(ref active, this);
        var module = GetModuleHandle(IntPtr.Zero);
        var keyboard = SetWindowsHookEx(WH_KEYBOARD_LL, &OnKeyboard, module, 0);
        var mouse = SetWindowsHookEx(WH_MOUSE_LL, &OnMouse, module, 0);
        if (keyboard == IntPtr.Zero || mouse == IntPtr.Zero)
        {
            Log.Warn($"Couldn't install the input hooks (error {Marshal.GetLastPInvokeError()}); your input won't pause Saraj.");
        }

        started.Set();
        try
        {
            MSG msg;
            while (GetMessage(&msg, IntPtr.Zero, 0, 0) > 0)
            {
            }
        }
        finally
        {
            if (keyboard != IntPtr.Zero)
            {
                UnhookWindowsHookEx(keyboard);
            }

            if (mouse != IntPtr.Zero)
            {
                UnhookWindowsHookEx(mouse);
            }

            Volatile.Write(ref active, null);
        }
    }

    private async Task PumpAsync()
    {
        await foreach (var e in events.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            Input?.Invoke(this, e);
        }
    }

    private void Post(bool isKey, bool isEscape) => events.Writer.TryWrite(new UserInputEvent(isKey, isEscape, clock.Elapsed));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe IntPtr OnKeyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && Volatile.Read(ref active) is { } hooks && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN))
        {
            var data = (KBDLLHOOKSTRUCT*)lParam;
            if (!IsSarajs(data->dwExtraInfo))
            {
                hooks.Post(isKey: true, isEscape: data->vkCode == VK_ESCAPE);
            }
        }

        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && Volatile.Read(ref active) is { } hooks)
        {
            var data = (MSLLHOOKSTRUCT*)lParam;
            if (!IsSarajs(data->dwExtraInfo))
            {
                if (wParam != WM_MOUSEMOVE)
                {
                    hooks.Post(isKey: false, isEscape: false); // clicks and the wheel always count
                }
                else if (Math.Abs(data->x - hooks.lastX) >= MoveThreshold || Math.Abs(data->y - hooks.lastY) >= MoveThreshold)
                {
                    var first = hooks.lastX == int.MinValue;
                    hooks.lastX = data->x;
                    hooks.lastY = data->y;
                    if (!first)
                    {
                        hooks.Post(isKey: false, isEscape: false);
                    }
                }
            }
            else
            {
                hooks.lastX = data->x;
                hooks.lastY = data->y;
            }
        }

        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public int x;
        public int y;
        public uint mouseData;
        public uint flags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static unsafe partial IntPtr SetWindowsHookEx(int idHook, delegate* unmanaged[Stdcall]<int, IntPtr, IntPtr, IntPtr> lpfn, IntPtr hMod, uint dwThreadId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(IntPtr hhk);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static unsafe partial int GetMessage(MSG* lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint idThread, uint msg, nuint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static partial IntPtr GetModuleHandle(IntPtr lpModuleName);
}
