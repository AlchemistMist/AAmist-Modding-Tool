// Author: AAmistAI
using System.Globalization;
using System.Text.RegularExpressions;

namespace MistCore.DataWindow;

public sealed record PinnedReference(string Table, long Id);

/// <summary>Module-independent clipboard format: one (table, id) pair per line.</summary>
public static class PinnedReferenceText
{
    private static readonly Regex Pair = new(@"\(\s*([A-Za-z_][A-Za-z0-9_]*)\s*,\s*([0-9]+)\s*\)");
    public static string Format(IEnumerable<PinnedReference> references)
        => string.Join(Environment.NewLine, references.Select(r => $"({r.Table}, {r.Id})"));

    public static IReadOnlyList<PinnedReference> Parse(string text)
    {
        var result = new List<PinnedReference>();
        var position = 0;
        foreach (Match match in Pair.Matches(text))
        {
            var separator = text[position..match.Index].Trim();
            if (separator.Length > 0 && separator != ",") throw new FormatException("Use (table, id) entries, one per line.");
            if (!long.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 1)
                throw new FormatException("Pinned IDs must be positive whole numbers.");
            result.Add(new PinnedReference(match.Groups[1].Value, id));
            position = match.Index + match.Length;
        }
        if (!string.IsNullOrWhiteSpace(text[position..])) throw new FormatException("Use (table, id) entries, one per line.");
        return result.Distinct().ToList();
    }
}
