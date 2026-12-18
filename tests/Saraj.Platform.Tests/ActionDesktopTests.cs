using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Saraj.Core.Actions;
using Saraj.Core.Capture;
using Saraj.Core.Layout;
using Saraj.Platform.Automation;
using Saraj.Platform.Capture;
using Saraj.Platform.Input;

namespace Saraj.Platform.Tests;

/// <summary>
/// Real input, UI Automation and close-ups against a test window. Opt-in (SARAJ_DESKTOP_TESTS=1): they move the
/// pointer and type. Keys and clicks are only sent while the test window is in front; if anything else takes the
/// foreground, the input stops and the test fails rather than typing into another app.
/// </summary>
[Collection(OneAtATime.Name)]
public sealed class ActionDesktopTests
{
    [Fact]
    public async Task Typing_shortcuts_and_clicks_reach_the_window_exactly()
    {
        TestSupport.RequireDesktop();
        using var window = InputTestWindow.Open();
        using var executor = window.Executor();

        window.FocusText();
        var typed = await executor.RunAsync(new TypeTextAction("Saraj 123 ✓ éè\nline two", PressEnter: false), null, TestContext.Current.CancellationToken);
        Assert.True(typed.Ok, typed.Message);
        Assert.Equal("Saraj 123 ✓ éè\r\nline two", window.Text);

        await executor.RunAsync(new KeyAction(KeyCombo.Parse("ctrl+a", out _)!, 1), null, TestContext.Current.CancellationToken);
        await executor.RunAsync(new TypeTextAction("x", PressEnter: false), null, TestContext.Current.CancellationToken);
        Assert.Equal("x", window.Text);

        var button = window.ButtonCenter;
        var clicked = await executor.RunAsync(new ClickAction(new ScreenPoint(button.X, button.Y), MouseButton.Left, 1, KeyModifiers.None), null, TestContext.Current.CancellationToken);
        Assert.True(clicked.Ok, clicked.Message);
        Assert.Equal(1, window.Clicks);
    }

    [Fact]
    public async Task A_named_click_lands_on_the_button_when_the_aim_is_just_below_it()
    {
        TestSupport.RequireDesktop();
        using var window = InputTestWindow.Open();
        using var automation = new UiAutomation();
        using var executor = window.Executor(automation);
        var button = window.ButtonBounds;
        var below = new ScreenPoint(button.Left + (button.Width / 2), button.Bottom + 8);

        // Without a label the click lands where aimed: on the form, missing the button, and the result says so.
        var missed = await executor.RunAsync(new ClickAction(below, MouseButton.Left, 1, KeyModifiers.None), null, TestContext.Current.CancellationToken);
        Assert.True(missed.Ok, missed.Message);
        Assert.Equal(0, window.Clicks);

        var hit = await executor.RunAsync(new ClickAction(below, MouseButton.Left, 1, KeyModifiers.None) { Target = "Test button" }, null, TestContext.Current.CancellationToken);
        Assert.True(hit.Ok, hit.Message);
        Assert.Contains("\"Test button\" (button)", hit.Message, StringComparison.Ordinal);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(1, window.Clicks);
    }

    [Fact]
    public async Task A_drop_down_is_opened_and_its_item_picked_by_their_labels()
    {
        TestSupport.RequireDesktop();
        using var window = InputTestWindow.Open();
        using var automation = new UiAutomation();
        using var executor = window.Executor(automation);
        var box = window.ModeBounds;
        Assert.Equal("Dark", window.Mode);

        // Aimed a little left of the drop-down, on the form.
        var open = await executor.RunAsync(
            new ClickAction(new ScreenPoint(box.Left - 10, box.Top + (box.Height / 2)), MouseButton.Left, 1, KeyModifiers.None) { Target = "Choose your mode dropdown" },
            null,
            TestContext.Current.CancellationToken);
        Assert.True(open.Ok, open.Message);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.True(window.ModeOpen, "The drop-down didn't open: " + open.Message);

        // "Light" is the first item, just under the box; aim a little to its left, off the list.
        var pick = await executor.RunAsync(
            new ClickAction(new ScreenPoint(box.Left - 12, box.Bottom + 6), MouseButton.Left, 1, KeyModifiers.None) { Target = "Light" },
            null,
            TestContext.Current.CancellationToken);
        Assert.True(pick.Ok, pick.Message);
        Assert.Contains("\"Light\" (list item)", pick.Message, StringComparison.Ordinal);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal("Light", window.Mode);
    }

