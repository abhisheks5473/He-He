using Saraj.Core.Capture;

namespace Saraj.Core.Tests.Capture;

public class BlockListTests
{
    [Theory]
    [InlineData(@"C:\Program Files\KeePassXC\KeePassXC.exe")]
    [InlineData("keepassxc.EXE")]
    [InlineData("KeePassXC")]
    public void Matches_apps_by_program_name_in_any_form(string process)
    {
        var list = new BlockList(["KeePassXC.exe"], []);
        Assert.True(list.IsBlocked(process, "Passwords - KeePassXC"));
    }

    [Fact]
    public void Does_not_match_apps_by_partial_name()
    {
        var list = new BlockList(["Pass"], []);
        Assert.False(list.IsBlocked(@"C:\Apps\KeePassXC.exe", "KeePassXC"));
    }

    [Fact]
    public void Matches_titles_that_contain_the_text_in_any_case()
    {
        var list = new BlockList([], ["online banking"]);
        Assert.True(list.IsBlocked("msedge.exe", "My Bank - Online Banking - Microsoft Edge"));
        Assert.False(list.IsBlocked("msedge.exe", "News - Microsoft Edge"));
    }

    [Fact]
    public void Unknown_process_or_title_is_not_blocked_by_that_rule()
    {
        var list = new BlockList(["secret.exe"], ["Secret"]);
        Assert.False(list.IsBlocked(null, null));
        Assert.True(list.IsBlocked(null, "Top Secret Plans"));
    }

    [Fact]
    public void Blank_rules_are_ignored()
    {
        var list = new BlockList(["  ", ""], ["", "   "]);
        Assert.True(list.IsEmpty);
        Assert.False(list.IsBlocked("any.exe", "Any window"));
    }

    [Fact]
    public void Builds_from_settings()
    {
        var settings = new CaptureSettings { BlockedApps = ["Signal.exe"], BlockedTitles = ["Payroll"] };
        var list = BlockList.From(settings);
        Assert.True(list.IsBlocked(@"C:\Users\me\AppData\Local\Programs\signal-desktop\Signal.exe", "Signal"));
        Assert.True(list.IsBlocked("EXCEL.EXE", "Payroll 2026.xlsx - Excel"));
    }
}
