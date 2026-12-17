using Saraj.Core.Capture;
using Saraj.Core.Settings;

namespace Saraj.Core.Tests.Capture;

public sealed class CaptureSettingsTests : IDisposable
{
    private readonly TempDirectory temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Defaults_send_one_frame_a_second_at_1280_pixels()
    {
        var settings = new CaptureSettings();
        Assert.Equal(1.0, settings.FramesPerSecond);
        Assert.Equal(1280, settings.LongEdge);
        Assert.True(settings.SkipUnchangedFrames);
        Assert.Null(settings.PinnedDisplay);
        Assert.Empty(settings.BlockedApps);
    }

    [Fact]
    public void Normalize_brings_hand_edited_values_into_range()
    {
        var settings = new CaptureSettings
        {
            FramesPerSecond = 30,
            LongEdge = 10,
            JpegQuality = 101,
            PinnedDisplay = "  ",
            BlockedApps = ["  KeePassXC.exe ", "keepassxc.exe", ""],
            BlockedTitles = [" Bank "],
        }.Normalize();

        Assert.Equal(CaptureSettings.MaxFramesPerSecond, settings.FramesPerSecond);
        Assert.Equal(CaptureSettings.MinLongEdge, settings.LongEdge);
        Assert.Equal(95, settings.JpegQuality);
        Assert.Null(settings.PinnedDisplay);
        Assert.Equal(["KeePassXC.exe"], settings.BlockedApps);
        Assert.Equal(["Bank"], settings.BlockedTitles);
    }

    [Fact]
    public void Not_a_number_frame_rate_falls_back_to_the_default() =>
        Assert.Equal(1.0, new CaptureSettings { FramesPerSecond = double.NaN }.Normalize().FramesPerSecond);

    [Fact]
    public void Capture_settings_round_trip_through_the_settings_file()
    {
        var store = new SettingsStore(temp.File("settings.json"));
        var settings = new SarajSettings();
        settings.Capture.FramesPerSecond = 0.5;
        settings.Capture.LongEdge = 1920;
        settings.Capture.PinnedDisplay = @"\\.\DISPLAY2";
        settings.Capture.BlockedApps.Add("KeePassXC.exe");
        settings.Capture.BlockedTitles.Add("Online Banking");

        store.Save(settings);
        var loaded = store.Load().Settings.Capture;

        Assert.Equal(0.5, loaded.FramesPerSecond);
        Assert.Equal(1920, loaded.LongEdge);
        Assert.Equal(@"\\.\DISPLAY2", loaded.PinnedDisplay);
        Assert.Equal(["KeePassXC.exe"], loaded.BlockedApps);
        Assert.Equal(["Online Banking"], loaded.BlockedTitles);
    }

    [Fact]
    public void A_milestone_1_settings_file_gets_capture_defaults()
    {
        var path = temp.File("settings.json");
        File.WriteAllText(path, """{ "schemaVersion": 1, "hotkey": "Win+Alt+Space" }""");

        var loaded = new SettingsStore(path).Load().Settings;

        Assert.NotNull(loaded.Capture);
        Assert.Equal(1280, loaded.Capture.LongEdge);
    }

    [Fact]
    public void A_null_capture_section_gets_defaults()
    {
        var path = temp.File("settings.json");
        File.WriteAllText(path, """{ "capture": null, "hotkey": "Win+Alt+Space" }""");

        Assert.Equal(1.0, new SettingsStore(path).Load().Settings.Capture.FramesPerSecond);
    }
}
