using System.Text;

namespace Saraj.Core.Actions;

/// <summary>Keeps a fact or preference for later sessions.</summary>
public sealed record RememberAction(string Text) : AgentAction
{
    public override string Describe() => $"remember {Text.Length} characters";
}

/// <summary>Forgets by id ("m3") or by words in the entry.</summary>
public sealed record ForgetAction(string What) : AgentAction
{
    public override string Describe() => "forget something";
}

/// <summary>Opens Saraj's separate text chat window, optionally starting with a topic.</summary>
public sealed record OpenTextChatAction(string? Topic) : AgentAction
{
    public override string Describe() => "open the text chat";
}

/// <summary>How the model says a task ended, with task_done.</summary>
public enum TaskOutcome
{
    /// <summary>Finished.</summary>
    Done,

    /// <summary>Waiting for the user to choose, confirm or do something.</summary>
    NeedUser,

    /// <summary>Can't go on.</summary>
    Stuck,
}

/// <summary>The model reports the task over (or waiting for the user), so Saraj stops prompting it to carry on.</summary>
public sealed record TaskDoneAction(TaskOutcome Outcome) : AgentAction
{
    public override string Describe() => $"task over ({Outcome})";
}

/// <summary>Hands a task to the coding agent command you set up. Always needs your approval.</summary>
public sealed record HandOffAction(string Task) : AgentAction
{
    public override string Describe() => $"hand off a task ({Task.Length} characters)";
}

/// <summary>
/// Builds the command line for a hand-off from your template, such as <c>wt.exe -d C:\code claude "{task}"</c>. The
/// task text is reduced to plain characters first, so it can't end the quotes or chain another command.
/// </summary>
public static class HandOffCommand
{
    public const string Placeholder = "{task}";

    public const int MaxTaskLength = 500;

    /// <summary>The command to run, or null with a reason when there's no usable template.</summary>
    public static string? Build(string? template, string task, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(template))
        {
            error = "No coding-agent command is set up (Settings → Actions).";
            return null;
        }

        if (!template.Contains(Placeholder, StringComparison.Ordinal))
        {
            error = $"The coding-agent command needs {Placeholder} where the task goes.";
            return null;
        }

        var safe = Sanitize(task);
        if (safe.Length == 0)
        {
            error = "The task is empty.";
            return null;
        }

        return template.Replace(Placeholder, safe, StringComparison.Ordinal).Trim();
    }

    /// <summary>Letters, digits, spaces and plain punctuation only; quotes, %, !, ^, &amp;, |, &lt; and &gt; are dropped.</summary>
    public static string Sanitize(string task)
    {
        var text = new StringBuilder();
        foreach (var c in (task ?? "").ReplaceLineEndings(" "))
        {
            if (char.IsLetterOrDigit(c) || c is ' ' or '.' or ',' or ':' or ';' or '-' or '_' or '/' or '(' or ')' or '?' or '#' or '+' or '=' or '@' or '\'')
            {
                text.Append(c == '\'' ? '’' : c);
            }
        }

        var flat = string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= MaxTaskLength ? flat : flat[..MaxTaskLength];
    }
}