    [Fact]
    public async Task The_window_under_the_aim_is_searched_for_named_controls()
    {
        TestSupport.RequireDesktop();
        using var window = InputTestWindow.Open();
        await using var streamer = new ScreenStreamer(() => new CaptureSettings());
        using var desktop = new WindowsDesktop(streamer);
        var button = window.ButtonBounds;

        var found = await desktop.FindNamedAsync("Test button", new ScreenPoint(button.Left + 5, button.Bottom + 5), TestContext.Current.CancellationToken);

        var match = Assert.Single(found, e => e.Name == "Test button");
        Assert.Equal("button", match.Role);
        Assert.Equal(new PixelRect(button.Left, button.Top, button.Width, button.Height), match.Bounds);
    }

    [Fact]
    public async Task Paste_goes_through_the_clipboard_and_puts_the_old_contents_back()
    {
        TestSupport.RequireDesktop();
        using var window = InputTestWindow.Open();
        Assert.SkipWhen(window.ClipboardHasNonText(), "Your clipboard holds an image or files; this test only runs when it holds text or nothing.");
        var before = window.ClipboardText();
        using var executor = window.Executor();

        window.FocusText();
        var pasted = await executor.RunAsync(new PasteTextAction("pasted by Saraj"), null, TestContext.Current.CancellationToken);

        Assert.True(pasted.Ok, pasted.Message);
        Assert.Equal("pasted by Saraj", window.Text);
        Assert.Equal(before, window.ClipboardText());
    }

