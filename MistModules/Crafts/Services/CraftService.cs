// Author: AAmistAI
using System.Globalization;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;

namespace MistModules.Crafts.Services;

public sealed partial class CraftService(GameDatabase database)
{
    public MistModules.Contracts.IAhBotPrices? AhBotPrices { get; init; }

    public IReadOnlyList<MistModules.Contracts.AhBotPrice> GetAhBotPrices(long itemId, int gradeId = 0)
        => AhBotPrices?.GetPrices(itemId, gradeId) ?? [];

    private static readonly string[] RecipeTables = ["crafts", "craft_materials", "craft_products"];
    internal const string CategoryJoins = """
        LEFT JOIN craft_d_categories cat_d ON cat_d.id=c.craft_d_category_id
        LEFT JOIN craft_c_categories cat_c ON cat_c.id=COALESCE(cat_d.craft_c_category_id, NULLIF(c.craft_c_category_id,0))
        LEFT JOIN craft_b_categories cat_b ON cat_b.id=cat_c.craft_b_category_id
        LEFT JOIN craft_a_categories cat_a ON cat_a.id=cat_b.craft_a_category_id
        """;

    public CraftCategoryCatalog GetCategories() => GetCategories(true);

    public CraftCategoryCatalog GetCategories(bool ensureIndexes)
    {
        if (ensureIndexes) EnsureDetailIndexes();
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var levels = new List<List<CraftCategory>>();
        foreach (var letter in "abcd")
        {
            var table = $"craft_{letter}_categories";
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"""
                WITH names AS (SELECT idx, MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                    WHERE tbl_name=$table AND tbl_column_name='name' GROUP BY idx)
                SELECT c.id, COALESCE(n.name,c.name) FROM {table} c LEFT JOIN names n ON n.idx=c.id
                ORDER BY c.ui_order,c.id
                """;
            command.Parameters.AddWithValue("$table", table);
            var categories = new List<CraftCategory>();
            using var reader = command.ExecuteReader();
            while (reader.Read()) categories.Add(new(reader.GetInt64(0), reader.GetString(1)));
            levels.Add(categories);
        }
        var paths = new List<CraftCategoryPath>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT cat_a.id,cat_b.id,cat_c.id,cat_d.id,COUNT(*) FROM crafts c " + CategoryJoins + " GROUP BY cat_a.id,cat_b.id,cat_c.id,cat_d.id";
            using var reader = command.ExecuteReader();
            while (reader.Read()) paths.Add(new(new(
                reader.IsDBNull(0) ? null : reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1),
                reader.IsDBNull(2) ? null : reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetInt64(3)), reader.GetInt64(4)));
        }
        transaction.Commit();
        return new(levels, paths);
    }

    public CraftPage Search(string text, int page = 1, int pageSize = 500,
        long? itemId = null, CraftItemRelation relation = CraftItemRelation.Any, long? actabilityLimit = null,
        CraftCategoryFilter? categories = null, bool searchRelatedItems = false,
        long? afterId = null, bool includeTotal = true, long? skillId = null, long? workbenchId = null)
        => SearchCore(text, page, pageSize, itemId, relation, actabilityLimit, null, categories, searchRelatedItems, afterId, includeTotal, skillId, workbenchId);

    public List<CraftRow> GetCraftsByIds(IEnumerable<long> craftIds)
    {
        var ids = craftIds.Distinct().ToArray();
        var found = ids.Chunk(200).SelectMany(batch => SearchCore("", 1, 500, null, CraftItemRelation.Any, null, batch).Rows)
            .ToDictionary(r => r.Id);
        return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    public List<CraftActabilityLevel> GetActabilityLevels()
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT actability_limit,COUNT(*) FROM crafts WHERE actability_limit IS NOT NULL GROUP BY actability_limit ORDER BY actability_limit";
        using var reader = command.ExecuteReader();
        var levels = new List<CraftActabilityLevel>();
        while (reader.Read()) levels.Add(new(reader.GetInt64(0), $"{reader.GetInt64(0).ToString("N0", CultureInfo.InvariantCulture)} ({reader.GetInt64(1):N0})", reader.GetInt64(1)));
        return levels;
    }

    private CraftPage SearchCore(string text, int page, int pageSize, long? itemId,
        CraftItemRelation relation, long? actabilityLimit, long[]? craftIds, CraftCategoryFilter? categories = null,
        bool searchRelatedItems = false, long? afterId = null, bool includeTotal = true, long? skillId = null, long? workbenchId = null)
    {
        if (page < 1 || pageSize is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(page));
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var names = """
            WITH names AS MATERIALIZED (
                SELECT idx, MAX(NULLIF(en_us,'')) AS title FROM localized_texts
                WHERE tbl_name='crafts' AND tbl_column_name='title' GROUP BY idx),
            related AS MATERIALIZED (
                SELECT craft_id FROM craft_products WHERE $item IS NOT NULL AND item_id=$item AND $relation IN (0,1)
                UNION SELECT craft_id FROM craft_materials WHERE $item IS NOT NULL AND item_id=$item AND $relation IN (0,2)),
            item_names AS MATERIALIZED (
                SELECT idx, MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE $relatedText=1 AND $text<>'' AND tbl_name='items' AND tbl_column_name='name' GROUP BY idx),
            matching_items AS MATERIALIZED (
                SELECT i.id FROM items i LEFT JOIN item_names n ON n.idx=i.id
                WHERE $relatedText=1 AND $text<>''
                    AND (i.id=$id OR i.name LIKE $pattern ESCAPE '\' OR n.name LIKE $pattern ESCAPE '\')),
            text_related AS MATERIALIZED (
                SELECT craft_id FROM craft_products WHERE $relation IN (0,1) AND item_id IN (SELECT id FROM matching_items)
                UNION SELECT craft_id FROM craft_materials WHERE $relation IN (0,2) AND item_id IN (SELECT id FROM matching_items))
            """;
        var filter = """
            FROM crafts c LEFT JOIN names n ON n.idx=c.id
            WHERE ($text='' OR c.id=$id OR c.title LIKE $pattern ESCAPE '\' OR n.title LIKE $pattern ESCAPE '\'
                OR ($relatedText=1 AND c.id IN (SELECT craft_id FROM text_related)))
            AND ($item IS NULL OR c.id IN (SELECT craft_id FROM related))
            AND ($actability IS NULL OR c.actability_limit=$actability)
            AND ($skill IS NULL OR c.skill_id=$skill)
            """;
        text = text.Trim();
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$id", long.TryParse(text, out var id) ? id : -1);
        command.Parameters.AddWithValue("$pattern", "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%");
        command.Parameters.AddWithValue("$item", (object?)itemId ?? DBNull.Value);
        command.Parameters.AddWithValue("$relation", (int)relation);
        command.Parameters.AddWithValue("$actability", (object?)actabilityLimit ?? DBNull.Value);
        command.Parameters.AddWithValue("$relatedText", searchRelatedItems ? 1 : 0);
        command.Parameters.AddWithValue("$skill", (object?)skillId ?? DBNull.Value);
        if (workbenchId is { } benchId)
        {
            names += ",workbench_links AS MATERIALIZED (" + WorkbenchService.LinkQuery + ")";
            filter += " AND c.id IN (SELECT craft_id FROM workbench_links WHERE doodad_id=$bench)";
            command.Parameters.AddWithValue("$bench", benchId);
        }
        if (categories is not null)
        {
            filter = filter.Replace("LEFT JOIN names", CategoryJoins + " LEFT JOIN names");
            for (var level = 0; level < 4; level++)
            {
                if (categories.At(level) is not { } category) continue;
                var column = $"cat_{"abcd"[level]}.id";
                if (category == -1) filter += $" AND {column} IS NULL";
                else
                {
                    filter += $" AND {column}=$category{level}";
                    command.Parameters.AddWithValue($"$category{level}", category);
                }
            }
        }
        var idFilter = "";
        if (craftIds is not null)
        {
            idFilter = " AND c.id IN (" + string.Join(',', craftIds.Select((_, i) => "$craft" + i)) + ")";
            for (var i = 0; i < craftIds.Length; i++) command.Parameters.AddWithValue("$craft" + i, craftIds[i]);
        }
        command.CommandText = names + " SELECT COUNT(*) " + filter + idFilter;
        var total = includeTotal ? (long)command.ExecuteScalar()! : -1;
        command.Parameters.AddWithValue("$after", (object?)afterId ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", pageSize);
        command.Parameters.AddWithValue("$offset", checked((page - 1) * pageSize));
        // Pick the lowest product row ID, including when its item has no icon.
        command.CommandText = names + ", first_products AS MATERIALIZED (SELECT craft_id, MIN(id) AS id FROM craft_products GROUP BY craft_id),"
            + " matches AS (SELECT c.id, COALESCE(n.title,c.title) AS title, c.enable, c.actability_limit " + filter + idFilter
            + " AND ($after IS NULL OR c.id>$after) ORDER BY c.id LIMIT $limit OFFSET $offset)"
            + " SELECT m.id,m.title,m.enable,m.actability_limit,ic.filename FROM matches m"
            + " LEFT JOIN first_products fp ON fp.craft_id=m.id LEFT JOIN craft_products p ON p.id=fp.id"
            + " LEFT JOIN items i ON i.id=p.item_id LEFT JOIN icons ic ON ic.id=i.icon_id ORDER BY m.id";
        var rows = new List<CraftRow>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) rows.Add(new(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? "NULL" : CraftField.Format(reader.GetValue(2)),
                reader.IsDBNull(3) ? null : reader.GetInt64(3), reader.IsDBNull(4) ? null : reader.GetString(4)));
        transaction.Commit();
        return new(rows, total);
    }

    public CraftDetail Load(long id)
    {
        EnsureDetailIndexes();
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var detail = Load(connection, transaction, id);
        transaction.Commit();
        return detail;
    }

    private static CraftDetail Load(SqliteConnection connection, SqliteTransaction transaction, long id)
    {
        var records = new List<CraftRecord>();
        foreach (var table in RecipeTables)
        {
            var columns = ReadColumns(connection, transaction, table);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"SELECT * FROM {Quote(table)} WHERE {Quote(table == "crafts" ? "id" : "craft_id")}=$id ORDER BY id";
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var values = Values(reader);
                records.Add(new($"{table}:{values["id"]}", table, table == "crafts" ? "Craft properties"
                    : (table == "craft_materials" ? "Material" : "Product") + $" - item #{values["item_id"]}", columns, values));
            }
        }
        var craft = records.FirstOrDefault(r => r.Table == "crafts")
            ?? throw new InvalidOperationException($"Craft {id} no longer exists.");
        foreach (var column in new[] { "title", "desc" })
        {
            var schema = ReadColumns(connection, transaction, "localized_texts");
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT * FROM localized_texts WHERE tbl_name='crafts' AND tbl_column_name=$column AND idx=$id";
            command.Parameters.AddWithValue("$column", column);
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            var exists = reader.Read();
            var values = exists ? Values(reader) : schema.ToDictionary(c => c.Name, c => c.Name switch
            { "id" => (object?)null, "idx" => id, "tbl_name" => "crafts", "tbl_column_name" => column, _ => "" });
            if (exists && reader.Read()) throw new InvalidOperationException($"Craft {id} has duplicate localized {column} records.");
            records.Add(new("localized:" + column, "localized_texts", column == "title" ? "English title" : "English description", schema, values, exists));
        }
        // Resolve input/output names in one query, including English localization.
        var components = records.Where(r => r.Table is "craft_materials" or "craft_products").ToList();
        if (components.Count > 0)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                WITH component_ids AS MATERIALIZED (
                    SELECT item_id FROM craft_materials WHERE craft_id=$id
                    UNION SELECT item_id FROM craft_products WHERE craft_id=$id),
                names AS MATERIALIZED (
                    SELECT idx, MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                    WHERE tbl_name='items' AND tbl_column_name='name'
                        AND idx IN (SELECT item_id FROM component_ids) GROUP BY idx)
                SELECT i.id, COALESCE(n.name,i.name) FROM items i LEFT JOIN names n ON n.idx=i.id
                WHERE i.id IN (SELECT item_id FROM component_ids)
                """;
            command.Parameters.AddWithValue("$id", id);
            var itemNames = new Dictionary<long, string>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) itemNames[reader.GetInt64(0)] = reader.GetString(1);
            for (var i = 0; i < records.Count; i++)
            {
                var record = records[i];
                if (record.Table is not ("craft_materials" or "craft_products")) continue;
                var itemId = Convert.ToInt64(record.Values["item_id"], CultureInfo.InvariantCulture);
                records[i] = record with { Title = (record.Table == "craft_materials" ? "Material" : "Product") + " - " + itemNames.GetValueOrDefault(itemId, "Missing item") + $" {CraftField.Format(record.Values.GetValueOrDefault("amount"))}x" };
            }
        }
        AddSkillInfo(connection, transaction, craft, records);
        var title = CraftField.Format(records.First(r => r.Key == "localized:title").Values.GetValueOrDefault("en_us"));
        return new(id, string.IsNullOrEmpty(title) ? CraftField.Format(craft.Values["title"]) : title, records);
    }

    private static void AddSkillInfo(SqliteConnection connection, SqliteTransaction transaction,
        CraftRecord craft, List<CraftRecord> records)
    {
        if (!long.TryParse(CraftField.Format(craft.Values.GetValueOrDefault("skill_id")), out var skillId) || skillId <= 0) return;
        var columns = ReadColumns(connection, transaction, "skills")
            .Where(c => c.Name is "id" or "name" or "desc" or "actability_group_id" or "consume_lp").ToList();
        if (!columns.Any(c => c.Name == "id")) return;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {string.Join(',', columns.Select(c => Quote(c.Name)))} FROM skills WHERE id=$id";
        command.Parameters.AddWithValue("$id", skillId);
        using (var reader = command.ExecuteReader())
        {
            if (!reader.Read()) return;
            records.Add(new($"skills:{skillId}", "skills", "Skill info", columns, Values(reader)));
        }
        var localizedColumns = ReadColumns(connection, transaction, "localized_texts");
        foreach (var column in new[] { "name", "desc" })
        {
            command.CommandText = "SELECT * FROM localized_texts WHERE tbl_name='skills' AND tbl_column_name=$column AND idx=$id ORDER BY id";
            command.Parameters.Clear(); command.Parameters.AddWithValue("$id", skillId); command.Parameters.AddWithValue("$column", column);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var values = Values(reader);
                records.Add(new($"skill-localized:{column}:{values["id"]}", "localized_texts",
                    column == "name" ? "Skill name" : "Skill description", localizedColumns, values));
            }
        }
    }

    public CraftRecord NewComponent(string table, long craftId, long itemId, long temporaryId)
    {
        if (table is not ("craft_materials" or "craft_products")) throw new ArgumentException("Choose a material or product table.");
        if (temporaryId >= 0) throw new ArgumentException("New rows need a negative temporary ID.");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var columns = ReadColumns(connection, transaction, table);
        var values = new Dictionary<string, object?>();
        foreach (var column in columns)
        {
            object? value = column.Name switch { "id" => temporaryId, "craft_id" => craftId, "item_id" => itemId, _ => null };
            if (value is null && column.Default is { } expression)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT " + expression;
                value = command.ExecuteScalar();
                if (value is DBNull) value = null;
            }
            values[column.Name] = value;
        }
        transaction.Commit();
        return new($"{table}:{temporaryId}", table, (table == "craft_materials" ? "Material" : "Product") + $" - {GetItemName(itemId)} {CraftField.Format(values.GetValueOrDefault("amount"))}x", columns, values, false);
    }

    public string GetItemName(long itemId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE((SELECT MAX(NULLIF(en_us,'')) FROM localized_texts
                WHERE tbl_name='items' AND tbl_column_name='name' AND idx=i.id),i.name)
            FROM items i WHERE i.id=$id
            """;
        command.Parameters.AddWithValue("$id", itemId);
        return command.ExecuteScalar() as string ?? "Missing item";
    }

    public CraftDetail NewCraft(long? cloneId = null)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        if (cloneId is { } sourceId)
        {
            var source = Load(connection, transaction, sourceId);
            long temporaryId = -1;
            var records = source.Records.Select(record =>
            {
                // A cloned recipe continues to use the existing shared skill.
                if (record.IsSkillInfo) return record;
                var values = new Dictionary<string, object?>(record.Values);
                values["id"] = temporaryId--;
                if (record.Table is "craft_materials" or "craft_products") values["craft_id"] = -1L;
                if (record.Table == "localized_texts") values["idx"] = -1L;
                return record with { Key = record.Table == "localized_texts" ? record.Key : $"{record.Table}:{values["id"]}", Values = values, Exists = false };
            }).ToList();
            transaction.Commit();
            return new(-1, source.Title, records, true);
        }
        var craftColumns = ReadColumns(connection, transaction, "crafts");
        var craftValues = craftColumns.ToDictionary(c => c.Name, c => DefaultValue(connection, transaction, c));
        craftValues["id"] = -1L;
        craftValues["title"] = "New craft";
        var draft = new List<CraftRecord> { new("crafts:-1", "crafts", "Craft properties", craftColumns, craftValues, false) };
        var localizedColumns = ReadColumns(connection, transaction, "localized_texts");
        foreach (var column in new[] { "title", "desc" })
        {
            var values = localizedColumns.ToDictionary(c => c.Name, c => DefaultValue(connection, transaction, c));
            values["id"] = null;
            values["idx"] = -1L;
            values["tbl_name"] = "crafts";
            values["tbl_column_name"] = column;
            values["en_us"] = column == "title" ? "New craft" : "";
            draft.Add(new("localized:" + column, "localized_texts", column == "title" ? "English title" : "English description", localizedColumns, values, false));
        }
        transaction.Commit();
        return new(-1, "New craft", draft, true);
    }

    private static object? DefaultValue(SqliteConnection connection, SqliteTransaction transaction, CraftColumn column)
    {
        if (column.Default is null)
            return column.NotNull && !column.PrimaryKey ? (column.Type.Contains("text", StringComparison.OrdinalIgnoreCase) ? "" : 0L) : null;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT " + column.Default;
        var value = command.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    public static bool SameSnapshot(CraftDetail first, CraftDetail second) => first.Id == second.Id
        && first.Records.Count == second.Records.Count
        && first.Records.All(r => second.Records.FirstOrDefault(n => n.Key == r.Key) is { } now
            && now.Table == r.Table && now.Exists == r.Exists && now.Values.Count == r.Values.Count
            && r.Values.All(v => now.Values.TryGetValue(v.Key, out var value) && SameValue(v.Value, value)));

    public long Apply(CraftDetail original, IReadOnlyList<CraftRecord> edited, IEnumerable<long>? addToPacks = null)
    {
        using var connection = database.OpenConnection(readOnly: false);
        using var transaction = connection.BeginTransaction();
        var current = original.IsNew ? original : Load(connection, transaction, original.Id);
        if (original.IsNew && original.Records.Any(r => r.IsSkillInfo))
        {
            var shared = new List<CraftRecord>();
            AddSkillInfo(connection, transaction, original.Records.Single(r => r.Table == "crafts"), shared);
            if (!SameSnapshot(original with { Records = original.Records.Where(r => r.IsSkillInfo).ToList() },
                original with { Records = shared }))
                throw new InvalidOperationException("The shared skill changed since this clone was created. Discard and clone again before applying.");
        }
        if (original.IsNew)
        {
            using var next = connection.CreateCommand();
            next.Transaction = transaction;
            next.CommandText = "SELECT COALESCE(MAX(id),0)+1 FROM crafts";
            var id = (long)next.ExecuteScalar()!;
            edited = edited.Select(record =>
            {
                var values = new Dictionary<string, object?>(record.Values);
                if (record.Table == "crafts") values["id"] = id;
                if (record.Table is "craft_materials" or "craft_products") values["craft_id"] = id;
                if (record.Table == "localized_texts" && !record.IsSkillInfo) values["idx"] = id;
                return record with { Values = values };
            }).ToList();
            original = original with { Id = id };
        }
        if (!original.IsNew && !SameSnapshot(original, current))
            throw new InvalidOperationException("This craft changed in another editor. Discard and reload before applying.");
        if (current.Records.Any(r => (r.Table is "crafts" or "localized_texts" || r.IsSkillInfo) && edited.All(e => e.Key != r.Key)))
            throw new ArgumentException("Craft and localization records cannot be removed.");
        if (edited.Select(r => r.Key).Distinct().Count() != edited.Count) throw new ArgumentException("Duplicate recipe rows.");
        foreach (var old in current.Records.Where(r => r.Exists && edited.All(e => e.Key != r.Key)))
        {
            if (old.Table is not ("craft_materials" or "craft_products")) throw new ArgumentException("Craft and localization records cannot be removed.");
            using var delete = connection.CreateCommand();
            delete.Transaction = transaction;
            delete.CommandText = $"DELETE FROM {Quote(old.Table)} WHERE id=$id AND craft_id=$craft";
            delete.Parameters.AddWithValue("$id", old.Values["id"]!);
            delete.Parameters.AddWithValue("$craft", original.Id);
            if (delete.ExecuteNonQuery() != 1) throw new InvalidOperationException("The recipe row could not be removed.");
        }
        foreach (var record in edited.OrderBy(r => r.Table == "crafts" ? 0 : r.Table == "localized_texts" ? 1 : 2))
        {
            var old = current.Records.FirstOrDefault(r => r.Key == record.Key);
            if (old is null && (record.Exists || record.Table is not ("craft_materials" or "craft_products")))
                throw new ArgumentException("Only new material and product rows can be added.");
            if (old is not null && old.Table != record.Table) throw new ArgumentException("A record's table cannot change.");
            var schema = old?.Columns ?? ReadColumns(connection, transaction, record.Table);
            if (record.Values.Count != schema.Count || schema.Any(c => !record.Values.ContainsKey(c.Name)))
                throw new ArgumentException("Recipe columns changed. Reload the craft.");
            var changes = new Dictionary<string, object?>();
            foreach (var column in schema)
            {
                var before = old?.Values.GetValueOrDefault(column.Name);
                var after = record.Values[column.Name];
                if (old is not null && (!original.IsNew || record.IsSkillInfo) && SameValue(before, after)) continue;
                var field = new CraftField { Column = column, Table = record.Table };
                if (old is { Exists: true } && field.IsReadOnly) throw new ArgumentException($"{column.Name} cannot be changed.");
                if ((old is null || !old.Exists) && column.PrimaryKey) continue;
                changes[column.Name] = ConvertValue(column, after, before);
            }
            if (changes.Count == 0) continue;
            if (record.Table == "crafts" && changes.TryGetValue("skill_id", out var skillRef)
                && skillRef is not null && Convert.ToInt64(skillRef) > 0)
            {
                using var check = connection.CreateCommand(); check.Transaction = transaction;
                check.CommandText = "SELECT COUNT(*) FROM skills WHERE id=$id";
                check.Parameters.AddWithValue("$id", skillRef);
                if ((long)check.ExecuteScalar()! != 1) throw new ArgumentException($"Skill {skillRef} does not exist.");
            }
            var insert = old is null || !old.Exists;
            if (record.Table is "craft_materials" or "craft_products")
            {
                if (old is null && !SameValue(record.Values["craft_id"], original.Id)) throw new ArgumentException("Wrong craft ID.");
                if (changes.TryGetValue("item_id", out var itemId))
                {
                    using var check = connection.CreateCommand();
                    check.Transaction = transaction;
                    check.CommandText = "SELECT COUNT(*) FROM items WHERE id=$id";
                    check.Parameters.AddWithValue("$id", itemId!);
                    if ((long)check.ExecuteScalar()! != 1) throw new ArgumentException($"Item {itemId} does not exist.");
                }
                if (changes.TryGetValue("amount", out var amount) && amount is not null && Convert.ToInt64(amount) <= 0)
                    throw new ArgumentException("Amount must be greater than zero.");
            }
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            if (insert)
            {
                using var next = connection.CreateCommand();
                next.Transaction = transaction;
                next.CommandText = $"SELECT COALESCE(MAX(id),0)+1 FROM {Quote(record.Table)}";
                var values = schema.ToDictionary(c => c.Name, c => ConvertValue(c, record.Values[c.Name], record.Values[c.Name]));
                values["id"] = next.ExecuteScalar();
                if (record.Table is "craft_materials" or "craft_products") values["craft_id"] = original.Id;
                foreach (var change in changes) values[change.Key] = change.Value;
                var names = values.Keys.ToList();
                command.CommandText = $"INSERT INTO {Quote(record.Table)} ({string.Join(',', names.Select(Quote))}) VALUES ({string.Join(',', names.Select((_, i) => "$v" + i))})";
                for (var i = 0; i < names.Count; i++) command.Parameters.AddWithValue("$v" + i, values[names[i]] ?? DBNull.Value);
            }
            else
            {
                var names = changes.Keys.ToList();
                command.CommandText = $"UPDATE {Quote(record.Table)} SET {string.Join(',', names.Select((n, i) => Quote(n) + "=$v" + i))} WHERE id=$id";
                for (var i = 0; i < names.Count; i++) command.Parameters.AddWithValue("$v" + i, changes[names[i]] ?? DBNull.Value);
                command.Parameters.AddWithValue("$id", old!.Values["id"]!);
            }
            if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("The craft record could not be saved.");
        }
        AddPackMemberships(connection, transaction, original.Id, addToPacks ?? []);
        transaction.Commit();
        return original.Id;
    }

    private static bool SameValue(object? first, object? second) => (first is null) == (second is null)
        && CraftField.Format(first) == CraftField.Format(second);

    private static object? ConvertValue(CraftColumn column, object? value, object? original)
    {
        if (value is null)
        {
            if (column.NotNull && !column.PrimaryKey) throw new ArgumentException($"{column.Name} cannot be NULL.");
            return null;
        }
        var text = CraftField.Format(value);
        var type = column.Type.ToLowerInvariant();
        if (type.Contains("bool"))
        {
            var flag = text.Trim().ToLowerInvariant() switch { "t" or "true" or "1" => true, "f" or "false" or "0" => false,
                _ => throw new ArgumentException($"{column.Name}: use t/f or true/false.") };
            // Existing rows or a quoted default ('f') mean the column stores text booleans; new rows have no original to infer from.
            var asText = original is string || CraftField.Format(original) is "t" or "f"
                || column.Default?.Trim() is ['\'', .., '\''];
            return asText ? flag ? "t" : "f" : (object)(flag ? 1L : 0L);
        }
        if (type.Contains("int")) return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer)
            ? integer : throw new ArgumentException($"{column.Name} must be a whole number.");
        if (type.Contains("real") || type.Contains("float") || type.Contains("double") || type.Contains("numeric"))
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
                ? number : throw new ArgumentException($"{column.Name} must be a number.");
        return text;
    }
    private static List<CraftColumn> ReadColumns(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info({Quote(table)})";
        using var reader = command.ExecuteReader();
        var columns = new List<CraftColumn>();
        while (reader.Read()) columns.Add(new(reader.GetString(1), reader.GetString(2), reader.GetInt64(3) != 0,
            reader.GetInt64(5) != 0, reader.IsDBNull(4) ? null : reader.GetString(4)));
        return columns;
    }
    private static Dictionary<string, object?> Values(SqliteDataReader reader) => Enumerable.Range(0, reader.FieldCount)
        .ToDictionary(reader.GetName, i => reader.IsDBNull(i) ? null : reader.GetValue(i));
    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
