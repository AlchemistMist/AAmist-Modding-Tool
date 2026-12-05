// Author: AAmistAI
using MistCore.Localisation;
using MistCore.Db.Game.Editing;
using Microsoft.Data.Sqlite;
namespace MistModules.Quests.Services;

public sealed record QuestDiagnostic(string Severity, string Message)
{
    public string DisplayText => UiText.Format("Quests.QuestDiagnosticWithSeverity", Severity switch
    {
        "Broken" => UiText.Get("Quests.BrokenDiagnosticSeverity"),
        "Disabled" => UiText.Get("Quests.DisabledDiagnosticSeverity"),
        "Check" => UiText.Get("Quests.CheckDiagnosticSeverity"),
        _ => Severity
    }, Message);
}
public sealed partial class QuestsService
{
    public List<QuestDiagnostic> Diagnose(EntityDetail detail)
    {
        using var c = _database.OpenConnection();
        using var tx = c.BeginTransaction(deferred: true);
        return DiagnoseCore(detail, ReferenceChecker(c, tx));
    }

    private static Func<string, long, bool?> ReferenceChecker(SqliteConnection c, SqliteTransaction tx)
    {
        var tables = new HashSet<string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx; cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table'";
            using var reader = cmd.ExecuteReader(); while (reader.Read()) tables.Add(reader.GetString(0));
        }
        var cache = new Dictionary<(string, long), bool?>();
        return (table, id) =>
        {
            if (!tables.Contains(table)) return null;
            if (cache.TryGetValue((table, id), out var found)) return found;
            using var cmd = c.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = $"SELECT EXISTS(SELECT 1 FROM {table} WHERE id=$id)";
            cmd.Parameters.AddWithValue("$id", id);
            return cache[(table, id)] = Convert.ToInt64(cmd.ExecuteScalar()) != 0;
        };
    }

    private List<QuestDiagnostic> DiagnoseCore(EntityDetail detail, Func<string, long, bool?> exists)
    {
        var result = new List<QuestDiagnostic>();
        void Add(string severity, string text) => result.Add(new(severity, text));
        var root = detail.Records.First(r => r.Table == "quest_contexts" && r.Id == detail.Id);
        if (!InfoEnabled(root)) Add("Disabled", UiText.Get("Quests.QuestDisabledDiagnostic"));
        var minimum = EntityValue.Number(root, "min_level");
        var maximum = EntityValue.Number(root, "max_level");
        if (maximum > 0 && minimum > maximum) Add("Broken", UiText.Format("Quests.ImpossibleQuestLevelRange", minimum, maximum));
        var components = detail.Records.Where(r => r.Table == "quest_components" && EntityValue.Number(r, "quest_context_id") == detail.Id).ToList();
        if (components.Count == 0) Add("Broken", UiText.Get("Quests.MissingQuestComponentsDiagnostic"));
        if (components.Count > 0 && !components.Any(r => EntityValue.Number(r, "component_kind_id") == 2))
            Add("Check", UiText.Get("Quests.MissingStartStageDiagnostic"));
        if (components.Count > 0 && !components.Any(r => EntityValue.Number(r, "component_kind_id") == 8))
            Add("Check", UiText.Get("Quests.MissingRewardStageDiagnostic"));
        void CheckReference(EntityRecord row, string column, string table)
        {
            var id = EntityValue.Number(row, column);
            if (id > 0 && exists(table, id) == false)
                Add("Broken", UiText.Format("Quests.QuestMissingRecordReferenceDiagnostic", row.Table, row.Id, column, table, id));
        }
        foreach (var component in components)
        {
            if (!InfoEnabled(component)) Add("Disabled", UiText.Format("Quests.DisabledComponentDiagnostic", StageName(EntityValue.Number(component, "component_kind_id")), component.Id));
            CheckReference(component, "npc_id", "npcs");
            CheckReference(component, "skill_id", "skills");
            foreach (var req in detail.Records.Where(r => r.Table == "unit_reqs" && InfoEnabled(r)
                && EntityValue.Number(r, "owner_id") == component.Id
                && EntityValue.Format(r.Values.GetValueOrDefault("owner_type")) == "QuestComponent"
                && EntityValue.Number(r, "kind_id") is 31 or 32 or 33 or 36 or 37 or 72 or 73))
                CheckReference(req, "value1", "quest_contexts");
            var acts = detail.Records.Where(r => r.Table == "quest_acts" && EntityValue.Number(r, "quest_component_id") == component.Id).ToList();
            foreach (var act in acts)
            {
                var type = EntityValue.Format(act.Values.GetValueOrDefault("act_detail_type"));
                var id = EntityValue.Number(act, "act_detail_id");
                if (!InfoEnabled(act)) { Add("Disabled", UiText.Format("Quests.DisabledActDiagnostic", act.Id, type)); continue; }
                if (!Profile.Dispatches[0].Tables.TryGetValue(type, out var table))
                    Add("Check", UiText.Format("Quests.UnknownActTypeDiagnostic", act.Id, type));
                else if (!detail.Records.Any(r => r.Table == table && r.Id == id))
                    Add("Broken", UiText.Format("Quests.MissingActDefinitionDiagnostic", act.Id, table, id));
                else
                {
                    var payload = detail.Records.First(r => r.Table == table && r.Id == id);
                    // Alias-based objectives do not use their direct target field.
                    var alias = EntityValue.Format(payload.Values.GetValueOrDefault("use_alias")).ToLowerInvariant() is "t" or "true" or "1";
                    if (!alias)
                    {
                        CheckReference(payload, "npc_id", "npcs");
                        CheckReference(payload, "item_id", "items");
                        CheckReference(payload, "doodad_id", "doodad_almighties");
                    }
                    CheckReference(payload, "quest_id", "quest_contexts");
                }
            }
        }
        return result;
    }

    // Read the selected batch only, without loading translations or unrelated relationship graphs.
    private Dictionary<long, List<QuestDiagnostic>> DiagnoseBatch(List<EntitySearchRow> rows)
    {
        if (rows.Count == 0) return new();
        using var c = _database.OpenConnection();
        using var tx = c.BeginTransaction(deferred: true);
        var ids = string.Join(",", rows.Select(r => r.Id));
        var records = new List<EntityRecord>();
        void Read(string table, string where)
        {
            using var cmd = c.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = $"SELECT * FROM {table} WHERE {where}";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var values = Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, i => reader.IsDBNull(i) ? null : (object?)reader.GetValue(i));
                records.Add(new(table, Convert.ToInt64(values["id"]), [], values));
            }
        }
        Read("quest_contexts", $"id IN ({ids})");
        Read("quest_components", $"quest_context_id IN ({ids})");
        Read("quest_acts", $"quest_component_id IN (SELECT id FROM quest_components WHERE quest_context_id IN ({ids}))");
        using (var schema = c.CreateCommand())
        {
            schema.Transaction = tx; schema.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name='unit_reqs' AND type='table'";
            if (Convert.ToInt64(schema.ExecuteScalar()) > 0)
                Read("unit_reqs", $"owner_type='QuestComponent' AND owner_id IN (SELECT id FROM quest_components WHERE quest_context_id IN ({ids}))");
        }
        foreach (var group in records.Where(r => r.Table == "quest_acts").ToList().GroupBy(r => EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type"))))
        {
            if (!Profile.Dispatches[0].Tables.TryGetValue(group.Key, out var table)) continue;
            using var exists = c.CreateCommand(); exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name";
            exists.Parameters.AddWithValue("$name", table);
            if (Convert.ToInt64(exists.ExecuteScalar()) == 0) continue;
            Read(table, "id IN (" + string.Join(",", group.Select(r => EntityValue.Number(r, "act_detail_id")).Distinct()) + ")");
        }
        var checker = ReferenceChecker(c, tx);
        return rows.ToDictionary(r => r.Id, r => DiagnoseCore(new(r.Id, r.Name, records, []), checker));
    }
}