    [Fact]
    public async Task UI_automation_lists_controls_hides_password_values_and_acts_on_them()
    {
        TestSupport.RequireDesktop();
        using var window = InputTestWindow.Show(); // UI Automation works without the foreground
        using var automation = new UiAutomation();
        window.SetPassword("hunter2");

        var snapshot = await automation.SnapshotAsync(window.Handle, "testhost", "Saraj input test", TestContext.Current.CancellationToken);

        var button = Assert.Single(snapshot.Elements, e => e.Name == "Test button");
        Assert.Equal("button", button.Role);
        var password = Assert.Single(snapshot.Elements, e => e.IsPassword);
        Assert.Null(password.Value);
        Assert.True(automation.IsPassword(password.Id));
        var check = Assert.Single(snapshot.Elements, e => e.Role == "checkbox");

        await automation.InvokeAsync(button.Id, UiVerb.Invoke, null, TestContext.Current.CancellationToken);
        await automation.InvokeAsync(check.Id, UiVerb.Toggle, null, TestContext.Current.CancellationToken);
        var text = snapshot.Elements.First(e => e.Role == "edit" && !e.IsPassword);
        await automation.InvokeAsync(text.Id, UiVerb.SetValue, "set by UI Automation", TestContext.Current.CancellationToken);

        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(1, window.Clicks);
        Assert.True(window.Checked);
        Assert.Equal("set by UI Automation", window.Text);
        await Assert.ThrowsAsync<DesktopActionException>(() => automation.InvokeAsync("e999", UiVerb.Invoke, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Targets_report_the_control_under_the_point_so_the_rules_can_judge_it()
    {
        TestSupport.RequireDesktop();
        using var window = InputTestWindow.Show();
        await using var streamer = new ScreenStreamer(() => new CaptureSettings());
        using var desktop = new WindowsDesktop(streamer);
        var button = window.ButtonCenter;

        var target = desktop.AtPoint(new ScreenPoint(button.X, button.Y));

        Assert.Equal("Test button", target.ControlName);
        Assert.Equal("button", target.ControlRole);
        Assert.True(target.IsSaraj); // the test window belongs to this process, as Saraj's would
    }

    [Fact]
    public async Task Sarajs_click_through_overlay_never_counts_as_the_target()
    {
        TestSupport.RequireDesktop();
        using var below = InputTestWindow.Show();
        var button = below.ButtonCenter;
        using var overlay = new SolidWindow("Saraj overlay test " + Guid.NewGuid(), new Rectangle(button.X - 60, button.Y - 40, 120, 80), Color.Magenta);
        Saraj.Platform.Windowing.WindowTools.MakeOverlay(overlay.Handle, clickThrough: true);
        await using var streamer = new ScreenStreamer(() => new CaptureSettings());
        using var desktop = new WindowsDesktop(streamer);

        var target = desktop.AtPoint(new ScreenPoint(button.X, button.Y));

        Assert.True(Saraj.Platform.Windowing.WindowTools.IsClickThrough(overlay.Handle));
        Assert.Equal("Test button", target.ControlName); // the control under the overlay, not the overlay
    }

    [Fact]
    public async Task A_close_up_shows_just_the_region_at_full_resolution()
    {
        TestSupport.RequireDesktop();
        var bounds = new Rectangle(720, 520, 240, 160); // clear of the input test window's spot
        using var window = new SolidWindow("Saraj close-up test " + Guid.NewGuid(), bounds, Color.Lime);
        await using var streamer = new ScreenStreamer(() => new CaptureSettings());
        var region = new PixelRect(740, 540, 200, 120);

        var frame = await streamer.CaptureNowAsync(null, region, TestContext.Current.CancellationToken);

        Assert.NotNull(frame);
        Assert.Equal(region, frame.Geometry.Display);
        Assert.Equal(200, frame.Geometry.FrameWidth);
        var (pixels, width, height) = await TestSupport.DecodeAsync(frame.Jpeg);
        Assert.Equal((200, 120), (width, height));
        Assert.True(TestSupport.Near(TestSupport.PixelAt(pixels, width, 100, 60), (0x00, 0xFF, 0x00), 30));
    }

    [Fact]
    public void Elevation_is_read_from_the_process_token()
    {
        TestSupport.RequireDesktop();

        Assert.NotNull(ProcessElevation.SarajLevel);
        Assert.False(ProcessElevation.IsAboveSaraj((uint)Environment.ProcessId));
        Assert.True(ProcessElevation.IsAboveSaraj(4)); // the System process can't be inspected, so it counts as out of reach
    }

    [Fact]
    public async Task The_start_menu_lists_apps()
    {
        TestSupport.RequireDesktop();
        using var apps = new StartApps();

        var names = await apps.NamesAsync(TestContext.Current.CancellationToken);

        Assert.True(names.Count > 5, $"{names.Count} apps");
        Assert.Contains(names, n => n.Contains("Settings", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>A small form with a text box, a button, a checkbox and a password box, on its own UI thread.</summary>
internal sealed class InputTestWindow : IDisposable
{
    private readonly Thread thread;
    private Form? form;
    private TextBox? text;
    private TextBox? password;
    private Button? button;
    private CheckBox? check;
    private ComboBox? mode;
    private int clicks;

    private InputTestWindow()
    {
        using var shown = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            text = new TextBox { Multiline = true, Bounds = new Rectangle(10, 10, 360, 80), AccessibleName = "Test text" };
            password = new TextBox { UseSystemPasswordChar = true, Bounds = new Rectangle(10, 100, 200, 24), AccessibleName = "Test password" };
            button = new Button { Text = "Test button", Bounds = new Rectangle(10, 134, 140, 40) };
            button.Click += (_, _) => Interlocked.Increment(ref clicks);
            check = new CheckBox { Text = "Test check", Bounds = new Rectangle(170, 140, 160, 30) };

            // Like the theme picker in Windows Settings: a drop-down list whose items open in a window of their own.
            mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(220, 100, 150, 24), AccessibleName = "Choose your mode" };
            mode.Items.AddRange(["Light", "Dark", "Custom"]);
            mode.SelectedIndex = 1;
            form = new Form
            {
                Text = "Saraj input test " + Guid.NewGuid(),
                StartPosition = FormStartPosition.Manual,
                Bounds = new Rectangle(200, 200, 420, 240),
                TopMost = true,
            };
            form.Controls.AddRange([text, password, button, check, mode]);
            form.Shown += (_, _) =>
            {
                Handle = form.Handle;
                form.Activate();
                shown.Set();
            };
            Application.Run(form);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!shown.Wait(TimeSpan.FromSeconds(10)))
        {
            throw new TimeoutException("The test window didn't appear.");
        }

        Thread.Sleep(400);
    }

    public IntPtr Handle { get; private set; }

    public int Clicks => Volatile.Read(ref clicks);

    public string Text => form!.Invoke(() => text!.Text);

    public bool Checked => form!.Invoke(() => check!.Checked);

    public Point ButtonCenter => form!.Invoke(() => button!.PointToScreen(new Point(button.Width / 2, button.Height / 2)));

    /// <summary>The button's bounds on screen.</summary>
    public Rectangle ButtonBounds => form!.Invoke(() => button!.RectangleToScreen(button.ClientRectangle));

    /// <summary>The drop-down's bounds on screen.</summary>
    public Rectangle ModeBounds => form!.Invoke(() => mode!.RectangleToScreen(mode.ClientRectangle));

    public string Mode => form!.Invoke(() => (string)mode!.SelectedItem!);

    public bool ModeOpen => form!.Invoke(() => mode!.DroppedDown);

    public static InputTestWindow Show() => new();

    public static InputTestWindow Open()
    {
        var window = new InputTestWindow();
        window.BringToFront();
        Assert.SkipUnless(GetForegroundWindow() == window.Handle, "Windows wouldn't bring the test window to the front, so no input was sent.");
        return window;
    }

    public void FocusText() => form!.Invoke(() => text!.Focus());

    public void SetPassword(string value) => form!.Invoke(() => password!.Text = value);

    public bool ClipboardHasNonText() => form!.Invoke(() => Clipboard.ContainsImage() || Clipboard.ContainsFileDropList() || Clipboard.ContainsAudio());

    public string ClipboardText() => form!.Invoke(() => Clipboard.ContainsText() ? Clipboard.GetText() : "");

    /// <summary>
    /// A real executor on SendInput, whose desktop refuses to act unless this window is in front. With
    /// <paramref name="automation"/>, named clicks search this test's own windows (the form and its drop-down list).
    /// </summary>
    public ActionExecutor Executor(UiAutomation? automation = null) =>
        new(new ForegroundOnlySink(new SendInputSink(), Handle), new ThisWindowDesktop(Handle, automation), RealActionTiming.Instance, () => SpeedProfile.Fast, () => BlockList.Empty);

    public void Dispose()
    {
        if (form is { IsDisposed: false })
        {
            form.Invoke(form.Close);
        }

        thread.Join(TimeSpan.FromSeconds(5));
    }

    private void BringToFront()
    {
        for (var i = 0; i < 10 && GetForegroundWindow() != Handle; i++)
        {
            // Windows lets a background process take the foreground only while the window's own thread is attached
            // to the foreground thread's input.
            form!.Invoke(() =>
            {
                var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
                var ownThread = GetCurrentThreadId();
                var attached = foregroundThread != 0 && foregroundThread != ownThread && AttachThreadInput(ownThread, foregroundThread, true);
                try
                {
                    form.TopMost = true;
                    BringWindowToTop(Handle);
                    SetForegroundWindow(Handle);
                    form.Activate();
                }
                finally
                {
                    if (attached)
                    {
                        AttachThreadInput(ownThread, foregroundThread, false);
                    }
                }
            });

            Thread.Sleep(100);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>Passes input on only while the test window is in front.</summary>
    private sealed class ForegroundOnlySink(IInputSink inner, IntPtr window) : IInputSink
    {
        public ScreenPoint Cursor => inner.Cursor;

        public void MoveTo(ScreenPoint point) => inner.MoveTo(point);

        public void Button(MouseButton button, bool down)
        {
            Check(down);
            inner.Button(button, down);
        }

        public void Wheel(int delta, bool horizontal)
        {
            Check(true);
            inner.Wheel(delta, horizontal);
        }

        public void Key(ushort virtualKey, bool down)
        {
            Check(down);
            inner.Key(virtualKey, down);
        }

        public bool CharacterKey(char character, bool down)
        {
            Check(down);
            return inner.CharacterKey(character, down);
        }

        public void Unicode(char unit, bool down)
        {
            Check(down);
            inner.Unicode(unit, down);
        }

        /// <summary>Releases always go through, so nothing stays held; presses only into the test window.</summary>
        private void Check(bool press)
        {
            if (press && GetForegroundWindow() != window)
            {
                throw new DesktopActionException("The test window lost the foreground; input stopped.");
            }
        }
    }

    private sealed class ThisWindowDesktop(IntPtr window, UiAutomation? automation = null) : IDesktopServices
    {
        private static readonly TargetInfo Target = new("testhost.exe", "Saraj input test", false, false, false);

        public TargetInfo AtPoint(ScreenPoint point) => Target;

        public Task<IReadOnlyList<UiElement>> FindNamedAsync(string label, ScreenPoint near, CancellationToken cancellationToken)
        {
            if (automation is null)
            {
                return Task.FromResult<IReadOnlyList<UiElement>>([]);
            }

            // Only this test's own windows, so a test never reads another app.
            var own = Saraj.Platform.Windowing.WindowList.Snapshot().Where(w => w.ProcessId == (uint)Environment.ProcessId).Select(w => w.Handle).ToList();
            return automation.FindNamedAsync(own, label, cancellationToken);
        }

        public TargetInfo FocusForKeys() =>
            GetForegroundWindow() == window ? Target : throw new DesktopActionException("The test window isn't in front.");

        public TargetInfo ElementTarget(string elementId) => Target;

        public async Task<IAsyncDisposable> PutOnClipboardAsync(string text, CancellationToken cancellationToken) =>
            await ClipboardSwap.PutAsync(text, cancellationToken);

        public Task<bool> WaitForSettleAsync(TimeSpan limit, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<CapturedImage?> CaptureAsync(int? display, PixelRect? region, CancellationToken cancellationToken) => throw new NotSupportedException();

        public string SwitchDisplay(int display) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> AppNamesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task LaunchAsync(string appName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<UiSnapshot> SnapshotAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string> InvokeAsync(string elementId, UiVerb verb, string? value, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DesktopContext> ContextAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task StartHandOffAsync(string task, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
