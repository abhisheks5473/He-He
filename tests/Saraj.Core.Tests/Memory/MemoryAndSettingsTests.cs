using System.Text.Json;
using Saraj.Core.Actions;
using Saraj.Core.Agent;
using Saraj.Core.Memory;
using Saraj.Core.Safety;
using Saraj.Core.Settings;
using Saraj.Core.Tests.Actions;

namespace Saraj.Core.Tests.Memory;

public class MemoryBookTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.FromHours(5.5));

    [Fact]
    public void Facts_get_ids_repeats_are_not_copied_and_changes_are_announced()
    {
        var book = new MemoryBook();
        var changes = 0;
        book.Changed += (_, _) => changes++;

        Assert.Equal((true, "Remembered as m1."), book.Remember("I prefer dark mode", Now));
        Assert.Equal((true, "Remembered as m2."), book.Remember("My manager is Priya", Now));
        Assert.Equal((true, "Already remembered as m1."), book.Remember("  i prefer DARK mode. ", Now));

        Assert.Equal(["m1", "m2"], book.Entries.Select(e => e.Id));
        Assert.Equal(2, changes);
    }

    [Theory]
    [InlineData("My PIN is 4321")]
    [InlineData("the wifi password is hunter2")]
    [InlineData("card 4111 1111 1111 1111")]
    [InlineData("Aadhaar 2341 2341 2346")]
    [InlineData("my API key is in the notes")]
    [InlineData("")]
    [InlineData("   ")]
    public void Secrets_and_empty_text_are_refused(string text)
    {
        var book = new MemoryBook();

        var (ok, message) = book.Remember(text, Now);

        Assert.False(ok);
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.Empty(book.Entries);
    }

    [Fact]
    public void Overlong_text_is_refused()
    {
        Assert.False(new MemoryBook().Remember(new string('a', MemoryBook.MaxLength + 1), Now).Ok);
    }

    [Fact]
    public void Forgetting_works_by_id_or_by_words()
    {
        var book = new MemoryBook();
        book.Remember("I prefer dark mode", Now);
        book.Remember("My manager is Priya", Now);
        book.Remember("Use metric units", Now);

        Assert.Equal("m2", Assert.Single(book.Forget("M2")).Id);
        Assert.Equal("m3", Assert.Single(book.Forget("metric")).Id);
        Assert.Empty(book.Forget("xy")); // too short to match words
        Assert.Empty(book.Forget("m9"));
        Assert.Equal(["m1"], book.Entries.Select(e => e.Id));
        Assert.Equal(1, book.Clear());
        Assert.Empty(book.Entries);
    }

    [Fact]
    public void The_oldest_facts_make_way_past_the_limit()
    {
        var book = new MemoryBook();
        for (var i = 0; i < MemoryBook.MaxEntries + 3; i++)
        {
            book.Remember($"fact number {i}", Now);
        }

        Assert.Equal(MemoryBook.MaxEntries, book.Entries.Count);
        Assert.Equal("m4", book.Entries[0].Id);
    }

    [Fact]
    public void A_saved_book_comes_back_and_keeps_numbering()
    {
        var book = new MemoryBook();
        book.Remember("I prefer dark mode", Now);
        book.Remember("Use metric units", Now);
        book.Forget("m1");

        var restored = MemoryBook.FromJson(book.ToJson());
        restored.Remember("New fact", Now);

        Assert.Equal(["m2", "m3"], restored.Entries.Select(e => e.Id));
        Assert.Equal(Now, restored.Entries[0].Added);
        Assert.Empty(MemoryBook.FromJson("{not json").Entries);
        Assert.Empty(MemoryBook.FromJson(null).Entries);
    }

    [Fact]
    public void The_model_sees_the_list_with_ids_at_session_start()
    {
        var book = new MemoryBook();
        Assert.Null(book.ForInstructions());
        book.Remember("I prefer dark mode", Now);

        var text = StandingInstructions.Build(StandingInstructions.Abilities.Act, null, Now, memory: book.ForInstructions());

        Assert.Contains("- m1: I prefer dark mode", text, StringComparison.Ordinal);
        Assert.Contains("never remember secrets", text, StringComparison.Ordinal);
    }
}

public class HandOffTests
{
    private const string Template = "wt.exe -d C:\\code claude \"{task}\"";

    [Fact]
    public void The_task_fills_the_template_as_plain_text()
    {
        var command = HandOffCommand.Build(Template, "Fix the login bug in auth.ts; add a test", out var error);

        Assert.Null(error);
        Assert.Equal("wt.exe -d C:\\code claude \"Fix the login bug in auth.ts; add a test\"", command);
    }

    [Theory]
    [InlineData("fix it\" & del C:\\ /s", "fix it del C: /s")]
    [InlineData("50% | more > out.txt ^ !x", "50 more out.txt x")]
    [InlineData("it's done\nnext line", "it’s done next line")]
    public void Quotes_and_shell_characters_are_dropped(string task, string expected)
    {
        Assert.Equal(expected, HandOffCommand.Sanitize(task));
    }

