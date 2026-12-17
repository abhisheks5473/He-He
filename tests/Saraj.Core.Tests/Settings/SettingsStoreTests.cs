using Saraj.Core.Hotkeys;
using Saraj.Core.Layout;
using Saraj.Core.Settings;

namespace Saraj.Core.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDirectory temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var store = new SettingsStore(temp.File("settings.json"));

        var result = store.Load();

        Assert.Equal(SettingsLoadStatus.Defaults, result.Status);
        Assert.Equal(HotkeyGesture.Default.ToString(), result.Settings.Hotkey);
        Assert.Equal(PanelSlot.TopCenter, result.Settings.PanelSlot);
        Assert.Equal(InputMode.Typing, result.Settings.InputMode);
        Assert.False(result.Settings.FirstRunNoticeShown);
    }

    [Fact]
    public void Saved_settings_load_back_unchanged()
    {
        var store = new SettingsStore(temp.File("sub/settings.json"));
        var settings = new SarajSettings
        {
            Hotkey = "Alt+Shift+Space",
            PanelSlot = PanelSlot.TopRight,
            InputMode = InputMode.Voice,
            FirstRunNoticeShown = true,
        };

        store.Save(settings);
        var result = store.Load();

        Assert.Equal(SettingsLoadStatus.Loaded, result.Status);
        Assert.Equal("Alt+Shift+Space", result.Settings.Hotkey);
        Assert.Equal(PanelSlot.TopRight, result.Settings.PanelSlot);
        Assert.Equal(InputMode.Voice, result.Settings.InputMode);
        Assert.True(result.Settings.FirstRunNoticeShown);
    }

    [Fact]
    public void File_is_readable_json_with_enum_names()
    {
        var path = temp.File("settings.json");
        new SettingsStore(path).Save(new SarajSettings { PanelSlot = PanelSlot.TopLeft });

        var json = File.ReadAllText(path);

        Assert.Contains("\"panelSlot\": \"TopLeft\"", json, StringComparison.Ordinal);
        Assert.Contains("\"hotkey\": \"Win+Alt+Space\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_leaves_no_temporary_file()
    {
        var path = temp.File("settings.json");
        var store = new SettingsStore(path);

        store.Save(new SarajSettings());
        store.Save(new SarajSettings { PanelSlot = PanelSlot.TopRight });

        Assert.Equal(["settings.json"], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void Corrupt_file_is_moved_aside_and_defaults_are_used()
    {
        var path = temp.File("settings.json");
        File.WriteAllText(path, "{ this is not json");

        var result = new SettingsStore(path).Load();

        Assert.Equal(SettingsLoadStatus.RecoveredFromCorruptFile, result.Status);
        Assert.Equal(HotkeyGesture.Default.ToString(), result.Settings.Hotkey);
        Assert.False(File.Exists(path));
        Assert.NotNull(result.BackupPath);
        Assert.Equal("{ this is not json", File.ReadAllText(result.BackupPath));
    }

    [Fact]
    public void Unknown_fields_comments_and_trailing_commas_are_tolerated()
    {
        var path = temp.File("settings.json");
        File.WriteAllText(path, """
            {
              // written by a newer Saraj
              "schemaVersion": 1,
              "panelSlot": "TopLeft",
              "someFutureSetting": { "x": 1 },
            }
            """);

        var result = new SettingsStore(path).Load();

        Assert.Equal(SettingsLoadStatus.Loaded, result.Status);
        Assert.Equal(PanelSlot.TopLeft, result.Settings.PanelSlot);
        Assert.Equal(HotkeyGesture.Default.ToString(), result.Settings.Hotkey);
    }

    [Fact]
    public void Literal_null_file_is_treated_as_corrupt()
    {
        var path = temp.File("settings.json");
        File.WriteAllText(path, "null");

        Assert.Equal(SettingsLoadStatus.RecoveredFromCorruptFile, new SettingsStore(path).Load().Status);
    }
}
