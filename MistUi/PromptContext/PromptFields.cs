// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using System.Text;

namespace MistUi.PromptContext;

// Shared text format and clipboard payload. No dependency on game modules.
public sealed class PromptFields
{
    public static string MenuLabel => UiText.Get("Common.CopyForPrompt");
    private const int MaxLength = 6000;
    private const int MaxField = 360;
    private readonly StringBuilder _text = new("Mist Modding Tool");

    public void Add(string label, string? value)
    {
        if (_text.Length >= MaxLength || string.IsNullOrWhiteSpace(value)) return;
        var line = "\n" + OneLine(label, 80) + ": " + OneLine(value, MaxField);
        var remaining = MaxLength - _text.Length;
        if (line.Length <= remaining) _text.Append(line);
        else
        {
            var length = remaining - 1;
            if (length > 0 && char.IsHighSurrogate(line[length - 1])) length--;
            _text.Append(line.AsSpan(0, length)).Append('…');
        }
    }

    public void AddValue(string label, object? value) => Add(label, value switch
    {
        null or DBNull => "NULL",
        string text => text,
        bool flag => flag ? "true" : "false",
        byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal
            => Convert.ToString(value, CultureInfo.InvariantCulture),
        Enum choice => choice.ToString(),
        _ => null
    });

    private static string OneLine(string value, int max)
    {
        var clipped = value.Length > max;
        var length = clipped && char.IsHighSurrogate(value[max - 1]) ? max - 1 : Math.Min(max, value.Length);
        return value[..length].Trim().Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ')
            + (clipped ? "…" : "");
    }

    public override string ToString() => _text.ToString();
}
