// Author: AAmistAI
using System.Text.RegularExpressions;
using MistCore.Db.Game.Editing;
using MistCore.DataWindow;

namespace MistModules.Quests.Services;

public sealed record QuestInfoField(string Label, string Value, string? Icon = null, EntityInformation? Entity = null, string? Help = null);
public sealed record QuestInfoAct(long Id, string Name, bool Enabled, List<QuestInfoField> Fields);
public sealed record QuestInfoStep(long Id, string Name, List<QuestInfoField> Fields,
    List<QuestInfoField> Requirements, List<QuestInfoAct> Acts, List<string> Texts, List<FormattedGameText>? FormattedTexts = null);
public sealed record QuestInfo(string Name, List<QuestInfoField> Overview, List<string> Texts,
    List<QuestInfoField> RequiredQuests, List<QuestInfoField> Rewards, List<QuestInfoStep> Steps, List<string> Notes, List<FormattedGameText>? FormattedTexts = null, List<QuestDiagnostic>? Diagnostics = null);

public sealed partial class QuestsService
{
    public static bool InfoEnabled(EntityRecord row) => !row.Values.TryGetValue("enable", out var value)
        || EntityValue.Format(value).ToLowerInvariant() is "t" or "true" or "1";

    public static string InfoLabel(string field)
    {
        if (field == "exp") return "XP";
        var label = Regex.Replace(field.Replace('_', ' '), "(?<=[a-z])(?=[A-Z])", " ");
        return label.Length > 0 ? char.ToUpperInvariant(label[0]) + label[1..] : field;
    }

    private static string? ReferenceTable(string field) => field switch
    {
        "item_id" => "items", "skill_id" => "skills", "npc_id" => "npcs",
        "doodad_id" or "doodad_almighty_id" => "doodad_almighties",
        "quest_id" or "quest_context_id" => "quest_contexts",
        "npc_group_id" or "monster_group_id" => "quest_monster_groups", "item_group_id" => "quest_item_groups",
        "buff_id" => "buffs", "category_id" => "quest_categories", _ => null
    };

