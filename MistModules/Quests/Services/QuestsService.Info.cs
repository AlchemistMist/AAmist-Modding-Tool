// Author: AAmistAI
using MistCore.Localisation;
using System.Text.RegularExpressions;
using MistCore.Db.Game.Editing;
using MistCore.DataWindow;

namespace MistModules.Quests.Services;

public sealed record QuestInfoField(string Label, string Value, string? Icon = null, EntityInformation? Entity = null, string? Help = null, string? FieldKey = null, bool IsTrivial = false);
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
        if (field == "exp") return UiText.Get("Quests.Field.exp");
        var label = Regex.Replace(field.Replace('_', ' '), "(?<=[a-z])(?=[A-Z])", " ");
        return UiText.GetOrDefault("Quests.Field." + field, label.Length > 0 ? char.ToUpperInvariant(label[0]) + label[1..] : field);
    }

    // Handler names and schema tables are IDs; only the display labels follow the UI language.
    public static string ActDisplayName(string type, bool includeDispatchKind = false)
    {
        var handler = type.StartsWith("QuestAct", StringComparison.Ordinal) ? type["QuestAct".Length..] : type;
        var kind = handler.StartsWith("Con", StringComparison.Ordinal) ? "Con"
            : handler.StartsWith("Obj", StringComparison.Ordinal) ? "Obj" : "";
        var display = UiText.GetOrDefault("Quests.Act." + handler, InfoLabel(handler[kind.Length..]));
        return includeDispatchKind && kind.Length > 0
            ? UiText.Format(kind == "Con" ? "Quests.ActConditionDisplay" : "Quests.ActObjectiveDisplay", display)
            : display;
    }

    public static string ReferenceTableLabel(string table) =>
        UiText.GetOrDefault("Quests.Reference." + table, table.Replace('_', ' '));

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
                    fields.Add(new(InfoLabel(col.Name), $"{information.EnumName(enumTable, EntityValue.Number(row, col.Name), definition.EnumFallback)} (#{EntityValue.Number(row, col.Name)})", Help: definition.Description, FieldKey: col.Name));
                else if ((definition?.ReferenceTable ?? ReferenceTable(col.Name)) is { } table && EntityValue.Number(row, col.Name) is var id && id > 0)
                    fields.Add(Reference(InfoLabel(col.Name), table, id) with { Help = definition?.Description, FieldKey = col.Name });
                else if (value is not null)
                    fields.Add(new(InfoLabel(col.Name), col.Type.Contains("bool", StringComparison.OrdinalIgnoreCase)
                        ? (EntityValue.Format(value).ToLowerInvariant() is "t" or "true" or "1" ? UiText.Get("Quests.YesValue") : UiText.Get("Quests.NoValue")) : EntityValue.Format(value), Help: definition?.Description, FieldKey: col.Name,
                        IsTrivial: col.Type.Contains("bool", StringComparison.OrdinalIgnoreCase) || EntityValue.Format(value) is "0" or ""));
            }
            return fields;
        }
        var root = detail.Records.Single(r => r.Table == "quest_contexts" && r.Id == detail.Id);
        var overview = Fields(root, "name", "detail_id");
        overview.Insert(0, new(UiText.Get("Quests.QuestKindHeading"), KindName(EntityValue.Number(root, "detail_id")), FieldKey: "detail_id"));
        var required = new List<QuestInfoField>(); var steps = new List<QuestInfoStep>();
        var rewards = new List<QuestInfoField>();
        foreach (var component in detail.Records.Where(r => r.Table == "quest_components")
            .OrderBy(r => EntityValue.Number(r, "component_kind_id")).ThenBy(r => r.Id))
        {
            var stage = StageName(EntityValue.Number(component, "component_kind_id"));
            var anyRequirement = !component.Values.TryGetValue("or_unit_reqs", out var orValue)
                || EntityValue.Format(orValue).ToLowerInvariant() is "t" or "true" or "1";
            var matching = anyRequirement ? UiText.Get("Quests.AnyRequirementText") : UiText.Get("Quests.AllRequirementsText");
            var requirements = new List<QuestInfoField>();
            foreach (var req in detail.Records.Where(r => r.Table == "unit_reqs"
                && EntityValue.Number(r, "owner_id") == component.Id
                && EntityValue.Format(r.Values.GetValueOrDefault("owner_type")) == "QuestComponent").OrderBy(r => r.Id))
            {
                var kind = EntityValue.Number(req, "kind_id");
                var kindDefinition = FieldDefinitions["unit_reqs.kind_id"];
                var kindName = information.EnumName(kindDefinition.EnumTable!, kind, kindDefinition.EnumFallback);
                var raw = $"unit_reqs #{req.Id}: " + string.Join("; ", req.Values.Select(p => $"{p.Key}: {EntityValue.Format(p.Value)}"));
                var state = kind is 31 or 32 or 33 or 36 or 37 or 72 or 73
                    ? DisplayLinkKind(RequirementState(kind)) : null;
                if (state is not null && EntityValue.Number(req, "value1") is var questId && questId > 0)
                {
                    var field = Reference(UiText.Format("Quests.QuestRequirementHeading", stage, component.Id, matching, state, InfoEnabled(req) ? "" : UiText.Get("Quests.DisabledSuffix")), "quest_contexts", questId);
                    field = field with { Help = raw };
                    required.Add(field); requirements.Add(field);
                }
                else
                {
                    var label = kindName + (InfoEnabled(req) ? "" : UiText.Get("Quests.DisabledSuffix"));
                    var value1 = EntityValue.Number(req, "value1"); var value2 = EntityValue.Number(req, "value2");
                    var refTable = kind switch { 42 => "system_factions", 9 or 10 => "items", 11 => "skills", 27 => "npcs", 28 => "doodad_almighties", _ => null };
                    if (refTable is not null && value1 > 0) requirements.Add(Reference(label, refTable, value1) with { Help = raw });
                    else if (kind == 1) requirements.Add(new(label, value2 > 0 ? UiText.Format("Quests.QuestLevelRequirementRange", value1, value2) : UiText.Format("Quests.QuestLevelRequirementMinimum", value1), Help: raw));
                    else requirements.Add(new(label, UiText.Format("Quests.RequirementParameterValues", value1, value2, EntityValue.Number(req, "value3")), Help: raw));
                }
            }
            var acts = new List<QuestInfoAct>();
            foreach (var act in detail.Records.Where(r => r.Table == "quest_acts" && EntityValue.Number(r, "quest_component_id") == component.Id).OrderBy(r => r.Id))
            {
                var type = EntityValue.Format(act.Values.GetValueOrDefault("act_detail_type"));
                var payloadId = EntityValue.Number(act, "act_detail_id");
                var table = Profile.Dispatches[0].Tables.GetValueOrDefault(type);
                var payload = detail.Records.FirstOrDefault(r => r.Table == table && r.Id == payloadId);
                var fields = payload is null ? new List<QuestInfoField> { new(UiText.Get("Quests.QuestActDefinitionLabel"), UiText.Format("Quests.MissingQuestActDefinitionValue", type, payloadId), FieldKey: "definition") } : Fields(payload);
                var name = ActDisplayName(type, includeDispatchKind: true);
                acts.Add(new(act.Id, name, InfoEnabled(act), fields));
                // Preserve each act and stage rather than merging selective or conditional rewards.
                if (type.StartsWith("QuestActSupply", StringComparison.Ordinal) && type != "QuestActSupplyRemoveItem")
                {
                    var item = fields.FirstOrDefault(f => f.FieldKey == "item_id");
                    var rewardFields = item is null ? fields : [item with { Value = item.Value
                        + (fields.FirstOrDefault(f => f.FieldKey == "count") is { } count ? UiText.Format("Quests.RewardQuantitySuffix", count.Value) : "")
                        + (fields.FirstOrDefault(f => f.FieldKey == "grade_id") is { } grade ? UiText.Format("Quests.RewardGradeSuffix", grade.Value) : "") }];
                    foreach (var field in rewardFields)
                        rewards.Add(field with { Label = UiText.Format("Quests.QuestRewardActLabel", stage, component.Id, name, field.Label, InfoEnabled(act) ? "" : UiText.Get("Quests.DisabledSuffix")) });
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
                    Convert.ToInt64(r.GetValue(2)) switch { 4 => UiText.Get("Quests.StorySummary"), 5 => UiText.Get("Quests.StoryBody"), 6 => UiText.Get("Quests.StoryTeamMessage"), 7 => UiText.Get("Quests.StoryMedia"), _ => UiText.Get("Quests.StoryText") },
                    EntityValue.Format(r.GetValue(3)).ToLowerInvariant() is "t" or "true" or "1"));
            }
            var stepTexts = componentTexts.Select(t => UiText.Format("Quests.QuestStoryTextWithKind",
                t.Kind, t.Enabled ? "" : UiText.Get("Quests.DisabledSuffix"), Translation("quest_component_texts", t.Id, "text") ?? t.Text)).ToList();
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
        foreach (var (type, column, label) in new[] { ("QuestActSupplyExp", "exp", UiText.Get("Quests.XpLabel")), ("QuestActSupplyCopper", "copper", UiText.Get("Quests.CopperLabel")) })
        {
            if (enabledTypes.Contains(type)) rewards.Insert(0, new(UiText.Format("Quests.DefaultRewardLabel", label), UiText.Get("Quests.DefaultRewardReplaced")));
            else if (EntityValue.Number(root, "level") <= 0) rewards.Insert(0, new(UiText.Format("Quests.DefaultRewardLabel", label), UiText.Get("Quests.DefaultRewardLevelZero")));
            else if (supply is null) rewards.Insert(0, new(UiText.Format("Quests.DefaultRewardLabel", label), UiText.Get("Quests.DefaultSupplyDefinitionUnavailable")));
            else rewards.Insert(0, new(UiText.Format("Quests.DefaultRewardLabel", label), UiText.Format("Quests.DefaultRewardFormula", (int)(EntityValue.Number(supply, column) * multiplier), EntityValue.Number(supply, column), multiplier)));
        }
        var texts = detail.Records.Where(r => r.Table == "quest_context_texts").OrderBy(r => r.Id)
            .Select(r => (Kind: EntityValue.Number(r, "quest_context_text_kind_id") switch
            {
                1 => UiText.Get("Quests.StorySummary"), 2 => UiText.Get("Quests.StoryBody"),
                3 => UiText.Get("Quests.StoryAccept"), 4 => UiText.Get("Quests.StoryComplete"),
                5 => UiText.Get("Quests.StoryMedia"), _ => UiText.Format("Quests.StoryTextNumber", r.Id)
            }, Text: Translation(r.Table, r.Id, "text") ?? EntityValue.Format(r.Values.GetValueOrDefault("text"))))
            .Where(s => s.Text.Length > 0).Select(s => UiText.Format("Quests.QuestStoryTextWithKind", s.Kind, "", s.Text)).ToList();
        var notes = detail.Notes.ToList();
        notes.Add(UiText.Get("Quests.QuestRewardDefinitionNote"));
        tx.Commit();
        var formattedTexts = texts.Select(t => GameTextFormatter.Format(t, information.Resolve)).ToList();
        return new(detail.Name, overview, formattedTexts.Select(t => t.PlainText).ToList(), required, rewards, steps, notes, formattedTexts, Diagnose(detail));
    }
}
