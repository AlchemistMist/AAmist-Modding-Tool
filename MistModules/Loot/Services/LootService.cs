// Author: AAmistAI
using System.Globalization;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;

namespace MistModules.Loot.Services;

public sealed record LootSearchRow(long Id, string Name);
public sealed record LootPage(List<LootSearchRow> Rows, long Total);
public sealed record LootPreview(long ItemId, string Name, string? IconFilename, string Amount,
    string Chance, string Group, string Notes);
public sealed record LootItemInfo(string Name, string? Icon, long QuestId);

public sealed class LootService(GameDatabase database)
{
    private static string Parent(bool select) => select ? "selective_item_effects" : "loot_packs";
    private static string Child(bool select) => select ? "selective_item_effect_elems" : "loots";
    private static string Foreign(bool select) => select ? "selective_item_effect_id" : "loot_pack_id";
    private static string Q(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
    public static long Number(LootRecord row, string field) => long.TryParse(LootField.Format(row.Values.GetValueOrDefault(field)), out var value) ? value : 0;

    // Item use follows the skill and typed effect. actual_id alone is not a safe join.
    private const string Sources = """
        SELECT DISTINCT g.loot_pack_id AS parent_id, i.id AS item_id FROM items i
        JOIN skill_effects se ON se.skill_id=i.use_skill_id
        JOIN effects e ON e.id=se.effect_id AND e.actual_type='GainLootPackItemEffect'
        JOIN gain_loot_pack_item_effects g ON g.id=e.actual_id
        """;

    public LootPage Search(bool select, string text, long? itemId = null, bool openedBy = false, int page = 1, long? afterId = null, bool includeTotal = true)
    {
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page));
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        var title = select ? "p.\"desc\"" : "p.name";
        var relation = !openedBy
            ? $"SELECT {Q(Foreign(select))} AS parent_id,item_id FROM {Q(Child(select))}"
            : select ? "SELECT s.id AS parent_id,i.id AS item_id FROM selective_item_effects s JOIN items i ON i.use_skill_id=s.skill_id AND s.skill_id<>0"
            : Sources;
        var sql = $"""
            WITH related AS MATERIALIZED ({relation}),
            names AS MATERIALIZED (SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE tbl_name='items' AND tbl_column_name='name' GROUP BY idx),
            matches AS MATERIALIZED (SELECT DISTINCT r.parent_id FROM related r
                JOIN items i ON i.id=r.item_id LEFT JOIN names n ON n.idx=i.id
                WHERE ($item IS NOT NULL AND i.id=$item) OR ($item IS NULL AND
                    (i.id=$id OR i.name LIKE $pattern ESCAPE '\' OR n.name LIKE $pattern ESCAPE '\')))
            """;
        var where = $"FROM {Q(Parent(select))} p WHERE (($item IS NULL AND ($text='' OR p.id=$id OR {title} LIKE $pattern ESCAPE '\\')) OR p.id IN (SELECT parent_id FROM matches))";
        command.Parameters.AddWithValue("$text", text.Trim());
        command.Parameters.AddWithValue("$pattern", "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%");
        command.Parameters.AddWithValue("$id", long.TryParse(text.Trim(), out var id) ? id : -1);
        command.Parameters.AddWithValue("$item", (object?)itemId ?? DBNull.Value);
        command.CommandText = sql + " SELECT COUNT(*) " + where;
        var total = includeTotal ? (long)command.ExecuteScalar()! : -1;
        command.CommandText = sql + $" SELECT p.id,COALESCE({title},'') " + where + " AND ($after IS NULL OR p.id>$after) ORDER BY p.id LIMIT 500 OFFSET $offset";
        command.Parameters.AddWithValue("$offset", checked((page - 1) * 500));
        command.Parameters.AddWithValue("$after", (object?)afterId ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        var rows = new List<LootSearchRow>();
        while (reader.Read()) rows.Add(new(reader.GetInt64(0), reader.GetString(1)));
        return new(rows, total);
    }