    /// <summary>Read-only presentation, separate from the editable relationship graph.</summary>
    public QuestInfo GetInfo(EntityDetail detail)
    {
        using var c = _database.OpenConnection();
        using var tx = c.BeginTransaction(deferred: true);
        using var information = new GameInformationReader(_database);
        HashSet<string> Columns(string table) => information.Columns(table);
        string? Translation(string table, long id, string column) => information.Translate(table, id, column);
        QuestInfoField Reference(string label, string table, long id)
        {
            var reference = information.Resolve(new(table, id));
            return new(label, $"{reference.Name} (#{id})", reference.Icon, reference);
        }
        List<QuestInfoField> Fields(EntityRecord row, params string[] excluded)
        {
            var fields = new List<QuestInfoField>();
            foreach (var col in row.Columns.Where(col => col.Name != "id" && !excluded.Contains(col.Name)))
            {
                var value = row.Values.GetValueOrDefault(col.Name);
                var definition = FieldDefinitions.GetValueOrDefault(row.Table + "." + col.Name);
                if (definition?.EnumTable is { } enumTable)
                    fields.Add(new(InfoLabel(col.Name), $"{information.EnumName(enumTable, EntityValue.Number(row, col.Name), definition.EnumFallback)} (#{EntityValue.Number(row, col.Name)})", Help: definition.Description));
                else if ((definition?.ReferenceTable ?? ReferenceTable(col.Name)) is { } table && EntityValue.Number(row, col.Name) is var id && id > 0)
                    fields.Add(Reference(InfoLabel(col.Name), table, id) with { Help = definition?.Description });
                else if (value is not null)
                    fields.Add(new(InfoLabel(col.Name), col.Type.Contains("bool", StringComparison.OrdinalIgnoreCase)
                        ? (EntityValue.Format(value).ToLowerInvariant() is "t" or "true" or "1" ? "Yes" : "No") : EntityValue.Format(value), Help: definition?.Description));
            }
            return fields;
        }
        var root = detail.Records.Single(r => r.Table == "quest_contexts" && r.Id == detail.Id);
        var overview = Fields(root, "name", "detail_id");
        overview.Insert(0, new("Kind", KindName(EntityValue.Number(root, "detail_id"))));
        var required = new List<QuestInfoField>(); var steps = new List<QuestInfoStep>();
        var rewards = new List<QuestInfoField>();
        foreach (var component in detail.Records.Where(r => r.Table == "quest_components")
            .OrderBy(r => EntityValue.Number(r, "component_kind_id")).ThenBy(r => r.Id))
        {
            var stage = StageName(EntityValue.Number(component, "component_kind_id"));
            var anyRequirement = !component.Values.TryGetValue("or_unit_reqs", out var orValue)
                || EntityValue.Format(orValue).ToLowerInvariant() is "t" or "true" or "1";
            var matching = anyRequirement ? "any requirement" : "all requirements";
            var requirements = new List<QuestInfoField>();
            foreach (var req in detail.Records.Where(r => r.Table == "unit_reqs"
                && EntityValue.Number(r, "owner_id") == component.Id
                && EntityValue.Format(r.Values.GetValueOrDefault("owner_type")) == "QuestComponent").OrderBy(r => r.Id))
            {
                var kind = EntityValue.Number(req, "kind_id");
                var kindDefinition = FieldDefinitions["unit_reqs.kind_id"];
                var kindName = information.EnumName(kindDefinition.EnumTable!, kind, kindDefinition.EnumFallback);
                var raw = $"unit_reqs #{req.Id}: " + string.Join("; ", req.Values.Select(p => $"{p.Key}: {EntityValue.Format(p.Value)}"));
                var state = kind switch
                {
                    31 => "Completed", 32 => "In progress", 33 => "Ready", 36 => "Not completed",
                    37 => "Progress or ready", 72 => "Not in progress", 73 => "Not ready", _ => null
                };
                if (state is not null && EntityValue.Number(req, "value1") is var questId && questId > 0)
                {
                    var field = Reference($"{stage} #{component.Id} ({matching}): {state}" + (InfoEnabled(req) ? "" : " (disabled)"), "quest_contexts", questId);
                    field = field with { Help = raw };
                    required.Add(field); requirements.Add(field);
                }
                else
                {
                    var label = kindName + (InfoEnabled(req) ? "" : " (disabled)");
                    var value1 = EntityValue.Number(req, "value1"); var value2 = EntityValue.Number(req, "value2");
                    var refTable = kind switch { 42 => "system_factions", 9 or 10 => "items", 11 => "skills", 27 => "npcs", 28 => "doodad_almighties", _ => null };
                    if (refTable is not null && value1 > 0) requirements.Add(Reference(label, refTable, value1) with { Help = raw });
                    else if (kind == 1) requirements.Add(new(label, value2 > 0 ? $"{value1} to {value2}" : $"At least {value1}", Help: raw));
                    else requirements.Add(new(label, $"Value1: {value1}; Value2: {value2}; Value3: {EntityValue.Number(req, "value3")}", Help: raw));
                }
            }
            var acts = new List<QuestInfoAct>();
            foreach (var act in detail.Records.Where(r => r.Table == "quest_acts" && EntityValue.Number(r, "quest_component_id") == component.Id).OrderBy(r => r.Id))
            {
                var type = EntityValue.Format(act.Values.GetValueOrDefault("act_detail_type"));
                var payloadId = EntityValue.Number(act, "act_detail_id");
                var table = Profile.Dispatches[0].Tables.GetValueOrDefault(type);
                var payload = detail.Records.FirstOrDefault(r => r.Table == table && r.Id == payloadId);
                var fields = payload is null ? new List<QuestInfoField> { new("Definition", $"Unavailable {type} #{payloadId}") } : Fields(payload);
                var name = InfoLabel(type.Replace("QuestAct", ""));
                acts.Add(new(act.Id, name, InfoEnabled(act), fields));
                // Preserve each act and stage rather than merging selective or conditional rewards.
                if (type.StartsWith("QuestActSupply", StringComparison.Ordinal) && type != "QuestActSupplyRemoveItem")
                {
                    var item = fields.FirstOrDefault(f => f.Label == "Item id");
                    var rewardFields = item is null ? fields : [item with { Value = item.Value
                        + (fields.FirstOrDefault(f => f.Label == "Count") is { } count ? $" x {count.Value}" : "")
                        + (fields.FirstOrDefault(f => f.Label == "Grade id") is { } grade ? $" (grade {grade.Value})" : "") }];
                    foreach (var field in rewardFields)
                        rewards.Add(field with { Label = $"{stage} #{component.Id}: {name} - {field.Label}" + (InfoEnabled(act) ? "" : " (disabled)") });
                }
            }
            var componentTexts = new List<(long Id, string Text, string Kind, bool Enabled)>();
            if (Columns("quest_component_texts").IsSupersetOf(["id", "quest_component_id", "text"]))
            {
                var columns = Columns("quest_component_texts");
                using var cmd = c.CreateCommand(); cmd.Transaction = tx;
                cmd.CommandText = "SELECT id,text," + (columns.Contains("quest_component_text_kind_id") ? "quest_component_text_kind_id" : "0")
                    + "," + (columns.Contains("enable") ? "enable" : "'t'") + " FROM quest_component_texts WHERE quest_component_id=$id ORDER BY id";
                cmd.Parameters.AddWithValue("$id", component.Id);
                using var r = cmd.ExecuteReader();
                while (r.Read()) componentTexts.Add((r.GetInt64(0), r.IsDBNull(1) ? "" : r.GetString(1),
                    Convert.ToInt64(r.GetValue(2)) switch { 4 => "Summary", 5 => "Body", 6 => "Team message", 7 => "Media", _ => "Text" },
                    EntityValue.Format(r.GetValue(3)).ToLowerInvariant() is "t" or "true" or "1"));
            }
            var stepTexts = componentTexts.Select(t => $"{t.Kind}" + (t.Enabled ? "" : " (disabled)") + ": "
                + (Translation("quest_component_texts", t.Id, "text") ?? t.Text)).ToList();
            var formattedStepTexts = stepTexts.Select(t => GameTextFormatter.Format(t, information.Resolve)).ToList();
            steps.Add(new(component.Id, stage, Fields(component, "quest_context_id", "component_kind_id"), requirements, acts,
                formattedStepTexts.Select(t => t.PlainText).ToList(), formattedStepTexts));
        }
        var enabledTypes = detail.Records.Where(r => r.Table == "quest_acts" && InfoEnabled(r))
            .Where(r => Profile.Dispatches[0].Tables.TryGetValue(EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")), out var table)
                && detail.Records.Any(payload => payload.Table == table && payload.Id == EntityValue.Number(r, "act_detail_id")))
            .Select(r => EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type"))).ToHashSet();
        var supply = detail.Records.FirstOrDefault(r => r.Table == "quest_supplies" && EntityValue.Number(r, "level") == EntityValue.Number(root, "level"));
        var degree = EntityValue.Number(root, "degree");
        var multiplier = degree switch { 0 or 1 => 0.5f, 2 => 0.75f, 3 => 1f, 4 => 1.25f, _ => 1.5f };
        foreach (var (type, column, label) in new[] { ("QuestActSupplyExp", "exp", "XP"), ("QuestActSupplyCopper", "copper", "Copper") })
        {
            if (enabledTypes.Contains(type)) rewards.Insert(0, new($"Default {label}", "Replaced by explicit reward acts (including zero values)"));
            else if (EntityValue.Number(root, "level") <= 0) rewards.Insert(0, new($"Default {label}", "0 (quest level is zero)"));
            else if (supply is null) rewards.Insert(0, new($"Default {label}", "Unavailable - no level-based supply definition"));
            else rewards.Insert(0, new($"Default {label}", $"{(int)(EntityValue.Number(supply, column) * multiplier):N0} (base {EntityValue.Number(supply, column):N0} x degree multiplier {multiplier})"));
        }
        var texts = detail.Records.Where(r => r.Table == "quest_context_texts").OrderBy(r => r.Id)
            .Select(r => (EntityValue.Number(r, "quest_context_text_kind_id") switch
                { 1 => "Summary", 2 => "Body", 3 => "Accept", 4 => "Complete", 5 => "Media", _ => $"Text #{r.Id}" }) + ": "
                + (Translation(r.Table, r.Id, "text") ?? EntityValue.Format(r.Values.GetValueOrDefault("text"))))
            .Where(s => !s.EndsWith(": ")).ToList();
        var notes = detail.Notes.ToList();
        notes.Add("Reward values are database definitions. Early completion, overachievement and server rates can change the payout. Supply acts may run before the Reward stage.");
        tx.Commit();
        var formattedTexts = texts.Select(t => GameTextFormatter.Format(t, information.Resolve)).ToList();
        return new(detail.Name, overview, formattedTexts.Select(t => t.PlainText).ToList(), required, rewards, steps, notes, formattedTexts, Diagnose(detail));
    }
}