    [Theory]
    [InlineData(null, "No coding-agent command")]
    [InlineData("wt.exe claude", "{task}")]
    public void Missing_or_unusable_templates_are_explained(string? template, string expected)
    {
        Assert.Null(HandOffCommand.Build(template, "do it", out var error));
        Assert.Contains(expected, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_hand_off_is_always_reviewed_and_refused_in_teach_mode()
    {
        var rig = new Rig();
        rig.Review.Answers.Enqueue(false);

        var declined = await rig.Run(new HandOffAction("Refactor the parser"));
        var approved = await rig.Run(new HandOffAction("Refactor the parser"));

        Assert.False(declined.Ok);
        Assert.True(approved.Ok);
        Assert.Equal("hand-off", rig.Review.Asked[0].Rule);
        Assert.Contains("Refactor the parser", rig.Review.Asked[0].Summary, StringComparison.Ordinal);
        Assert.Single(rig.Log, l => l.StartsWith("hand off", StringComparison.Ordinal));

        var log = new List<string>();
        using var teaching = new ActionExecutor(new FakeInput(log), new FakeDesktop(log), new FakeTiming(), () => Rig.Instant, () => Saraj.Core.Capture.BlockList.Empty, teachMode: () => true);
        Assert.False((await teaching.RunAsync(new HandOffAction("x"), null, CancellationToken.None)).Ok);
    }
}

public class AssistToolTests
{
    private static AgentAction Parse(string name, string json) =>
        ToolCallParser.Parse(new ToolCall("c", name, JsonDocument.Parse(json).RootElement.Clone()), null);

    [Fact]
    public void Memory_chat_and_hand_off_calls_parse_without_a_frame()
    {
        Assert.Equal("I like tea", Assert.IsType<RememberAction>(Parse("remember", """{"text": "I like tea"}""")).Text);
        Assert.Equal("m2", Assert.IsType<ForgetAction>(Parse("forget", """{"what": "m2"}""")).What);
        Assert.Null(Assert.IsType<OpenTextChatAction>(Parse("open_text_chat", "{}")).Topic);
        Assert.Equal("ship it", Assert.IsType<HandOffAction>(Parse("hand_off", """{"task": "ship it"}""")).Task);
    }

    [Fact]
    public void Hand_off_is_offered_only_with_actions_and_a_command()
    {
        static List<string> Names(IReadOnlyList<SarajTool> tools) => tools.Select(t => t.Name).ToList();

        Assert.DoesNotContain("hand_off", Names(ToolCatalog.ForLive(CoordinateSpace.Grid1000)));
        Assert.Contains("hand_off", Names(ToolCatalog.ForLive(CoordinateSpace.Grid1000, act: true, handOff: true)));
        Assert.DoesNotContain("hand_off", Names(ToolCatalog.ForLive(CoordinateSpace.Grid1000, act: false, handOff: true)));
        Assert.Contains("hand_off", Names(ToolCatalog.ForTurns(act: true, handOff: true)));
        Assert.Contains("remember", Names(ToolCatalog.ForLive(CoordinateSpace.Grid1000, act: false)));
        Assert.Contains("open_text_chat", Names(ToolCatalog.ForTurns(act: false)));
    }
}

public class SpeedAndPrivacySettingsTests
{
    [Fact]
    public void Fastest_lowers_detail_and_the_pause_but_keeps_the_model()
    {
        var fastest = new ProviderSettings { Speed = ModelSpeed.Fastest };
        var normal = new ProviderSettings();

        Assert.Equal(FrameDetail.Medium, ModelSpeedPreset.LiveDetail(fastest));
        Assert.Equal(FrameDetail.High, ModelSpeedPreset.LiveDetail(normal));
        Assert.Equal(FrameDetail.Low, ModelSpeedPreset.LiveDetail(new ProviderSettings { Speed = ModelSpeed.Fastest, FrameDetail = FrameDetail.Low }));
        Assert.Equal(500, ModelSpeedPreset.EndOfSpeechMs(fastest, 700));
        Assert.Equal(400, ModelSpeedPreset.EndOfSpeechMs(fastest, 400));
        Assert.Equal(700, ModelSpeedPreset.EndOfSpeechMs(normal, 700));
        Assert.True(ModelSpeedPreset.LowEffort(fastest));
        Assert.Equal(normal.LiveModel, fastest.LiveModel);
    }

    [Fact]
    public void Odd_values_are_brought_back_into_range()
    {
        Assert.Equal(ModelSpeed.Default, new ProviderSettings { Speed = (ModelSpeed)9 }.Normalize().Speed);
        Assert.Equal(30, new PrivacySettings { LogRetentionDays = 12 }.Normalize().LogRetentionDays);
        Assert.Equal(90, new PrivacySettings { LogRetentionDays = 90 }.Normalize().LogRetentionDays);
        Assert.Null(new ActionSettings { HandOffCommand = "   " }.Normalize().HandOffCommand);
        Assert.NotNull(new SarajSettings { Privacy = null! }.Normalize().Privacy);
    }
}
