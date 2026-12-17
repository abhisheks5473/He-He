using Saraj.Core.Actions;

namespace Saraj.Core.Safety;

public enum VerdictKind
{
    Allow,

    /// <summary>Wait for the user to approve it first.</summary>
    Review,

    /// <summary>Never do it.</summary>
    Block,
}

/// <summary>
/// The rules' decision on one action. <see cref="Summary"/> is what the review card shows ("Click "Send" in
/// Outlook"); <see cref="Reason"/> says why. <see cref="IsDelete"/> marks actions the delete limiter counts.
/// </summary>
public sealed record SafetyVerdict(VerdictKind Kind, string Rule, string Reason, string? Summary = null, bool IsDelete = false)
{
    public static SafetyVerdict Allow(bool isDelete = false) => new(VerdictKind.Allow, "allow", "", IsDelete: isDelete);
}

/// <summary>
/// Tier 1: local rules checked before every action, synchronously and without the network. Each row of the
/// tables below is covered by a unit test. Hard blocks for administrator apps, hidden apps, Saraj's own panel and
/// password fields happen earlier, in <see cref="TargetGuard"/>.
/// </summary>
public static class SafetyRules
{
    /// <summary>Control names that send, publish, buy or pay: always reviewed.</summary>
    public static readonly IReadOnlyList<string> CommitWords =
    [
        "send", "send now", "post", "publish", "submit", "reply", "reply all", "tweet", "buy", "buy now", "purchase",
        "place order", "place your order", "order now", "pay", "pay now", "checkout", "check out", "proceed to checkout",
        "complete purchase", "confirm purchase", "confirm payment", "transfer", "send money", "donate", "subscribe",
        "uninstall", "format", "reset this pc", "factory reset",
    ];

    /// <summary>Control names that delete: always reviewed, and counted by the delete limiter.</summary>
    public static readonly IReadOnlyList<string> DeleteWords =
    [
        "delete", "delete permanently", "permanently delete", "delete forever", "remove", "empty", "empty recycle bin",
        "empty trash", "discard", "erase", "move to trash", "move to recycle bin", "trash", "clear all",
    ];

    /// <summary>Programs where Ctrl+Enter or Enter in a text box usually sends a message.</summary>
    public static readonly IReadOnlyList<string> MessagingApps =
    [
        "outlook.exe", "olk.exe", "hxoutlook.exe", "thunderbird.exe", "ms-teams.exe", "teams.exe", "slack.exe",
        "discord.exe", "whatsapp.exe", "whatsapp.root.exe", "telegram.exe", "signal.exe", "skype.exe", "zoom.exe",
        "messenger.exe", "mailspring.exe",
    ];

    /// <summary>Words in a browser tab's title that mean a mail or chat site.</summary>
    public static readonly IReadOnlyList<string> MessagingSites =
    [
        "gmail", "outlook", "mail", "whatsapp", "messenger", "slack", "teams", "discord", "telegram", "linkedin",
        "chat", "inbox", "compose",
    ];

    public static readonly IReadOnlyList<string> Browsers =
    [
        "msedge.exe", "chrome.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe", "arc.exe", "iexplore.exe",
    ];

    /// <summary>Programs where typed text becomes a command.</summary>
    public static readonly IReadOnlyList<string> Terminals =
    [
        "windowsterminal.exe", "wt.exe", "openconsole.exe", "conhost.exe", "cmd.exe", "powershell.exe", "pwsh.exe",
        "powershell_ise.exe", "bash.exe", "wsl.exe", "mintty.exe", "alacritty.exe", "wezterm-gui.exe",
    ];

