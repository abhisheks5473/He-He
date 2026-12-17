using System.Text;

namespace Saraj.Core.Actions;

/// <summary>Finds the Start menu app the model meant: "edge" → "Microsoft Edge", "settings" → "Settings".</summary>
public static class AppMatcher
{
    /// <summary>The best match, or null; <paramref name="suggestions"/> lists close names either way.</summary>
    public static string? Find(string query, IEnumerable<string> names, out IReadOnlyList<string> suggestions)
    {
        ArgumentNullException.ThrowIfNull(names);
        // An exact name wins outright, before punctuation is dropped ("Notepad++" isn't "Notepad").
        var exact = names.FirstOrDefault(n => string.Equals(n.Trim(), query?.Trim(), StringComparison.OrdinalIgnoreCase));
        var wanted = Normalize(query);
        var scored = names
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => (Name: n, Score: Score(wanted, Normalize(n))))
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Name.Length)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        suggestions = scored.Where(s => s.Score > 0).Take(3).Select(s => s.Name).ToList();
        if (exact is not null)
        {
            return exact;
        }

        return wanted.Length > 0 && scored.Count > 0 && scored[0].Score >= 40 ? scored[0].Name : null;
    }

    /// <summary>Lower case, letters and digits only, single spaces.</summary>
    public static string Normalize(string? text)
    {
        var result = new StringBuilder();
        foreach (var c in (text ?? "").ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                result.Append(c);
            }
            else if (result.Length > 0 && result[^1] != ' ')
            {
                result.Append(' ');
            }
        }

        return result.ToString().Trim();
    }

    private static int Score(string wanted, string name)
    {
        if (wanted.Length == 0 || name.Length == 0)
        {
            return 0;
        }

        if (name == wanted)
        {
            return 100;
        }

        if (name.StartsWith(wanted, StringComparison.Ordinal))
        {
            return 80;
        }

        var words = name.Split(' ');
        if (words.Any(w => w.StartsWith(wanted, StringComparison.Ordinal)) || name.Contains(" " + wanted, StringComparison.Ordinal))
        {
            return 70;
        }

        if (name.Contains(wanted, StringComparison.Ordinal))
        {
            return 60;
        }

        // "the notepad app" names "Notepad".
        if (wanted.Split(' ').Contains(name) || (" " + wanted + " ").Contains(" " + name + " ", StringComparison.Ordinal))
        {
            return 50;
        }

        var allowed = Math.Max(1, wanted.Length / 5);
        if (Distance(wanted, name) <= allowed || words.Any(w => w.Length > 2 && Distance(wanted, w) <= allowed))
        {
            return 40;
        }

        return 0;
    }

    /// <summary>Levenshtein distance.</summary>
    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
