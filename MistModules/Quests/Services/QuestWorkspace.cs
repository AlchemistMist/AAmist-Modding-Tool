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

public sealed partial class QuestsService
{
    public GameInformationReader OpenInformation() => new(_database);
    public EntityPage SearchReferences(string table, string query, long? after = null)
    {
        if (!FieldDefinitions.Values.Any(d => d.ReferenceTable == table) && table is not ("npcs" or "items" or "quest_monster_groups")) throw new ArgumentException("Unsupported reference table.");
        return new EntityService(_database, new(table, table, [], [], [])).Search(query, after);
    }
    public IReadOnlyList<long> MonsterGroupMembers(long id)
    {
        using var c = _database.OpenConnection();
        if (!HasTable(c, null, "quest_monster_npcs")) return [];
        using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT npc_id FROM quest_monster_npcs WHERE quest_monster_group_id=$id ORDER BY id";
        cmd.Parameters.AddWithValue("$id", id); using var r = cmd.ExecuteReader(); var ids = new List<long>(); while (r.Read()) ids.Add(r.GetInt64(0)); return ids;
    }
    public (long? Xp, long? Copper) StandardReward(long level, long degree)
    {
        if (level <= 0) return (0, 0);
        using var c = _database.OpenConnection(); if (!HasTable(c, null, "quest_supplies")) return (null, null);
        using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT exp,copper FROM quest_supplies WHERE level=$level ORDER BY id LIMIT 1"; cmd.Parameters.AddWithValue("$level", level);
        using var r = cmd.ExecuteReader(); if (!r.Read()) return (null, null);
        var multiplier = degree switch { 0 or 1 => .5f, 2 => .75f, 3 => 1f, 4 => 1.25f, _ => 1.5f };
        return ((long)(Convert.ToInt64(r.GetValue(0)) * multiplier), (long)(Convert.ToInt64(r.GetValue(1)) * multiplier));
    }
    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
    private static SqliteCommand EditCommand(SqliteConnection c, SqliteTransaction? tx, string sql)
    { var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql; return cmd; }
    private static bool HasTable(SqliteConnection c, SqliteTransaction? tx, string table)
    {
        using var cmd = EditCommand(c, tx, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$table");
        cmd.Parameters.AddWithValue("$table", table); return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }
    private static bool HasColumns(SqliteConnection c, SqliteTransaction? tx, string table, params string[] columns)
    {
        using var cmd = EditCommand(c, tx, $"PRAGMA table_info({Quote(table)})"); using var reader = cmd.ExecuteReader();
        var found = new HashSet<string>(); while (reader.Read()) found.Add(reader.GetString(1)); return columns.All(found.Contains);
    }
    public (List<QuestBox> Quests, List<QuestGraphLink> Links) ReadGraph()
    {
        using var c = _database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        var boxes = new List<QuestBox>(); var links = new List<QuestGraphLink>();
        var localized = HasColumns(c, tx, "localized_texts", "tbl_name", "tbl_column_name", "idx", "en_us");
        var names = localized ? "WITH names AS MATERIALIZED (SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts WHERE tbl_name='quest_contexts' AND tbl_column_name='name' GROUP BY idx) " : "";
        using (var cmd = EditCommand(c, tx, names + "SELECT q.id," + (localized ? "COALESCE(n.name,q.name,'')" : "COALESCE(q.name,'')") + ",COALESCE(q.level,0) FROM quest_contexts q " + (localized ? "LEFT JOIN names n ON n.idx=q.id " : "") + "ORDER BY q.id"))
        {
            using var r = cmd.ExecuteReader(); while (r.Read()) boxes.Add(new(r.GetInt64(0), r.GetString(1), r.GetInt64(2), 0, 0, []));
        }
        if (HasTable(c, tx, "unit_reqs"))
        {
            using var cmd = EditCommand(c, tx, "SELECT r.value1,c.quest_context_id,r.id,c.id,c.component_kind_id,r.kind_id,r.enable "
                + "FROM unit_reqs r JOIN quest_components c ON c.id=r.owner_id WHERE r.owner_type='QuestComponent' AND r.kind_id IN (31,32,33,36,37,72,73)");
            using var r = cmd.ExecuteReader(); while (r.Read()) links.Add(new(r.GetInt64(0), r.GetInt64(1), RequirementState(r.GetInt64(5)), "unit_reqs", r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), Flag(r.GetValue(6))));
        }
        if (HasTable(c, tx, "quest_act_con_accept_components"))
        {
            using var cmd = EditCommand(c, tx, "SELECT c.quest_context_id,p.quest_context_id,a.id,c.id,c.component_kind_id,a.enable FROM quest_acts a "
                + "JOIN quest_components c ON c.id=a.quest_component_id JOIN quest_act_con_accept_components p ON p.id=a.act_detail_id "
                + "WHERE a.act_detail_type='QuestActConAcceptComponent' AND c.component_kind_id=8 AND c.quest_context_id<>p.quest_context_id");
            using var r = cmd.ExecuteReader(); while (r.Read()) links.Add(new(r.GetInt64(0), r.GetInt64(1), "Auto-accept", "quest_acts", r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), Flag(r.GetValue(5))));
        }
        tx.Commit(); return (boxes, links);
    }
    public static bool Flag(object? value) => EntityValue.Format(value).ToLowerInvariant() is "t" or "true" or "1";
    public static string RequirementState(long kind) => kind switch
    { 31 => "Completed", 32 => "In progress", 33 => "Ready", 36 => "Not completed", 37 => "Progress or ready", 72 => "Not in progress", 73 => "Not ready", _ => $"Requirement {kind}" };
    public void IncludeChain(QuestWorkspace workspace, long seed)
    {
        var graph = ReadGraph(); var byId = graph.Quests.ToDictionary(q => q.Id);
        if (!byId.ContainsKey(seed)) throw new ArgumentException("The selected quest does not exist.");
        var adjacency = new Dictionary<long, HashSet<long>>();
        foreach (var link in graph.Links.Where(l => l.Enabled && l.Source != l.Target && l.Kind is "Completed" or "Auto-accept"))
        {
            if (!adjacency.TryGetValue(link.Source, out var from)) adjacency[link.Source] = from = [];
            if (!adjacency.TryGetValue(link.Target, out var to)) adjacency[link.Target] = to = [];
            from.Add(link.Target); to.Add(link.Source);
        }
        var ids = new HashSet<long>(); var pending = new Queue<long>(); pending.Enqueue(seed);
        while (pending.TryDequeue(out var id))
            if (byId.ContainsKey(id) && ids.Add(id)) foreach (var next in adjacency.GetValueOrDefault(id) ?? []) pending.Enqueue(next);
        var tags = GetTagIndex();
        foreach (var id in ids.Order())
            if (!workspace.Quests.Any(q => q.Id == id))
            {
                var n = workspace.Quests.Count;
                workspace.Quests.Add(byId[id] with { X = n % 5 * 280, Y = n / 5 * 140, Tags = (tags.GetValueOrDefault(id) ?? []).ToArray() });
            }
        // Import only rows not owned by an existing draft. Never rebuild membership from reachability.
        foreach (var link in graph.Links.Where(l => workspace.Quests.Any(q => q.Id == l.Source) && workspace.Quests.Any(q => q.Id == l.Target)))
        {
            var owner = link.Table == "unit_reqs" ? link.Target : link.Source;
            if (!workspace.Drafts.Any(d => d.Id == owner) && !workspace.Links.Any(l => l.Table == link.Table && l.RowId == link.RowId)) workspace.Links.Add(link);
        }
        workspace.SelectedId = seed;
    }
    public QuestDraft Draft(QuestWorkspace workspace, long id)
    {
        var draft = workspace.Drafts.FirstOrDefault(d => d.Id == id);
        if (draft != null) return draft;
        var detail = Load(id);
        draft = new() { Id = id, Original = detail, Records = detail.Records.Select(CloneRecord).ToList() };
        workspace.Drafts.Add(draft); return draft;
    }
    public static EntityRecord CloneRecord(EntityRecord row) => row with { Columns = row.Columns.ToList(), Values = new(row.Values) };
    public void SetField(QuestDraft draft, EntityRecord row, EntityColumn column, string text, bool isNull = false)
    {
        if (IsReadOnly(row, column)) throw new ArgumentException("This identity or ownership field cannot be changed.");
        if (!IsQuestOwned(row)) throw new ArgumentException("This is a shared definition. Open it in its own editor.");
        if (Profile.Dispatches[0].Tables.Values.Contains(row.Table) && IsSharedPayload(row))
            throw new ArgumentException("This act payload is shared. Make a local copy of its act before changing it.");
        row.Values[column.Name] = EntityValue.Parse(column, text, isNull, row.Values.GetValueOrDefault(column.Name));
        if (row.Table == "quest_contexts" && column.Name == "name")
            foreach (var translation in draft.Records.Where(r => r.Table == "localized_texts" && EntityValue.Format(r.Values.GetValueOrDefault("tbl_name")) == "quest_contexts" &&
                EntityValue.Number(r, "idx") == draft.Id && EntityValue.Format(r.Values.GetValueOrDefault("tbl_column_name")) == "name" && r.Values.ContainsKey("en_us")))
                translation.Values["en_us"] = isNull ? null : text;
    }
    public bool IsQuestOwned(EntityRecord row) => row.Table is "quest_contexts" or "quest_components" or "quest_acts" or "unit_reqs" or "quest_context_texts" or "quest_component_texts" ||
        row.Table == "localized_texts" && EntityValue.Format(row.Values.GetValueOrDefault("tbl_name")) is "quest_contexts" or "quest_context_texts" or "quest_component_texts" ||
        Profile.Dispatches[0].Tables.Values.Contains(row.Table);
    public bool IsSharedPayload(EntityRecord row)
    {
        var types = Profile.Dispatches[0].Tables.Where(p => p.Value == row.Table).Select(p => p.Key).ToArray();
        if (types.Length == 0) return false;
        using var c = _database.OpenConnection();
        using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT COUNT(*) FROM quest_acts WHERE act_detail_id=$id AND act_detail_type IN (SELECT value FROM json_each($types))";
        cmd.Parameters.AddWithValue("$id", row.Id); cmd.Parameters.AddWithValue("$types", JsonSerializer.Serialize(types));
        return Convert.ToInt64(cmd.ExecuteScalar()) > 1;
    }
    private long Allocate(QuestWorkspace workspace, string table)
    {
        using var c = _database.OpenConnection(); using var cmd = c.CreateCommand(); cmd.CommandText = $"SELECT COALESCE(MAX(id),0) FROM {Quote(table)}";
        var max = Convert.ToInt64(cmd.ExecuteScalar());
        return Math.Max(max, workspace.Drafts.SelectMany(d => d.Records).Where(r => r.Table == table).Select(r => r.Id).DefaultIfEmpty(0).Max()) + 1;
    }
    private EntityRecord NewRow(QuestWorkspace workspace, string table, IReadOnlyDictionary<string, object?> values)
    {
        using var c = _database.OpenConnection(); using var cmd = c.CreateCommand(); cmd.CommandText = $"PRAGMA table_info({Quote(table)})";
        var columns = new List<EntityColumn>(); var defaults = new Dictionary<string, string?>();
        using (var r = cmd.ExecuteReader()) while (r.Read())
        {
            columns.Add(new(r.GetString(1), r.GetString(2), r.GetInt64(3) != 0, r.GetInt64(5) != 0));
            defaults[r.GetString(1)] = r.IsDBNull(4) ? null : r.GetString(4);
        }
        if (!columns.Any(col => col.Name == "id")) throw new InvalidOperationException($"Missing table {table}.");
        var fields = new Dictionary<string, object?>();
        foreach (var col in columns)
        {
            if (col.Name == "id") continue;
            if (values.TryGetValue(col.Name, out var value)) fields[col.Name] = value;
            else if (defaults[col.Name] is { } sql)
            {
                using var def = c.CreateCommand(); def.CommandText = "SELECT " + sql; var result = def.ExecuteScalar(); fields[col.Name] = result is DBNull ? null : result;
            }
            else fields[col.Name] = !col.NotNull ? null : col.Type.Contains("int", StringComparison.OrdinalIgnoreCase) || col.Type.Contains("real", StringComparison.OrdinalIgnoreCase) ? 0L : "";
        }
        var id = Allocate(workspace, table); fields["id"] = id; return new(table, id, columns, fields);
    }
    private static void AddRow(QuestDraft draft, EntityRecord row) { draft.Records.Add(row); draft.Added.Add(row.Key); }
    public QuestDraft NewQuest(QuestWorkspace workspace, string name = "New quest")
    {
        var root = NewRow(workspace, "quest_contexts", new Dictionary<string, object?> { ["name"] = name, ["level"] = 1L, ["degree"] = 3L, ["detail_id"] = 1L, ["category_id"] = 0L });
        var draft = new QuestDraft { Id = root.Id }; workspace.Drafts.Add(draft); AddRow(draft, root);
        foreach (var kind in new[] { 2L, 4L, 6L, 8L }) AddComponent(workspace, draft, kind);
        workspace.Quests.Add(new(root.Id, name, 1, workspace.Quests.Count % 5 * 280, workspace.Quests.Count / 5 * 140, []));
        workspace.SelectedId = root.Id; return draft;
    }
    public EntityRecord AddComponent(QuestWorkspace workspace, QuestDraft draft, long stage)
    {
        if (stage is < 1 or > 8) throw new ArgumentException("Invalid component stage.");
        var row = NewRow(workspace, "quest_components", new Dictionary<string, object?> { ["quest_context_id"] = draft.Id, ["component_kind_id"] = stage, ["or_unit_reqs"] = "f", ["next_component"] = 0L });
        AddRow(draft, row); return row;
    }
    public EntityRecord AddAct(QuestWorkspace workspace, QuestDraft draft, long component, string type)
    {
        if (!draft.Records.Any(r => r.Table == "quest_components" && r.Id == component)) throw new ArgumentException("Select an owned component.");
        if (!Profile.Dispatches[0].Tables.TryGetValue(type, out var table)) throw new ArgumentException("Unknown act type.");
        var payload = NewRow(workspace, table, new Dictionary<string, object?> { ["count"] = 1L, ["exp"] = 0L, ["amount"] = 0L, ["limit_time"] = 300000L }); AddRow(draft, payload);
        var row = NewRow(workspace, "quest_acts", new Dictionary<string, object?> { ["quest_component_id"] = component, ["act_detail_type"] = type, ["act_detail_id"] = payload.Id, ["enable"] = "t" });
        AddRow(draft, row); return row;
    }
    public QuestDraft CloneQuest(QuestWorkspace workspace, long source)
    {
        var original = Draft(workspace, source);
        var acts = original.Records.Where(r => r.Table == "quest_acts").ToArray();
        foreach (var act in acts)
        {
            var type = EntityValue.Format(act.Values["act_detail_type"]);
            if (!Profile.Dispatches[0].Tables.TryGetValue(type, out var target) ||
                !original.Records.Any(r => r.Table == target && r.Id == EntityValue.Number(act, "act_detail_id")))
                throw new ArgumentException("Cannot clone a quest with unmapped or missing act payloads. Inspect its definitions first.");
        }
        var root = original.Records.Single(r => r.Table == "quest_contexts" && r.Id == source);
        var copy = NewRow(workspace, root.Table, root.Values); copy.Values["name"] = EntityValue.Format(root.Values["name"]) + " (copy)";
        var draft = new QuestDraft { Id = copy.Id }; workspace.Drafts.Add(draft); AddRow(draft, copy);
        var map = new Dictionary<(string Table, long Id), EntityRecord> { [(root.Table, root.Id)] = copy };
        var clonedActs = acts.Where(a => !original.Records.Any(c => c.Table == "quest_components" && c.Id == EntityValue.Number(a, "quest_component_id") &&
            EntityValue.Number(c, "component_kind_id") == 8 && EntityValue.Format(a.Values["act_detail_type"]) == "QuestActConAcceptComponent")).ToArray();
        var payloadKeys = clonedActs.Select(a => (Profile.Dispatches[0].Tables[EntityValue.Format(a.Values["act_detail_type"])], EntityValue.Number(a, "act_detail_id"))).ToHashSet();
        foreach (var row in original.Records.Where(r => IsQuestOwned(r) && r.Key != root.Key && r.Table != "localized_texts"))
        {
            if (row.Table == "quest_acts" && !clonedActs.Contains(row)) continue;
            if (row.Table == "unit_reqs" && EntityValue.Number(row, "kind_id") is 31 or 32 or 33 or 36 or 37 or 72 or 73) continue;
            if (Profile.Dispatches[0].Tables.Values.Contains(row.Table) && !payloadKeys.Contains((row.Table, row.Id))) continue;
            var newRow = NewRow(workspace, row.Table, row.Values); AddRow(draft, newRow); map[(row.Table, row.Id)] = newRow;
        }
        void Remap(EntityRecord row, string column, string table)
        {
            if (row.Values.ContainsKey(column) && map.TryGetValue((table, EntityValue.Number(row, column)), out var target)) row.Values[column] = target.Id;
        }
        foreach (var row in draft.Records)
        {
            Remap(row, "quest_context_id", "quest_contexts"); Remap(row, "quest_id", "quest_contexts"); Remap(row, "quest_component_id", "quest_components");
            Remap(row, "next_component", "quest_components"); Remap(row, "complete_component", "quest_components");
            if (row.Table == "unit_reqs") Remap(row, "owner_id", "quest_components");
            if (row.Table == "quest_acts") Remap(row, "act_detail_id", Profile.Dispatches[0].Tables[EntityValue.Format(row.Values["act_detail_type"])]);
        }
        foreach (var loc in original.Records.Where(r => r.Table == "localized_texts"))
        {
            var owner = EntityValue.Format(loc.Values.GetValueOrDefault("tbl_name"));
            if (!map.TryGetValue((owner, EntityValue.Number(loc, "idx")), out var target)) continue;
            var translated = NewRow(workspace, loc.Table, loc.Values); translated.Values["idx"] = target.Id;
            if (owner == "quest_contexts" && EntityValue.Format(translated.Values.GetValueOrDefault("tbl_column_name")) == "name")
                foreach (var column in translated.Columns.Where(col => col.Name == "en_us")) translated.Values[column.Name] = EntityValue.Format(translated.Values[column.Name]) + " (copy)";
            AddRow(draft, translated);
        }
        workspace.Quests.Add(new(copy.Id, EntityValue.Format(copy.Values["name"]), EntityValue.Number(copy, "level"), 0, workspace.Quests.Count / 5 * 140 + 140, []));
        workspace.SelectedId = copy.Id; return draft;
    }
    public void MakeActLocal(QuestWorkspace workspace, QuestDraft draft, EntityRecord act)
    {
        var type = EntityValue.Format(act.Values["act_detail_type"]);
        if (!Profile.Dispatches[0].Tables.TryGetValue(type, out var target)) throw new ArgumentException("Unknown payload ownership.");
        var original = draft.Records.Single(r => r.Table == target && r.Id == EntityValue.Number(act, "act_detail_id"));
        var payload = NewRow(workspace, target, original.Values); AddRow(draft, payload);
        var copy = NewRow(workspace, "quest_acts", act.Values); copy.Values["act_detail_id"] = payload.Id; AddRow(draft, copy);
        RemoveAct(draft, act);
    }
    public void RemoveAct(QuestDraft draft, EntityRecord row)
    {
        if (row.Table != "quest_acts") throw new ArgumentException("Select an act.");
        RemoveRow(draft, row);
        var type = EntityValue.Format(row.Values.GetValueOrDefault("act_detail_type")); var id = EntityValue.Number(row, "act_detail_id");
        if (Profile.Dispatches[0].Tables.TryGetValue(type, out var table) &&
            !draft.Records.Any(a => a.Table == "quest_acts" && EntityValue.Format(a.Values.GetValueOrDefault("act_detail_type")) == type && EntityValue.Number(a, "act_detail_id") == id) &&
            draft.Records.FirstOrDefault(p => p.Table == table && p.Id == id) is { } payload && draft.Added.Contains(payload.Key)) RemoveRow(draft, payload);
    }
    private static void RemoveRow(QuestDraft draft, EntityRecord row)
    {
        draft.Records.Remove(row); if (!draft.Added.Remove(row.Key)) draft.Removed.Add(row.Key);
    }
    public void Connect(QuestWorkspace workspace, long source, long target, long? targetComponent = null)
    {
        if (source == target) throw new ArgumentException("A quest cannot require its own completion.");
        if (!workspace.Quests.Any(q => q.Id == source) || !workspace.Quests.Any(q => q.Id == target)) throw new ArgumentException("Add both quests to the workspace first.");
        if (workspace.Links.Any(l => l.Source == source && l.Target == target && l.Kind == "Completed" && l.Enabled)) return;
        var visited = new HashSet<long>(); var pending = new Stack<long>(); pending.Push(target);
        while (pending.TryPop(out var id))
        {
            if (id == source) throw new ArgumentException("This connection would create a completion dependency cycle.");
            if (visited.Add(id)) foreach (var link in workspace.Links.Where(l => l.Enabled && l.Source == id && l.Kind is "Completed" or "Auto-accept")) pending.Push(link.Target);
        }
        var draft = Draft(workspace, target);
        var component = draft.Records.Where(r => r.Table == "quest_components" && EntityValue.Number(r, "component_kind_id") == 2 && (targetComponent == null || r.Id == targetComponent)).OrderBy(r => r.Id).FirstOrDefault()
            ?? throw new ArgumentException("The target has no Start component. Add one before connecting.");
        var row = NewRow(workspace, "unit_reqs", new Dictionary<string, object?> { ["owner_id"] = component.Id, ["owner_type"] = "QuestComponent", ["kind_id"] = 31L,
            ["value1"] = source, ["value2"] = 0L, ["value3"] = 0L, ["enable"] = "t", ["display_msg"] = "t" });
        AddRow(draft, row); workspace.Links.Add(new(source, target, "Completed", row.Table, row.Id, component.Id, 2, true));
    }
    public void Disconnect(QuestWorkspace workspace, QuestGraphLink link)
    {
        var draft = Draft(workspace, link.Table == "unit_reqs" ? link.Target : link.Source);
        var row = draft.Records.FirstOrDefault(r => r.Table == link.Table && r.Id == link.RowId) ?? throw new ArgumentException("The link row was not loaded.");
        RemoveRow(draft, row); workspace.Links.Remove(link);
        // Do not remove either quest, any draft, or any node position.
    }
    public void SynchronizeDraftLinks(QuestWorkspace workspace, QuestDraft draft)
    {
        workspace.Links.RemoveAll(l => l.Table == "unit_reqs" ? l.Target == draft.Id : l.Source == draft.Id);
        var components = draft.Records.Where(r => r.Table == "quest_components").ToDictionary(r => r.Id);
        foreach (var row in draft.Records.Where(r => r.Table == "unit_reqs" && EntityValue.Number(r, "kind_id") is 31 or 32 or 33 or 36 or 37 or 72 or 73))
            if (components.TryGetValue(EntityValue.Number(row, "owner_id"), out var component))
                workspace.Links.Add(new(EntityValue.Number(row, "value1"), draft.Id, RequirementState(EntityValue.Number(row, "kind_id")), row.Table, row.Id, component.Id,
                    EntityValue.Number(component, "component_kind_id"), Flag(row.Values.GetValueOrDefault("enable"))));
        foreach (var a in draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")) == "QuestActConAcceptComponent"))
            if (components.TryGetValue(EntityValue.Number(a, "quest_component_id"), out var component) && EntityValue.Number(component, "component_kind_id") == 8 &&
                draft.Records.FirstOrDefault(r => r.Table == "quest_act_con_accept_components" && r.Id == EntityValue.Number(a, "act_detail_id")) is { } payload && EntityValue.Number(payload, "quest_context_id") != draft.Id)
                workspace.Links.Add(new(draft.Id, EntityValue.Number(payload, "quest_context_id"), "Auto-accept", a.Table, a.Id, component.Id, 8, Flag(a.Values.GetValueOrDefault("enable"))));
    }
    public IReadOnlyList<string> DraftTags(QuestDraft draft)
    {
        var definitions = new List<QuestActivityDefinition>(); using var information = OpenInformation();
        var interactions = information.EnumOptions("enum_world_interactions").ToDictionary(o => o.Id, o => o.Name);
        foreach (var a in draft.Records.Where(r => r.Table == "quest_acts"))
        {
            var type = EntityValue.Format(a.Values.GetValueOrDefault("act_detail_type"));
            var component = draft.Records.FirstOrDefault(r => r.Table == "quest_components" && r.Id == EntityValue.Number(a, "quest_component_id"));
            var payload = Profile.Dispatches[0].Tables.TryGetValue(type, out var table) ? draft.Records.FirstOrDefault(r => r.Table == table && r.Id == EntityValue.Number(a, "act_detail_id")) : null;
            definitions.Add(new(type, component == null ? 0 : EntityValue.Number(component, "component_kind_id"), InfoEnabled(a), payload != null,
                payload == null ? 0 : EntityValue.Number(payload, "count_npc"), payload == null ? 0 : EntityValue.Number(payload, "count_pk"),
                payload == null ? "" : interactions.GetValueOrDefault(EntityValue.Number(payload, "wi_id")) ?? ""));
        }
        return QuestTagRules.Classify(definitions, draft.Records.Any(r => r.Table == "quest_components" && EntityValue.Number(r, "cinema_id") > 0));
    }
    public void ApplyWorkspace(QuestWorkspace workspace)
    {
        var dirty = workspace.Drafts.Where(d => d.Dirty).ToArray(); if (dirty.Length == 0) return;
        using var c = _database.OpenConnection(false); using var tx = c.BeginTransaction();
        foreach (var draft in dirty.Where(d => d.Original != null))
            if (!SameSnapshot(draft.Original!, Load(c, tx, draft.Id))) throw new InvalidOperationException($"Quest #{draft.Id} changed in another editor. No changes applied; retain/export your workspace and reload.");
        foreach (var draft in dirty)
        {
            foreach (var row in draft.Records)
            {
                var before = draft.Original?.Records.FirstOrDefault(r => r.Key == row.Key);
                var changed = before == null || row.Values.Any(v => EntityValue.Format(v.Value) != EntityValue.Format(before.Values.GetValueOrDefault(v.Key)));
                if (!changed) continue;
                if (!IsQuestOwned(row)) throw new ArgumentException("Shared records cannot be changed by the quest editor.");
                if (before != null && Profile.Dispatches[0].Tables.Values.Contains(row.Table) && IsSharedPayload(row)) throw new ArgumentException("A payload is shared. Make a local act copy before changing it.");
                foreach (var field in row.Columns)
                {
                    var old = before?.Values.GetValueOrDefault(field.Name);
                    if (before != null && EntityValue.Format(old) == EntityValue.Format(row.Values.GetValueOrDefault(field.Name))) continue;
                    var reference = FieldDefinitions.GetValueOrDefault(row.Table + "." + field.Name)?.ReferenceTable;
                    if (row.Table == "unit_reqs" && field.Name == "value1" && EntityValue.Number(row, "kind_id") is 31 or 32 or 33 or 36 or 37 or 72 or 73) reference = "quest_contexts";
                    var target = EntityValue.Number(row, field.Name);
                    if (reference == null || target <= 0) continue;
                    if (workspace.Drafts.Any(d => d.Records.Any(r => r.Table == reference && r.Id == target && d.Added.Contains(r.Key)))) continue;
                    if (!HasTable(c, tx, reference)) throw new ArgumentException($"Missing reference table {reference}.");
                    using var check = EditCommand(c, tx, $"SELECT COUNT(*) FROM {Quote(reference)} WHERE id=$id"); check.Parameters.AddWithValue("$id", target);
                    if (Convert.ToInt64(check.ExecuteScalar()) == 0) throw new ArgumentException($"{row.Table}.{field.Name} references missing {reference} #{target}.");
                }
            }
        }
        foreach (var draft in dirty.Where(d => d.Original != null))
        {
            var baseline = draft.Original!.Records.Select(before => draft.Records.FirstOrDefault(r => r.Key == before.Key) ?? before).ToArray();
            Apply(c, tx, draft.Original, baseline);
        }
        var inserts = dirty.SelectMany(d => d.Records.Where(r => d.Added.Contains(r.Key))).DistinctBy(r => r.Key)
            .OrderBy(r => r.Table == "quest_contexts" ? 0 : r.Table == "quest_components" ? 1 : r.Table == "quest_acts" ? 3 : 2).ToArray();
        foreach (var row in inserts)
        {
            var fields = row.Columns.Where(col => row.Values.ContainsKey(col.Name)).ToArray();
            using var cmd = EditCommand(c, tx, $"INSERT INTO {Quote(row.Table)} ({string.Join(",", fields.Select(f => Quote(f.Name)))}) VALUES ({string.Join(",", fields.Select((_, i) => "$v" + i))})");
            for (var i = 0; i < fields.Length; i++)
            {
                var col = fields[i]; var value = row.Values[col.Name];
                cmd.Parameters.AddWithValue("$v" + i, EntityValue.Parse(col, EntityValue.Format(value), value is null, value) ?? DBNull.Value);
            }
            cmd.ExecuteNonQuery();
        }
        foreach (var draft in dirty)
            foreach (var key in draft.Removed.Distinct())
            {
                var row = draft.Original!.Records.Single(r => r.Key == key);
                if (row.Table is not ("unit_reqs" or "quest_acts")) throw new ArgumentException("Only owned relationship rows may be removed.");
                using var cmd = EditCommand(c, tx, $"DELETE FROM {Quote(row.Table)} WHERE id=$id"); cmd.Parameters.AddWithValue("$id", row.Id);
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("A relationship changed while saving.");
            }
        tx.Commit();
        foreach (var draft in dirty)
        {
            var root = draft.Records.Single(r => r.Table == "quest_contexts" && r.Id == draft.Id);
            var i = workspace.Quests.FindIndex(q => q.Id == draft.Id);
            if (i >= 0) workspace.Quests[i] = workspace.Quests[i] with { Name = EntityValue.Format(root.Values["name"]), Level = EntityValue.Number(root, "level") };
        }
        workspace.Drafts.Clear(); // New clean snapshots are loaded lazily after the transaction.
    }
}
