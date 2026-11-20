// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistModules.Contracts;

namespace MistCore.Db.Game.Editing;

/// <summary>Schema-driven editing of a module's explicit, typed relationship graph.</summary>
public class EntityService(GameDatabase database, EntityProfile profile)
{
    public EntityProfile Profile { get; } = profile;
    public virtual IReadOnlyDictionary<string, FieldDefinition> FieldDefinitions => new Dictionary<string, FieldDefinition>();
    public IReadOnlyDictionary<string, FieldPresentation> GetFieldPresentations(EntityDetail detail)
    {
        var result = new Dictionary<string, FieldPresentation>();
        var definitions = new Dictionary<string, FieldDefinition>(CommonFieldDefinitions.All);
        // A module may refine a common description without copying all shared table definitions.
        foreach (var definition in FieldDefinitions) definitions[definition.Key] = definition.Value;
        var keys = detail.Records.SelectMany(row => row.Columns.Select(col => row.Table + "." + col.Name))
            .Distinct().Where(definitions.ContainsKey).ToArray();
        if (keys.Length == 0) return result;
        using var reader = new GameInformationReader(database);
        foreach (var key in keys)
        {
            var definition = definitions[key];
            result[key] = new(definition, definition.EnumTable is { } table ? reader.EnumOptions(table, definition.EnumFallback) : []);
        }
        return result;
    }
    private static string Q(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
    private static SqliteCommand Command(SqliteConnection c, SqliteTransaction? tx, string sql)
    {
        var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql; return cmd;
    }
    private static List<EntityColumn> Columns(SqliteConnection c, SqliteTransaction? tx, string table)
    {
        using var cmd = Command(c, tx, $"PRAGMA table_info({Q(table)})");
        using var r = cmd.ExecuteReader(); var result = new List<EntityColumn>();
        while (r.Read()) result.Add(new(r.GetString(1), r.GetString(2), r.GetInt64(3) != 0, r.GetInt64(5) != 0));
        return result;
    }
    public virtual EntityPage Search(string query, long? afterId = null, bool includeTotal = true)
        => SearchFiltered(query, afterId, includeTotal, "", new Dictionary<string, object?>());

    protected EntityPage SearchFiltered(string query, long? afterId, bool includeTotal,
        string additionalWhere, IReadOnlyDictionary<string, object?> parameters)
    {
        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction(deferred: true);
        var cols = Columns(c, tx, Profile.Root);
        if (!cols.Any(col => col.Name == "id")) throw new InvalidOperationException($"The database is missing {Profile.Root}.");
        var loc = Columns(c, tx, "localized_texts").Any(col => col.Name == "en_us");
        var rawName = cols.Any(col => col.Name == "name") ? "p.name" : "''";
        var prefix = loc ? "WITH names AS MATERIALIZED (SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts WHERE tbl_name=$table AND tbl_column_name='name' GROUP BY idx) " : "";
        var from = $"FROM {Q(Profile.Root)} p " + (loc ? "LEFT JOIN names n ON n.idx=p.id " : "");
        var title = loc ? $"COALESCE(n.name,{rawName},'')" : $"COALESCE({rawName},'')";
        var where = $"WHERE ($query='' OR p.id=$id OR {rawName} LIKE $pattern ESCAPE '!'" + (loc ? " OR n.name LIKE $pattern ESCAPE '!'" : "") + ")";
        where += additionalWhere;
        using var cmd = Command(c, tx, prefix + "SELECT COUNT(*) " + from + where);
        foreach (var parameter in parameters) cmd.Parameters.AddWithValue(parameter.Key, parameter.Value ?? DBNull.Value);
        query = query.Trim();
        cmd.Parameters.AddWithValue("$table", Profile.Root);
        cmd.Parameters.AddWithValue("$query", query);
        cmd.Parameters.AddWithValue("$id", long.TryParse(query, out var id) ? id : -1L);
        cmd.Parameters.AddWithValue("$pattern", "%" + query.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%");
        var total = includeTotal ? (long)cmd.ExecuteScalar()! : -1L;
        cmd.CommandText = prefix + $"SELECT p.id,{title} " + from + where + " AND ($after IS NULL OR p.id>$after) ORDER BY p.id LIMIT 500";
        cmd.Parameters.AddWithValue("$after", (object?)afterId ?? DBNull.Value);
        var rows = new List<EntitySearchRow>();
        using (var r = cmd.ExecuteReader()) while (r.Read()) rows.Add(new(r.GetInt64(0), r.GetString(1)));
        tx.Commit(); return new(rows, total);
    }
    public EntityDetail Load(long id)
    {
        using var c = database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        var detail = Load(c, tx, id); tx.Commit(); return detail;
    }
    protected EntityDetail Load(SqliteConnection c, SqliteTransaction tx, long id)
    {
        var records = new Dictionary<string, EntityRecord>(); var notes = new HashSet<string>();
        var schema = new Dictionary<string, List<EntityColumn>>();
        List<EntityColumn> GetColumns(string table)
        {
            if (!schema.TryGetValue(table, out var columns)) schema[table] = columns = Columns(c, tx, table);
            return columns;
        }
        void Read(string table, string column, long value, string? filter = null, string? filterValue = null)
        {
            var columns = GetColumns(table);
            if (!columns.Any(col => col.Name == "id") || !columns.Any(col => col.Name == column)
                || (filter is not null && !columns.Any(col => col.Name == filter)))
            { notes.Add($"Unavailable relationship: {table}.{column}"); return; }
            using var cmd = Command(c, tx, $"SELECT * FROM {Q(table)} WHERE {Q(column)}=$id"
                + (filter is null ? "" : $" AND {Q(filter)}=$filter") + " ORDER BY id");
            cmd.Parameters.AddWithValue("$id", value);
            if (filter is not null) cmd.Parameters.AddWithValue("$filter", (object?)filterValue ?? DBNull.Value);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var values = Enumerable.Range(0, r.FieldCount).ToDictionary(r.GetName, i => r.IsDBNull(i) ? null : r.GetValue(i));
                var row = new EntityRecord(table, Convert.ToInt64(values["id"]), columns, values);
                records.TryAdd(row.Key, row);
            }
        }
        Read(Profile.Root, "id", id);
        if (!records.TryGetValue($"{Profile.Root}:{id}", out var root)) throw new InvalidOperationException("The selected record no longer exists.");
        // Revisit edges until no new records are discovered. Keys also stop cycles and shared-row duplication.
        var visited = new HashSet<string>();
        bool expanded;
        do
        {
            expanded = false;
            foreach (var edge in Profile.Edges)
                foreach (var row in records.Values.Where(r => r.Table == edge.Source).ToArray())
                {
                    var value = EntityValue.Number(row, edge.SourceColumn);
                    var key = $"edge:{Profile.Edges.IndexOf(edge)}:{row.Key}";
                    if (value <= 0 || !visited.Add(key)) continue;
                    Read(edge.Target, edge.TargetColumn, value, edge.FilterColumn, edge.FilterValue); expanded = true;
                }
            foreach (var dispatch in Profile.Dispatches)
                foreach (var row in records.Values.Where(r => r.Table == dispatch.Source).ToArray())
                {
                    if (!visited.Add($"dispatch:{dispatch.Source}:{row.Key}")) continue;
                    var type = EntityValue.Format(row.Values.GetValueOrDefault(dispatch.TypeColumn));
                    var actualId = EntityValue.Number(row, dispatch.IdColumn);
                    if (actualId <= 0 && type.Length == 0) continue;
                    if (!dispatch.Tables.TryGetValue(type, out var target)) notes.Add($"Unmapped behavior: {row.Label} -> {type} #{actualId}");
                    else
                    {
                        Read(target, "id", actualId);
                        if (!records.ContainsKey($"{target}:{actualId}")) notes.Add($"Missing behavior: {row.Label} -> {target} #{actualId}");
                    }
                    expanded = true;
                }
        } while (expanded);
        // Include existing translations, without creating or changing ownership of localization records.
        if (GetColumns("localized_texts").Count > 0)
        {
            Read("localized_texts", "idx", id, "tbl_name", Profile.Root);
        }
        var name = records.Values.Where(r => r.Table == "localized_texts" && EntityValue.Format(r.Values.GetValueOrDefault("tbl_name")) == Profile.Root && EntityValue.Format(r.Values.GetValueOrDefault("tbl_column_name")) == "name")
            .Select(r => EntityValue.Format(r.Values.GetValueOrDefault("en_us"))).FirstOrDefault(s => s.Length > 0)
            ?? EntityValue.Format(root.Values.GetValueOrDefault("name"));
        foreach (var usage in Profile.Usage)
        {
            if (!GetColumns(usage.Table).Any(col => col.Name == usage.Column)) continue;
            using var cmd = Command(c, tx, $"SELECT COUNT(*) FROM {Q(usage.Table)} WHERE {Q(usage.Column)}=$id");
            cmd.Parameters.AddWithValue("$id", id); var count = (long)cmd.ExecuteScalar()!;
            if (count > 0) notes.Add($"Used by {count:N0} row(s) in {usage.Table}.{usage.Column}");
        }
        return new(id, name, records.Values.ToList(), notes.ToList());
    }
    public bool IsReadOnly(EntityRecord row, EntityColumn column)
    {
        if (column.PrimaryKey || column.Name == "id") return true;
        if (row.Table == "localized_texts" && column.Name is "idx" or "tbl_name" or "tbl_column_name") return true;
        if (column.Name == "owner_type" || column.Name == "owner_id") return true;
        if (Profile.Edges.Any(e => e.Target == row.Table && e.TargetColumn == column.Name && e.TargetColumn != "id")) return true;
        if (Profile.Dispatches.Any(d => d.Source == row.Table && (d.IdColumn == column.Name || d.TypeColumn == column.Name))) return true;
        // Behavior identities remain attached to the rows shown by this editor.
        return row.Table == "skill_effects" && column.Name == "effect_id";
    }
    public static bool SameSnapshot(EntityDetail a, EntityDetail b) => a.Id == b.Id && a.Records.Count == b.Records.Count
        && a.Records.All(row => b.Records.FirstOrDefault(r => r.Key == row.Key) is { } other
            && row.Values.Count == other.Values.Count && row.Values.All(v => other.Values.TryGetValue(v.Key, out var value) && Same(v.Value, value)));
    private static bool Same(object? a, object? b) => (a is null) == (b is null) && EntityValue.Format(a) == EntityValue.Format(b);
    public EntityDetail Apply(EntityDetail original, IReadOnlyList<EntityRecord> edited)
    {
        using var c = database.OpenConnection(false); using var tx = c.BeginTransaction();
        var result = Apply(c, tx, original, edited); tx.Commit(); return result;
    }
    protected EntityDetail Apply(SqliteConnection c, SqliteTransaction tx, EntityDetail original, IReadOnlyList<EntityRecord> edited)
    {
        var current = Load(c, tx, original.Id);
        if (!SameSnapshot(original, current)) throw new InvalidOperationException("This definition changed in another editor. Discard and reload before applying.");
        if (edited.Count != current.Records.Count || edited.Select(r => r.Key).Distinct().Count() != edited.Count)
            throw new ArgumentException("The draft must contain exactly the loaded records.");
        foreach (var draft in edited)
        {
            var before = current.Records.FirstOrDefault(r => r.Key == draft.Key) ?? throw new ArgumentException("Unrecognized draft record.");
            if (draft.Values.Count != before.Values.Count || before.Columns.Any(col => !draft.Values.ContainsKey(col.Name)))
                throw new ArgumentException("The draft fields do not match the database schema.");
            var changes = new Dictionary<string, object?>();
            foreach (var col in before.Columns)
            {
                var value = draft.Values[col.Name]; var old = before.Values[col.Name];
                if (Same(value, old)) continue;
                if (IsReadOnly(before, col)) throw new ArgumentException($"{draft.Table}.{col.Name} is read-only.");
                changes[col.Name] = EntityValue.Parse(col, EntityValue.Format(value), value is null, old);
            }
            if (changes.Count == 0) continue;
            // References represented by outgoing graph edges must resolve before saving.
            foreach (var edge in Profile.Edges.Where(e => e.Source == draft.Table && e.TargetColumn == "id" && changes.ContainsKey(e.SourceColumn)))
            {
                if (!long.TryParse(EntityValue.Format(changes[edge.SourceColumn]), out var refId) || refId <= 0) continue;
                using var check = Command(c, tx, $"SELECT COUNT(*) FROM {Q(edge.Target)} WHERE id=$id");
                check.Parameters.AddWithValue("$id", refId);
                if ((long)check.ExecuteScalar()! == 0) throw new ArgumentException($"{edge.SourceColumn} references missing {edge.Target} #{refId}.");
            }
            if (draft.Table == "doodad_funcs" && changes.TryGetValue("next_phase", out var phase) && Convert.ToInt64(phase) > 0
                && !current.Records.Any(r => r.Table == "doodad_func_groups" && r.Id == Convert.ToInt64(phase)))
                throw new ArgumentException("Next phase must belong to this doodad's function groups.");
            using var cmd = Command(c, tx, $"UPDATE {Q(draft.Table)} SET "
                + string.Join(",", changes.Keys.Select((key, i) => $"{Q(key)}=$v{i}")) + " WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", draft.Id);
            var index = 0; foreach (var value in changes.Values) cmd.Parameters.AddWithValue($"$v{index++}", value ?? DBNull.Value);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("The edited record no longer exists.");
        }
        if (Profile.Root == "skills")
        {
            var editedNames = new List<object?>();
            foreach (var draft in edited)
            {
                var before = current.Records.Single(row => row.Key == draft.Key);
                var column = draft.Table == "skills" && draft.Id == original.Id ? "name"
                    : draft.Table == "localized_texts"
                      && EntityValue.Format(before.Values.GetValueOrDefault("tbl_name")) == "skills"
                      && EntityValue.Format(before.Values.GetValueOrDefault("tbl_column_name")) == "name"
                      && EntityValue.Number(before, "idx") == original.Id ? "en_us" : null;
                if (column is not null && draft.Values.TryGetValue(column, out var value)
                    && !Same(value, before.Values.GetValueOrDefault(column))) editedNames.Add(value);
            }
            NameSynchronization.Apply(c, tx, "skills", original.Id, editedNames);
        }
        return Load(c, tx, original.Id);
    }
}