    /// <summary>Judges one action against where it would land.</summary>
    public static SafetyVerdict Judge(AgentAction action, TargetInfo target)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(target);
        var app = AppLabel(target);
        switch (action)
        {
            case TypeTextAction type:
                return TypedText(type.Text, type.PressEnter, target, app);
            case PasteTextAction paste:
                return TypedText(paste.Text, pressEnter: false, target, app, verb: "Paste");
            case UiInvokeAction { Verb: UiVerb.SetValue } set:
                return TypedText(set.Value ?? "", pressEnter: false, target, app, verb: "Fill in");
            case ClickAction { Button: MouseButton.Left } or UiInvokeAction { Verb: UiVerb.Invoke or UiVerb.Select or UiVerb.Toggle }:
                return ControlRule(target, app, action is UiInvokeAction ? "Press" : "Click");
            case KeyAction key:
                return Keys(key.Combo, target, app);
            case LaunchAppAction launch when TargetGuard.IsSensitiveApp(launch.Name):
                return new(VerdictKind.Review, "launch-system-tool", $"{launch.Name} can change the system.", $"Open {launch.Name}");
            case WindowsSearchAction { OpenTopResult: true } search when TargetGuard.IsSensitiveApp(search.Query):
                return new(VerdictKind.Review, "launch-system-tool", $"{search.Query} can change the system.", $"Search for \"{search.Query}\" and open it");
            case HandOffAction handOff:
                return new(VerdictKind.Review, "hand-off", "This runs your coding-agent command in a terminal.", $"Hand this task to your coding agent: {Preview(handOff.Task)}");
            default:
                return SafetyVerdict.Allow();
        }
    }

    /// <summary>True when a name contains one of the phrases as whole words ("Send (Ctrl+Enter)" contains "send").</summary>
    public static bool NameHas(string? name, IReadOnlyList<string> phrases)
    {
        var words = " " + AppMatcher.Normalize(name) + " ";
        return words.Length > 2 && phrases.Any(p => words.Contains(" " + p + " ", StringComparison.Ordinal));
    }

    public static bool IsMessaging(TargetInfo target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return MessagingApps.Contains(target.ProcessName)
            || (Browsers.Contains(target.ProcessName) && NameHas(target.WindowTitle, MessagingSites));
    }

    private static SafetyVerdict TypedText(string text, bool pressEnter, TargetInfo target, string app, string verb = "Type")
    {
        if (SensitiveData.Find(text) is { } kind)
        {
            return new(VerdictKind.Block, "sensitive-number", $"The text contains what looks like {kind}. Saraj never types those; ask the user to enter it.");
        }

        if (Terminals.Contains(target.ProcessName) || target.WindowTitle is "Run")
        {
            return new(VerdictKind.Review, "terminal-command", "Text typed here runs as a command.", $"{verb} a command into {app}: {Preview(text)}");
        }

        var sends = pressEnter || text.EndsWith('\n');
        if (sends && IsMessaging(target) && target.ControlRole is null or "edit" or "document")
        {
            return new(VerdictKind.Review, "send-message", "Pressing Enter here usually sends the message.", $"{verb} and send in {app}: {Preview(text)}");
        }

        return SafetyVerdict.Allow();
    }

    private static SafetyVerdict ControlRule(TargetInfo target, string app, string verb)
    {
        var name = target.ControlName;
        if (NameHas(name, DeleteWords) || (IsDeleteDialog(target) && NameHas(name, ["yes", "ok", "continue"])))
        {
            return new(VerdictKind.Review, "delete-control", "This deletes something.", $"{verb} \"{Short(name)}\" in {app}", IsDelete: true);
        }

        if (NameHas(name, CommitWords))
        {
            return new(VerdictKind.Review, "commit-control", "This sends, posts, buys or pays.", $"{verb} \"{Short(name)}\" in {app}");
        }

        return SafetyVerdict.Allow();
    }

    private static SafetyVerdict Keys(KeyCombo combo, TargetInfo target, string app)
    {
        var mods = combo.Modifiers;
        if (combo.VirtualKey == VirtualKeys.Delete && mods == KeyModifiers.Shift)
        {
            return new(VerdictKind.Review, "permanent-delete", "Shift+Delete deletes without the Recycle Bin.", $"Press Shift+Delete in {app} (deletes permanently)", IsDelete: true);
        }

        if (combo.VirtualKey == VirtualKeys.Delete && mods == KeyModifiers.None && target.ProcessName == "explorer.exe"
            && target.ControlRole is "list item" or "tree item" or "data item")
        {
            // Sends files to the Recycle Bin: allowed, but counted by the delete limiter.
            return SafetyVerdict.Allow(isDelete: true);
        }

        if (combo.VirtualKey == VirtualKeys.Return && IsMessaging(target)
            && (mods == KeyModifiers.Ctrl || (mods == KeyModifiers.None && target.ControlRole is "edit" or "document")))
        {
            return new(VerdictKind.Review, "send-message", "This usually sends the message.", $"Press {combo} in {app} (usually sends)");
        }

        if (combo.VirtualKey == VirtualKeys.Return && mods == KeyModifiers.None && (Terminals.Contains(target.ProcessName) || target.WindowTitle is "Run"))
        {
            return new(VerdictKind.Review, "terminal-command", "Enter runs the command typed there.", $"Press Enter in {app} (runs the command)");
        }

        return SafetyVerdict.Allow();
    }

    private static bool IsDeleteDialog(TargetInfo target) => NameHas(target.WindowTitle, DeleteWords) || NameHas(target.WindowTitle, ["delete file", "delete folder", "delete multiple items"]);

    private static string AppLabel(TargetInfo target)
    {
        var title = target.WindowTitle?.Trim();
        return string.IsNullOrEmpty(title) ? target.AppName : $"{target.AppName} (\"{Short(title)}\")";
    }

    private static string Short(string? text)
    {
        var flat = (text ?? "").ReplaceLineEndings(" ").Trim();
        return flat.Length <= 60 ? flat : flat[..60] + "…";
    }

    private static string Preview(string text)
    {
        var flat = text.ReplaceLineEndings(" ⏎ ").Trim();
        return flat.Length <= 200 ? flat : flat[..200] + "…";
    }
}
