using System.Text;

namespace Saraj.Core.Agent;

/// <summary>
/// The conversation as text, built from the provider's transcript pieces. Pieces from the same speaker join into
/// one line until the other side speaks or the turn ends. Kept in memory only and never logged.
/// </summary>
public sealed class TranscriptLog
{
    private readonly List<Line> lines = [];
    private readonly int maxLines;

    public TranscriptLog(int maxLines = 60)
    {
        this.maxLines = maxLines;
    }

    public sealed record Entry(Speaker Speaker, string Text);

    public IReadOnlyList<Entry> Entries => lines.Select(l => new Entry(l.Speaker, Clean(l.Text.ToString()))).ToList();

    /// <summary>The newest line from this speaker, or null.</summary>
    public string? Last(Speaker speaker)
    {
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].Speaker == speaker)
            {
                return Clean(lines[i].Text.ToString());
            }
        }

        return null;
    }

    public void Add(TranscriptPiece piece)
    {
        if (string.IsNullOrEmpty(piece.Text))
        {
            return;
        }

        var last = lines.Count > 0 ? lines[^1] : null;
        if (last is { Open: true } && last.Speaker == piece.Speaker)
        {
            last.Text.Append(piece.Text);
            return;
        }

        if (last is not null)
        {
            last.Open = false;
        }

        Append(new Line(piece.Speaker, new StringBuilder(piece.Text), Open: true));
    }

    /// <summary>Something you typed: a line of its own.</summary>
    public void AddTyped(string text)
    {
        if (lines.Count > 0)
        {
            lines[^1].Open = false;
        }

        Append(new Line(Speaker.User, new StringBuilder(text.Trim()), Open: false));
    }

    /// <summary>A complete reply (turn-based provider).</summary>
    public void AddReply(string text)
    {
        if (lines.Count > 0)
        {
            lines[^1].Open = false;
        }

        Append(new Line(Speaker.Saraj, new StringBuilder(text.Trim()), Open: false));
    }

    /// <summary>The model finished or was interrupted: its next words start a new line.</summary>
    public void EndTurn()
    {
        if (lines.Count > 0)
        {
            lines[^1].Open = false;
        }
    }

    public void Clear() => lines.Clear();

    private void Append(Line line)
    {
        lines.Add(line);
        if (lines.Count > maxLines)
        {
            lines.RemoveAt(0);
        }
    }

    private static string Clean(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private sealed class Line(Speaker speaker, StringBuilder text, bool Open)
    {
        public Speaker Speaker { get; } = speaker;

        public StringBuilder Text { get; } = text;

        public bool Open { get; set; } = Open;
    }
}
