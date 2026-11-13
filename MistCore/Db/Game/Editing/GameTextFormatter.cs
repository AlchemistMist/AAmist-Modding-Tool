// Author: AAmistAI
using System.Text.RegularExpressions;
using MistCore.DataWindow;

namespace MistCore.Db.Game.Editing;

public sealed record GameTextPart(string Text, EntityInformation? Entity = null);
public sealed record FormattedGameText(string Raw, IReadOnlyList<GameTextPart> Parts)
{
    public string PlainText => string.Concat(Parts.Select(p => p.Text));
}

/// <summary>Formats known client text tokens without executing markup. Unknown tokens remain visible.</summary>
public static class GameTextFormatter
{
    private static readonly Regex Token = new(@"@([A-Z_]+)\((\d+)\)");
    public static FormattedGameText Format(string raw, Func<PinnedReference, EntityInformation> resolve)
    {
        // Client colour spans and reset markers are presentation codes, not prose.
        var text = Regex.Replace(raw, @"\|c[0-9a-fA-F]{8}", "").Replace("|r", "").Replace("|nn;", "");
        text = text.Replace("\\n", "\n");
        var parts = new List<GameTextPart>(); var offset = 0;
        foreach (Match match in Token.Matches(text))
        {
            if (match.Index > offset) parts.Add(new(text[offset..match.Index]));
            var table = match.Groups[1].Value switch
            {
                "NPC_NAME" => "npcs", "ITEM_NAME" => "items", "SKILL_NAME" => "skills",
                "DOODAD_NAME" => "doodad_almighties", "QUEST_NAME" => "quest_contexts", _ => null
            };
            if (table is not null && long.TryParse(match.Groups[2].Value, out var id))
            {
                var entity = resolve(new(table, id));
                parts.Add(entity.Exists ? new(entity.Name, entity) : new(match.Value));
            }
            else parts.Add(new(match.Value));
            offset = match.Index + match.Length;
        }
        if (offset < text.Length) parts.Add(new(text[offset..]));
        return new(raw, parts);
    }
}