    public LootDetail Load(bool select, long id)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var result = Load(connection, transaction, select, id);
        transaction.Commit();
        return result;
    }

    private static LootDetail Load(SqliteConnection c, SqliteTransaction tx, bool select, long id)
    {
        var records = Read(c, tx, Parent(select), "id", id);
        if (records.Count != 1) throw new InvalidOperationException("The selected pack no longer exists.");
        records.AddRange(Read(c, tx, Child(select), Foreign(select), id));
        if (!select)
        {
            records.AddRange(Read(c, tx, "loot_groups", "pack_id", id));
            records.AddRange(Read(c, tx, "loot_actability_groups", "loot_pack_id", id));
        }
        return new(id, LootField.Format(records[0].Values.GetValueOrDefault(select ? "desc" : "name")), records, SelectItems: select);
    }

    private static List<LootColumn> Columns(SqliteConnection c, SqliteTransaction tx, string table)
    {
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA table_info({Q(table)})";
        using var reader = cmd.ExecuteReader();
        var columns = new List<LootColumn>();
        while (reader.Read()) columns.Add(new(reader.GetString(1), reader.GetString(2), reader.GetInt64(3) != 0,
            reader.GetInt64(5) != 0, reader.IsDBNull(4) ? null : reader.GetString(4)));
        if (columns.Count == 0) throw new InvalidOperationException($"The database is missing {table}.");
        return columns;
    }
    private static List<LootRecord> Read(SqliteConnection c, SqliteTransaction tx, string table, string foreign, long id)
    {
        var columns = Columns(c, tx, table);
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = $"SELECT * FROM {Q(table)} WHERE {Q(foreign)}=$id ORDER BY id";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        var rows = new List<LootRecord>();
        while (reader.Read())
        {
            var values = Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, i => reader.IsDBNull(i) ? null : reader.GetValue(i));
            rows.Add(new($"{table}:{values["id"]}", table, $"{table} #{values["id"]}", columns, values));
        }
        return rows;
    }

    public LootRecord NewRow(bool select, string table, long parentId, long temporaryId, long? itemId = null)
    {
        if (!Allowed(select).Contains(table) || temporaryId >= 0) throw new ArgumentException("Invalid draft row.");
        using var c = database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        var columns = Columns(c, tx, table);
        var values = new Dictionary<string, object?>();
        foreach (var column in columns)
        {
            object? value = null;
            if (column.Default is { } expression)
            {
                using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = "SELECT " + expression;
                value = cmd.ExecuteScalar(); if (value is DBNull) value = null;
            }
            if (value is null && column.NotNull) value = column.Type.Contains("char", StringComparison.OrdinalIgnoreCase) || column.Type.Contains("text", StringComparison.OrdinalIgnoreCase) ? "" : 0L;
            values[column.Name] = value;
        }
        values["id"] = temporaryId;
        if (table != Parent(select)) values[table == "loot_groups" ? "pack_id" : Foreign(select)] = parentId;
        if (values.ContainsKey("item_id")) values["item_id"] = itemId ?? 0;
        tx.Commit();
        return new($"{table}:{temporaryId}", table, $"New {table} row", columns, values, false);
    }

    public LootDetail NewPack(bool select, long? cloneId = null)
    {
        if (cloneId is { } id)
        {
            var original = Load(select, id); long temp = -1;
            return original with { Id = -1, IsNew = true, Records = original.Records.Select(r =>
            {
                var values = new Dictionary<string, object?>(r.Values) { ["id"] = temp-- };
                if (r.Table != Parent(select)) values[r.Table == "loot_groups" ? "pack_id" : Foreign(select)] = -1L;
                else if (select) values["skill_id"] = 0L;
                return r with { Key = $"{r.Table}:{values["id"]}", Values = values, Exists = false };
            }).ToList() };
        }
        var parent = NewRow(select, Parent(select), -1, -1);
        parent.Values[select ? "desc" : "name"] = select ? "New selection" : "New loot pack";
        return new(-1, "New pack", [parent], true, select);
    }
    private static string[] Allowed(bool select) => select ? ["selective_item_effects", "selective_item_effect_elems"]
        : ["loot_packs", "loots", "loot_groups", "loot_actability_groups"];
    public static bool SameSnapshot(LootDetail a, LootDetail b) => a.Id == b.Id && a.SelectItems == b.SelectItems && a.Records.Count == b.Records.Count
        && a.Records.All(r => b.Records.FirstOrDefault(n => n.Key == r.Key) is { } n && r.Table == n.Table
            && r.Values.Count == n.Values.Count && r.Values.All(v => n.Values.TryGetValue(v.Key, out var value) && Same(v.Value, value)));
    private static bool Same(object? a, object? b) => (a is null) == (b is null) && LootField.Format(a) == LootField.Format(b);

    public long Apply(LootDetail original, IReadOnlyList<LootRecord> edited)
    {
        using var c = database.OpenConnection(false); using var tx = c.BeginTransaction();
        var select = original.SelectItems;
        var current = original.IsNew ? original : Load(c, tx, select, original.Id);
        if (!original.IsNew && !SameSnapshot(original, current)) throw new InvalidOperationException("This pack changed in another editor. Discard and reload before applying.");
        if (edited.Select(r => r.Key).Distinct().Count() != edited.Count || edited.Count(r => r.Table == Parent(select)) != 1)
            throw new ArgumentException("A draft must have one pack header and unique rows.");
        var normalized = new List<LootRecord>();
        foreach (var row in edited)
        {
            if (!Allowed(select).Contains(row.Table)) throw new ArgumentException("Invalid loot table.");
            var before = current.Records.FirstOrDefault(r => r.Key == row.Key);
            if ((before is null && row.Exists) || (before is not null && (before.Table != row.Table || before.Exists != row.Exists))) throw new ArgumentException("Invalid row identity.");
            var schema = Columns(c, tx, row.Table);
            if (row.Values.Count != schema.Count || schema.Any(col => !row.Values.ContainsKey(col.Name))) throw new ArgumentException("The schema changed. Reload this pack.");
            var values = schema.ToDictionary(col => col.Name, col => ConvertValue(col, row.Values[col.Name]));
            foreach (var column in schema.Where(col => col.PrimaryKey || col.Name is "pack_id" or "loot_pack_id" or "selective_item_effect_id"))
                if (before is not null && !Same(before.Values[column.Name], values[column.Name])) throw new ArgumentException($"{column.Name} cannot be changed.");
            if (row.Table != Parent(select) && Number(row, row.Table == "loot_groups" ? "pack_id" : Foreign(select)) != original.Id) throw new ArgumentException("Wrong parent pack.");
            normalized.Add(row with { Columns = schema, Values = values });
        }
        Validate(c, tx, select, original.Id, normalized);
        var parent = normalized.Single(r => r.Table == Parent(select));
        if (!original.IsNew && parent.Key != current.Records[0].Key) throw new ArgumentException("The pack header cannot be replaced.");
        var id = original.IsNew ? Next(c, tx, Parent(select)) : original.Id;
        foreach (var old in current.Records.Where(r => r.Exists && normalized.All(n => n.Key != r.Key)))
        {
            if (old.Table == Parent(select)) throw new ArgumentException("Cannot remove the pack header.");
            using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = $"DELETE FROM {Q(old.Table)} WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", old.Values["id"]!);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Could not remove the row.");
        }
        foreach (var row in normalized.OrderBy(r => r.Table == Parent(select) ? 0 : 1))
        {
            var values = new Dictionary<string, object?>(row.Values);
            if (!row.Exists) values["id"] = row.Table == Parent(select) ? id : Next(c, tx, row.Table);
            if (row.Table != Parent(select)) values[row.Table == "loot_groups" ? "pack_id" : Foreign(select)] = id;
            var names = values.Keys.Where(n => !row.Exists || n != "id").ToList();
            using var cmd = c.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = !row.Exists
                ? $"INSERT INTO {Q(row.Table)} ({string.Join(',', names.Select(Q))}) VALUES ({string.Join(',', names.Select((_, i) => "$v" + i))})"
                : $"UPDATE {Q(row.Table)} SET {string.Join(',', names.Select((n, i) => Q(n) + "=$v" + i))} WHERE id=$id";
            for (var i = 0; i < names.Count; i++) cmd.Parameters.AddWithValue("$v" + i, values[names[i]] ?? DBNull.Value);
            if (row.Exists) cmd.Parameters.AddWithValue("$id", values["id"]!);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Could not save the row.");
        }
        tx.Commit(); return id;
    }
    private static long Next(SqliteConnection c, SqliteTransaction tx, string table)
    {
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = $"SELECT MAX(9000000,COALESCE(MAX(id),0)+1) FROM {Q(table)}";
        return (long)cmd.ExecuteScalar()!;
    }
    private static object? ConvertValue(LootColumn column, object? value)
    {
        if (value is null) return !column.NotNull ? null : throw new ArgumentException($"{column.Name} cannot be NULL.");
        var text = LootField.Format(value); var type = column.Type.ToLowerInvariant();
        if (type.Contains("bool")) return text.Trim().ToLowerInvariant() switch { "1" or "t" or "true" => "t", "0" or "f" or "false" => "f", _ => throw new ArgumentException($"{column.Name}: use t/f.") };
        if (type.Contains("int")) return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : throw new ArgumentException($"{column.Name} must be a whole number.");
        return text;
    }
    private static void Validate(SqliteConnection c, SqliteTransaction tx, bool select, long parentId, List<LootRecord> rows)
    {
        foreach (var row in rows)
        {
            if (row.Values.ContainsKey("item_id"))
            {
                using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = "SELECT COUNT(*) FROM items WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", row.Values["item_id"]!);
                if ((long)cmd.ExecuteScalar()! != 1) throw new ArgumentException("The loot item does not exist.");
            }
            foreach (var name in new[] { "drop_rate", "group", "group_no", "grade_id", "min_dice", "max_dice", "consume_item_count", "skill_id" })
                if (row.Values.ContainsKey(name) && Number(row, name) < 0) throw new ArgumentException($"{name} cannot be negative.");
            if (row.Table == "loots" && (Number(row, "min_amount") < 1 || Number(row, "max_amount") < Number(row, "min_amount"))) throw new ArgumentException("Amounts must be positive and max must be at least min.");
            if (row.Table == "loot_groups" && (Number(row, "group_no") < 1 || Number(row, "drop_rate") > 10000000)) throw new ArgumentException("Group number must be positive and gate rate must be at most 10000000.");
            if (row.Table == "loots" && Number(row, "group") == 0 && Number(row, "drop_rate") > 10000000) throw new ArgumentException("Independent rate must be at most 10000000.");
            if (row.Table == "loot_actability_groups" && Number(row, "min_dice") > Number(row, "max_dice")) throw new ArgumentException("Maximum proficiency dice must be at least minimum dice.");
            if (row.Table == "selective_item_effect_elems" && Number(row, "count") < 1) throw new ArgumentException("Choice count must be positive.");
            if (row.Table == "selective_item_effects" && Number(row, "select_count") < 1) throw new ArgumentException("Select count must be positive.");
        }
        if (rows.Where(r => r.Table == "loot_groups").GroupBy(r => Number(r, "group_no")).Any(g => g.Count() > 1)) throw new ArgumentException("Duplicate loot group number.");
        if (rows.Where(r => r.Table == "loot_actability_groups").GroupBy(r => Number(r, "loot_group_id")).Any(g => g.Count() > 1)) throw new ArgumentException("Duplicate actability group.");
        if (select)
        {
            var skill = Number(rows.Single(r => r.Table == Parent(true)), "skill_id");
            if (skill != 0)
            {
                using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = "SELECT COUNT(*) FROM skills WHERE id=$id"; cmd.Parameters.AddWithValue("$id", skill);
                if ((long)cmd.ExecuteScalar()! != 1) throw new ArgumentException("The selection skill does not exist.");
                cmd.CommandText = "SELECT COUNT(*) FROM selective_item_effects WHERE skill_id=$id AND id<>$parent";
                cmd.Parameters.AddWithValue("$parent", parentId);
                if ((long)cmd.ExecuteScalar()! != 0) throw new ArgumentException("This skill already triggers another selection. Choose a separate skill.");
            }
        }
    }

    public Dictionary<long, LootItemInfo> ItemInfo(IEnumerable<long> ids)
    {
        var wanted = ids.Distinct().ToHashSet();
        using var c = database.OpenConnection(); using var cmd = c.CreateCommand();
        cmd.CommandText = """
            WITH names AS MATERIALIZED (SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE tbl_name='items' AND tbl_column_name='name' GROUP BY idx)
            SELECT i.id,COALESCE(n.name,i.name),ic.filename,i.loot_quest_id FROM items i
                LEFT JOIN names n ON n.idx=i.id LEFT JOIN icons ic ON ic.id=i.icon_id
            """;
        using var reader = cmd.ExecuteReader(); var result = new Dictionary<long, LootItemInfo>();
        while (reader.Read()) if (wanted.Contains(reader.GetInt64(0))) result[reader.GetInt64(0)] = new(reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetInt64(3));
        return result;
    }

    public List<string> Usage(LootDetail detail)
    {
        if (detail.IsNew) return [];
        using var c = database.OpenConnection(); using var cmd = c.CreateCommand();
        cmd.CommandText = detail.SelectItems ? """
            SELECT i.id,i.name FROM items i JOIN selective_item_effects s ON s.skill_id=i.use_skill_id
            WHERE s.id=$id AND s.skill_id<>0 ORDER BY i.id
            """ : "WITH sources AS MATERIALIZED (" + Sources + ") SELECT i.id,i.name FROM sources s JOIN items i ON i.id=s.item_id WHERE s.parent_id=$id ORDER BY i.id";
        cmd.Parameters.AddWithValue("$id", detail.Id);
        var result = new List<string>();
        using (var reader = cmd.ExecuteReader()) while (reader.Read()) result.Add($"Item #{reader.GetInt64(0)} - {reader.GetString(1)} (via use skill)");
        if (!detail.SelectItems)
            foreach (var (table, field, label) in new[] { ("loot_pack_dropping_npcs", "npc_id", "NPC"), ("doodad_func_loot_packs", "id", "Doodad function"), ("drop_rule_loot_packs", "drop_rule_id", "Drop rule") })
            {
                cmd.CommandText = $"SELECT DISTINCT {Q(field)} FROM {Q(table)} WHERE loot_pack_id=$id ORDER BY {Q(field)}";
                using var reader = cmd.ExecuteReader(); while (reader.Read()) result.Add($"{label} #{reader.GetInt64(0)}");
            }
        return result;
    }
}
