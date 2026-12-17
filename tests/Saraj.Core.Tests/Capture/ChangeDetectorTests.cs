using Saraj.Core.Capture;
using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Capture;

public class ChangeDetectorTests
{
    private const int W = 1280, H = 720, Stride = W * 4;

    private static FrameSignature Sign(byte[] buffer) => FrameSignature.Compute(buffer, W, H, Stride);

    private static byte[] Page() => PixelBufferTests.Solid(W, H, Stride, 250, 250, 250);

    [Fact]
    public void Identical_frames_are_unchanged()
    {
        var detector = new ChangeDetector();
        detector.MarkSent(Sign(Page()), "D1");
        Assert.False(detector.HasChanged(Sign(Page()), "D1"));
    }

    [Fact]
    public void The_first_frame_always_counts_as_changed() =>
        Assert.True(new ChangeDetector().HasChanged(Sign(Page()), "D1"));

    [Fact]
    public void One_typed_character_counts_as_a_change()
    {
        var detector = new ChangeDetector();
        detector.MarkSent(Sign(Page()), "D1");

        // Roughly one dark 8x14 glyph on a light page.
        var typed = Page();
        PixelBuffer.Fill(typed, W, H, Stride, new PixelRect(600, 300, 8, 14), (20, 20, 20));

        Assert.True(detector.HasChanged(Sign(typed), "D1"));
    }

    [Fact]
    public void Faint_noise_is_ignored()
    {
        var detector = new ChangeDetector();
        detector.MarkSent(Sign(Page()), "D1");

        var noisy = Page();
        var random = new Random(42);
        for (var i = 0; i < noisy.Length; i += 4)
        {
            noisy[i] = (byte)(250 - random.Next(0, 2));   // ±1 on blue only
        }

        Assert.False(detector.HasChanged(Sign(noisy), "D1"));
    }

    [Fact]
    public void Compares_with_the_last_frame_sent_so_slow_changes_add_up()
    {
        var detector = new ChangeDetector(threshold: 10);
        var page = Page();
        detector.MarkSent(Sign(page), "D1");

        // Each step darkens a region a little: below the threshold step by step, above it in total.
        var region = new PixelRect(0, 0, 40, 40);
        var changedEventually = false;
        for (byte shade = 246; shade >= 230; shade -= 4)
        {
            PixelBuffer.Fill(page, W, H, Stride, region, (shade, shade, shade));
            changedEventually |= detector.HasChanged(Sign(page), "D1");
        }

        Assert.True(changedEventually);
    }

    [Fact]
    public void Switching_display_always_counts_as_changed()
    {
        var detector = new ChangeDetector();
        detector.MarkSent(Sign(Page()), "D1");
        Assert.True(detector.HasChanged(Sign(Page()), "D2"));
    }

    [Fact]
    public void Reset_forgets_the_last_frame()
    {
        var detector = new ChangeDetector();
        detector.MarkSent(Sign(Page()), "D1");
        detector.Reset();
        Assert.True(detector.HasChanged(Sign(Page()), "D1"));
    }

    [Fact]
    public void Signatures_of_different_sizes_differ_everywhere()
    {
        var small = FrameSignature.Compute(PixelBufferTests.Solid(32, 18, 128, 0, 0, 0), 32, 18, 128);
        Assert.Equal(small.Columns * small.Rows, small.ChangedCells(Sign(Page()), 2));
    }
}
