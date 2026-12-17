using Saraj.Core.Capture;

namespace Saraj.Core.Tests.Capture;

public class FocusDisplayPolicyTests
{
    private static readonly string[] Two = [@"\\.\DISPLAY1", @"\\.\DISPLAY2"];
    private const string Primary = @"\\.\DISPLAY1";
    private const string Second = @"\\.\DISPLAY2";

    [Fact]
    public void A_pinned_display_always_wins() =>
        Assert.Equal((Second, FocusReason.Pinned),
            FocusDisplayPolicy.Choose(Two, Primary, pinned: Second, activeWindowDisplay: Primary, false, Primary, Primary));

    [Fact]
    public void A_disconnected_pinned_display_is_ignored() =>
        Assert.Equal((Primary, FocusReason.ActiveWindow),
            FocusDisplayPolicy.Choose(Two, Primary, pinned: @"\\.\DISPLAY9", activeWindowDisplay: Primary, false, Second, null));

    [Fact]
    public void Follows_the_active_window() =>
        Assert.Equal((Second, FocusReason.ActiveWindow),
            FocusDisplayPolicy.Choose(Two, Primary, null, activeWindowDisplay: Second, false, pointerDisplay: Primary, Primary));

    [Fact]
    public void Stays_put_while_Saraj_itself_is_active() =>
        Assert.Equal((Second, FocusReason.Previous),
            FocusDisplayPolicy.Choose(Two, Primary, null, activeWindowDisplay: Primary, activeWindowIsSaraj: true, pointerDisplay: Primary, previous: Second));

    [Fact]
    public void Uses_the_pointer_when_Saraj_is_active_and_nothing_was_streamed_yet() =>
        Assert.Equal((Second, FocusReason.MousePointer),
            FocusDisplayPolicy.Choose(Two, Primary, null, Primary, activeWindowIsSaraj: true, pointerDisplay: Second, previous: null));

    [Fact]
    public void Uses_the_pointer_when_there_is_no_active_window() =>
        Assert.Equal((Second, FocusReason.MousePointer),
            FocusDisplayPolicy.Choose(Two, Primary, null, activeWindowDisplay: null, false, pointerDisplay: Second, null));

    [Fact]
    public void Falls_back_to_the_primary_display() =>
        Assert.Equal((Primary, FocusReason.Primary),
            FocusDisplayPolicy.Choose(Two, Primary, null, null, false, null, null));

    [Fact]
    public void Display_names_ignore_case() =>
        Assert.Equal(FocusReason.Pinned,
            FocusDisplayPolicy.Choose(Two, Primary, pinned: @"\\.\display2", null, false, null, null).Reason);
}
