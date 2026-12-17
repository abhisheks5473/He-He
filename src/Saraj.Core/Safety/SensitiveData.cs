using System.Text.RegularExpressions;

namespace Saraj.Core.Safety;

/// <summary>
/// Spots text that looks like a payment card or an ID number, which Saraj never types. Checks use the numbers'
/// own check digits where they have one (Luhn for cards, Verhoeff for Aadhaar), so ordinary numbers such as
/// phone numbers, order numbers and amounts aren't caught.
/// </summary>
public static partial class SensitiveData
{
    /// <summary>What kind of sensitive number the text contains, or null.</summary>
    public static string? Find(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        foreach (Match m in DigitRun().Matches(text))
        {
            var digits = new string(m.Value.Where(char.IsAsciiDigit).ToArray());
            if (digits.Length is >= 13 and <= 19 && Luhn(digits) && !AllSame(digits))
            {
                return "a payment card number";
            }

            if (digits.Length == 12 && digits[0] is >= '2' and <= '9' && Verhoeff(digits) && !AllSame(digits))
            {
                return "an Aadhaar number";
            }
        }

        if (Ssn().IsMatch(text))
        {
            return "a US Social Security number";
        }

        if (Pan().IsMatch(text))
        {
            return "a PAN number";
        }

        return null;
    }

    public static bool Luhn(string digits)
    {
        var sum = 0;
        var doubleIt = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var d = digits[i] - '0';
            if (doubleIt)
            {
                d *= 2;
                if (d > 9)
                {
                    d -= 9;
                }
            }

            sum += d;
            doubleIt = !doubleIt;
        }

        return sum % 10 == 0;
    }

    public static bool Verhoeff(string digits)
    {
        var c = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            c = Multiply[c, Permute[i % 8, digits[digits.Length - 1 - i] - '0']];
        }

        return c == 0;
    }

    private static bool AllSame(string digits) => digits.All(d => d == digits[0]);

    /// <summary>Digits, optionally grouped by single spaces or dashes ("4111 1111 1111 1111").</summary>
    [GeneratedRegex(@"(?<![\d-])\d(?:[ -]?\d){11,18}(?![\d-])")]
    private static partial Regex DigitRun();

    [GeneratedRegex(@"(?<!\d)(?!000|666|9\d\d)\d{3}-(?!00)\d{2}-(?!0000)\d{4}(?!\d)")]
    private static partial Regex Ssn();

    /// <summary>Five letters (the fourth names the holder type), four digits, one letter.</summary>
    [GeneratedRegex(@"\b[A-Z]{3}[ABCFGHLJPT][A-Z]\d{4}[A-Z]\b")]
    private static partial Regex Pan();

    private static readonly int[,] Multiply =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 2, 3, 4, 0, 6, 7, 8, 9, 5 }, { 2, 3, 4, 0, 1, 7, 8, 9, 5, 6 },
        { 3, 4, 0, 1, 2, 8, 9, 5, 6, 7 }, { 4, 0, 1, 2, 3, 9, 5, 6, 7, 8 }, { 5, 9, 8, 7, 6, 0, 4, 3, 2, 1 },
        { 6, 5, 9, 8, 7, 1, 0, 4, 3, 2 }, { 7, 6, 5, 9, 8, 2, 1, 0, 4, 3 }, { 8, 7, 6, 5, 9, 3, 2, 1, 0, 4 },
        { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0 },
    };

    private static readonly int[,] Permute =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 5, 7, 6, 2, 8, 3, 0, 9, 4 }, { 5, 8, 0, 3, 7, 9, 6, 1, 4, 2 },
        { 8, 9, 1, 6, 0, 4, 3, 5, 2, 7 }, { 9, 4, 5, 3, 1, 2, 6, 8, 7, 0 }, { 4, 2, 8, 6, 5, 7, 3, 9, 0, 1 },
        { 2, 7, 9, 3, 8, 0, 6, 4, 1, 5 }, { 7, 0, 4, 6, 9, 1, 3, 2, 5, 8 },
    };
}
