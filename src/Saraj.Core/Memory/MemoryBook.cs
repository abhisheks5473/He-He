using System.Globalization;
using System.Text;
using System.Text.Json;
using Saraj.Core.Actions;
using Saraj.Core.Safety;

namespace Saraj.Core.Memory;

/// <summary>One thing Saraj remembers, with a short id ("m3") for forgetting it.</summary>
public sealed record MemoryEntry(string Id, string Text, DateTimeOffset Added);

/// <summary>
/// What Saraj remembers about you between sessions: short facts and preferences you asked it to keep. It never keeps
/// passwords, PINs, or card or ID numbers. Stored encrypted for your Windows account (see the platform's memory file);
/// this class holds the list and its rules. Safe to use from any thread.
/// </summary>
public sealed class MemoryBook
{
    public const int MaxEntries = 100;
    public const int MaxLength = 300;

    private static readonly string[] SecretWords = ["password", "passcode", "passphrase", "pin", "otp", "cvv", "security code", "secret key", "api key", "recovery code"];

    private readonly Lock gate = new();
    private readonly List<MemoryEntry> entries = [];
    private int next = 1;

    /// <summary>Raised after any change.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<MemoryEntry> Entries
    {
        get
        {
            lock (gate)
            {
                return entries.ToList();
            }
        }
    }

    /// <summary>Adds a fact. Refuses secrets, empty or overlong text; a repeat is accepted without a copy.</summary>
    public (bool Ok, string Message) Remember(string text, DateTimeOffset now)
    {
        var clean = (text ?? "").ReplaceLineEndings(" ").Trim();
        if (clean.Length == 0)
        {
            return (false, "There's nothing to remember.");
        }

        if (clean.Length > MaxLength)
        {
            return (false, $"Keep it under {MaxLength} characters; remember the gist.");
        }

        if (SensitiveData.Find(clean) is { } kind)
        {
            return (false, $"That looks like {kind}; Saraj doesn't remember card or ID numbers.");
        }

        if (SafetyRules.NameHas(clean, SecretWords))
        {
            return (false, "Saraj doesn't remember passwords, PINs, codes or keys.");
        }

        MemoryEntry added;
        lock (gate)
        {
            var key = AppMatcher.Normalize(clean);
            if (entries.FirstOrDefault(e => AppMatcher.Normalize(e.Text) == key) is { } existing)
            {
                return (true, $"Already remembered as {existing.Id}.");
            }

            added = new MemoryEntry($"m{next++}", clean, now);
            entries.Add(added);
            while (entries.Count > MaxEntries)
            {
                entries.RemoveAt(0);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return (true, $"Remembered as {added.Id}.");
    }

    /// <summary>Forgets by id ("m3"), or every entry containing the words given. Returns what was forgotten.</summary>
    public IReadOnlyList<MemoryEntry> Forget(string what)
    {
        var target = (what ?? "").Trim();
        List<MemoryEntry> removed;
        lock (gate)
        {
            removed = entries.Where(e => string.Equals(e.Id, target, StringComparison.OrdinalIgnoreCase)).ToList();
            var words = AppMatcher.Normalize(target);
            if (removed.Count == 0 && words.Length >= 3)
            {
                removed = entries.Where(e => (" " + AppMatcher.Normalize(e.Text) + " ").Contains(" " + words + " ", StringComparison.Ordinal)
                    || AppMatcher.Normalize(e.Text).Contains(words, StringComparison.Ordinal)).ToList();
            }

            entries.RemoveAll(removed.Contains);
        }

        if (removed.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public int Clear()
    {
        int count;
        lock (gate)
        {
            count = entries.Count;
            entries.Clear();
        }

        if (count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return count;
    }

    /// <summary>The list for the model at the start of a session, or null when there's nothing.</summary>
    public string? ForInstructions()
    {
        var list = Entries;
        if (list.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder("Things the user asked you to remember (use forget with the id if they ask):");
        foreach (var e in list)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n- {e.Id}: {e.Text}");
        }

        return text.ToString();
    }

    public string ToJson()
    {
        lock (gate)
        {
            return JsonSerializer.Serialize(new Stored(1, next, entries.ToList()));
        }
    }

    /// <summary>Restores a saved book. Unreadable data gives an empty book.</summary>
    public static MemoryBook FromJson(string? json)
    {
        var book = new MemoryBook();
        if (string.IsNullOrWhiteSpace(json))
        {
            return book;
        }

        try
        {
            if (JsonSerializer.Deserialize<Stored>(json) is { Entries: { } saved } stored)
            {
                book.entries.AddRange(saved.Where(e => !string.IsNullOrWhiteSpace(e.Id) && !string.IsNullOrWhiteSpace(e.Text)).Take(MaxEntries));
                book.next = Math.Max(stored.Next, book.entries.Select(e => int.TryParse(e.Id.AsSpan(1), out var n) ? n + 1 : 1).DefaultIfEmpty(1).Max());
            }
        }
        catch (JsonException)
        {
            return new MemoryBook();
        }

        return book;
    }

    private sealed record Stored(int Version, int Next, List<MemoryEntry> Entries);
}
