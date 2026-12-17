using System.Diagnostics;
using Saraj.Platform.Native;
using Saraj.Core.Actions;
using Saraj.Platform.Input;

namespace Saraj.Platform.Tests;

/// <summary>The hooks tell your input from Saraj's. Opt-in (SARAJ_DESKTOP_TESTS=1): it nudges the pointer and puts it back.</summary>
[Collection(OneAtATime.Name)]
public sealed class InputHookTests
{
    [Fact]
    public void Sarajs_tag_is_what_marks_its_own_input()
    {
        Assert.True(InputHooks.IsSarajs(SendInputSink.InputTag));
        Assert.False(InputHooks.IsSarajs(0));
        Assert.False(InputHooks.IsSarajs(0x1234));
    }

    [Fact]
    public async Task Sarajs_pointer_moves_are_ignored_and_other_moves_are_seen()
    {
        TestSupport.RequireDesktop();
        var sink = new SendInputSink();
        var start = sink.Cursor;
        var seen = 0;
        using (var hooks = InputHooks.Start(Stopwatch.StartNew()))
        {
            hooks.Input += (_, _) => Interlocked.Increment(ref seen);
            await Task.Delay(200, TestContext.Current.CancellationToken);

            sink.MoveTo(new ScreenPoint(start.X + 40, start.Y + 30));
            sink.MoveTo(start);
            await Task.Delay(300, TestContext.Current.CancellationToken);
            var afterSaraj = Volatile.Read(ref seen);

            UntaggedMove(25, 0);
            UntaggedMove(-25, 0);
            await Task.Delay(300, TestContext.Current.CancellationToken);

            Assert.Equal(0, afterSaraj);
            Assert.True(Volatile.Read(ref seen) >= 1, "An untagged move should count as yours.");
        }

        sink.MoveTo(start);
    }

    /// <summary>A relative pointer move without Saraj's tag, as a real mouse would send.</summary>
    private static unsafe void UntaggedMove(int dx, int dy)
    {
        var input = new INPUT { type = NativeMethods.INPUT_MOUSE, u = new INPUTUNION { mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = NativeMethods.MOUSEEVENTF_MOVE } } };
        NativeMethods.SendInput(1, &input, sizeof(INPUT));
    }
}
