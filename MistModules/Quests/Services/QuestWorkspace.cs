// Author: AAmistAI
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game.Editing;

namespace MistModules.Quests.Services;

public sealed record QuestBox(long Id, string Name, long Level, double X, double Y, string[] Tags);
public sealed record QuestGraphLink(long Source, long Target, string Kind, string Table, long RowId, long ComponentId, long Stage, bool Enabled);
public sealed class QuestDraft
{
    public EntityDetail? Original { get; set; }
    public List<EntityRecord> Records { get; set; } = [];
    public List<string> Added { get; set; } = [];
    public List<string> Removed { get; set; } = [];
    public long Id { get; set; }
    public bool Dirty => Original is null || Added.Count > 0 || Removed.Count > 0 ||
        Original.Records.Any(before => Records.FirstOrDefault(r => r.Key == before.Key) is { } after &&
            before.Values.Any(v => EntityValue.Format(v.Value) != EntityValue.Format(after.Values.GetValueOrDefault(v.Key)) ||
                (v.Value is null) != (after.Values.GetValueOrDefault(v.Key) is null)));
}
public sealed class QuestWorkspace
{
    public List<QuestBox> Quests { get; set; } = [];
    public List<QuestGraphLink> Links { get; set; } = [];
    public List<QuestDraft> Drafts { get; set; } = [];
    public Dictionary<string, double[]> InternalPositions { get; set; } = [];
    public long? SelectedId { get; set; }
    public bool Dirty => Drafts.Any(d => d.Dirty);
    public string Serialize() => JsonSerializer.Serialize(this);
    public static QuestWorkspace Deserialize(string json)
    {
        var result = JsonSerializer.Deserialize<QuestWorkspace>(json) ?? new();
        foreach (var row in result.Drafts.SelectMany(d => d.Records.Concat(d.Original?.Records ?? [])))
            foreach (var key in row.Values.Keys.ToArray())
                if (row.Values[key] is JsonElement e) row.Values[key] = e.ValueKind switch
                { JsonValueKind.Null => null, JsonValueKind.Number => e.TryGetInt64(out var n) ? (object)n : e.GetDouble(), JsonValueKind.True => true, JsonValueKind.False => false, _ => e.GetString() };
        return result;
    }
}
