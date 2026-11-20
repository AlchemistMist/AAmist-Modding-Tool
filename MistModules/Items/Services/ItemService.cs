// Author: AAmistAI
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;

namespace MistModules.Items.Services;

public sealed class ItemService
{
    private readonly GameDatabase _database;
    private readonly JsonDocument _relationships;
    public IReadOnlyList<ItemType> Types { get; }

    public ItemService(GameDatabase database)
    {
        _database = database;
        using var stream = typeof(ItemService).Assembly.GetManifestResourceStream(
            "MistModules.Items.Services.item_impl_map.json")!;
        using var json = JsonDocument.Parse(stream);
        Types = json.RootElement.GetProperty("impls").EnumerateArray().Select(e => new ItemType(
            e.GetProperty("impl_id").GetInt32(), e.GetProperty("enum_name").GetString()!,
            e.GetProperty("side_table").GetString(), e.GetProperty("join_column").GetString())).ToList();
        using var relationships = typeof(ItemService).Assembly.GetManifestResourceStream(
            "MistModules.Items.Services.relationships.json")!;
        _relationships = JsonDocument.Parse(relationships);
    }

    public ItemPage Search(string text, int? implId, int page, int pageSize = 500,
        long? categoryId = null, long? afterId = null, bool includeTotal = true, bool assetLookup = false)
    {
        if (page < 1 || pageSize < 1 || pageSize > 500) throw new ArgumentOutOfRangeException(nameof(page));
        using var connection = _database.OpenConnection();
        // Materialize localization once: this database does not have lookup indexes.
        var from = """
            WITH names AS MATERIALIZED (
                SELECT idx, MAX(NULLIF(en_us, '')) AS en
                FROM localized_texts WHERE tbl_name = 'items' AND tbl_column_name = 'name'
                GROUP BY idx)
            """;
        if (assetLookup) from += BuildAssetLookup(connection);
        var predicate = assetLookup ? "i.id IN (SELECT item_id FROM asset_items)" : """
            ($text = '' OR i.id = $id OR i.name LIKE $pattern ESCAPE '\'
                 OR n.en LIKE $pattern ESCAPE '\')
            """;
        var where = """
            FROM items i LEFT JOIN names n ON n.idx = i.id LEFT JOIN icons ic ON ic.id = i.icon_id
            WHERE ($type IS NULL OR i.impl_id = $type)
              AND ($category IS NULL OR i.category_id = $category)
              AND 
            """ + predicate;
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$type", (object?)implId ?? DBNull.Value);
        command.Parameters.AddWithValue("$category", (object?)categoryId ?? DBNull.Value);
        command.Parameters.AddWithValue("$text", text.Trim());
        command.Parameters.AddWithValue("$id", long.TryParse(text.Trim(), out var id) ? id : -1);
        command.Parameters.AddWithValue("$pattern", "%" + text.Trim().Replace("\\", "\\\\")
            .Replace("%", "\\%").Replace("_", "\\_") + "%");
        command.Parameters.AddWithValue("$assetPattern", "%" + text.Trim().Replace('\\', '/').Replace("%", "\\%").Replace("_", "\\_") + "%");
        command.CommandText = from + " SELECT COUNT(*) " + where;
        var total = includeTotal ? (long)command.ExecuteScalar()! : -1;
        command.CommandText = from + " SELECT i.id, COALESCE(n.en, i.name), i.impl_id, i.category_id, i.level, i.icon_id, ic.filename "
            + where + " AND ($after IS NULL OR i.id > $after) ORDER BY i.id LIMIT $limit OFFSET $offset";
        command.Parameters.AddWithValue("$after", (object?)afterId ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", pageSize);
        command.Parameters.AddWithValue("$offset", checked((page - 1) * pageSize));
        using var reader = command.ExecuteReader();
        var rows = new List<ItemRow>();
        while (reader.Read())
            rows.Add(new ItemRow(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2),
                reader.GetInt64(3), reader.GetInt64(4), reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        return new ItemPage(rows, total);
    }

    public string? GetIconFilename(long id)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT ic.filename FROM items i LEFT JOIN icons ic ON ic.id=i.icon_id WHERE i.id=$id";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as string;
    }

    public List<ItemCategory> GetCategories()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            WITH names AS MATERIALIZED (
                SELECT idx, MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE tbl_name='item_categories' AND tbl_column_name='name' GROUP BY idx)
            SELECT c.id, COALESCE(n.name,c.name) FROM item_categories c
            LEFT JOIN names n ON n.idx=c.id ORDER BY COALESCE(n.name,c.name), c.id
            """;
        using var reader = command.ExecuteReader();
        var categories = new List<ItemCategory>();
        while (reader.Read()) categories.Add(new ItemCategory(reader.GetInt64(0), reader.GetString(1)));
        return categories;
    }

    public ItemFilterCatalog GetFilterCatalog(string text = "", bool assetLookup = false)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        var from = """
            WITH names AS MATERIALIZED (
                SELECT idx, MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE tbl_name='items' AND tbl_column_name='name' GROUP BY idx)
            """;
        if (assetLookup) from += BuildAssetLookup(connection);
        var predicate = assetLookup ? "i.id IN (SELECT item_id FROM asset_items)" : """
            ($text='' OR i.id=$id OR i.name LIKE $pattern ESCAPE '\' OR n.name LIKE $pattern ESCAPE '\')
            """;
        command.CommandText = from + """
             SELECT i.impl_id,i.category_id,COUNT(*) FROM items i LEFT JOIN names n ON n.idx=i.id
             WHERE 
            """ + predicate + " GROUP BY i.impl_id,i.category_id";
        text = text.Trim();
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$id", long.TryParse(text, out var id) ? id : -1);
        command.Parameters.AddWithValue("$pattern", "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%");
        command.Parameters.AddWithValue("$assetPattern", "%" + text.Replace('\\', '/').Replace("%", "\\%").Replace("_", "\\_") + "%");
        var counts = new List<ItemFilterCount>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) counts.Add(new(reader.GetInt32(0), reader.GetInt64(1), reader.GetInt64(2)));
        var categories = GetCategories();
        foreach (var category in counts.Select(c => c.CategoryId).Distinct().Where(id => categories.All(c => c.Id != id)))
            categories.Add(new(category, $"Category #{category}"));
        var types = Types.ToList();
        foreach (var type in counts.Select(c => c.TypeId).Distinct().Where(id => types.All(t => t.Id != id)))
            types.Add(new(type, $"Implementation #{type}", null, null));
        return new(categories, types, counts);
    }

    // Resolve visual files back through shared armor groups and chained item assets.
    // Schema checks also allow lookup against older or partial game databases.
    private string BuildAssetLookup(SqliteConnection connection)
    {
        List<string> Columns(string table)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info({Quote(table)})";
            using var reader = command.ExecuteReader();
            var columns = new List<string>();
            while (reader.Read()) columns.Add(reader.GetString(1));
            return columns;
        }
        var assets = Columns("item_assets");
        var models = Columns("models");
        var armor = Columns("armor_assets");
        var mappings = Columns("item_armor_assets");
        var seeds = new List<string>();
        if (assets.Contains("path"))
            seeds.Add("SELECT id FROM item_assets WHERE $text<>'' AND REPLACE(path, char(92), '/') LIKE $assetPattern ESCAPE '\\'");
        if (assets.Contains("model_id") && models.Contains("name"))
            seeds.Add("SELECT a.id FROM item_assets a JOIN models m ON m.id=a.model_id "
                + "WHERE $text<>'' AND m.name LIKE $pattern ESCAPE '\\'");
        if (assets.Contains("more_asset_id"))
            seeds.Add("SELECT a.id FROM item_assets a JOIN matching_assets m ON m.id=a.more_asset_id");
        var armorSeeds = new List<string>();
        if (armor.Contains("default_asset_id"))
            armorSeeds.Add("SELECT id FROM armor_assets WHERE default_asset_id IN (SELECT id FROM matching_assets)");
        if (mappings.Contains("armor_asset_id") && mappings.Contains("asset_id"))
            armorSeeds.Add("SELECT armor_asset_id FROM item_armor_assets WHERE asset_id IN (SELECT id FROM matching_assets)");
        var items = new List<string>();
        foreach (var table in Types.Select(t => t.Table).OfType<string>().Distinct())
        {
            var columns = Columns(table);
            if (!columns.Contains("item_id")) continue;
            foreach (var column in columns.Where(c => c.StartsWith("asset", StringComparison.Ordinal) && c.EndsWith("_id", StringComparison.Ordinal)))
            {
                var matches = table == "item_armors" ? "matching_armor" : "matching_assets";
                items.Add($"SELECT item_id FROM {Quote(table)} WHERE {Quote(column)} IN (SELECT id FROM {matches})");
            }
        }
        return ", matching_assets(id) AS (" + (seeds.Count > 0 ? string.Join(" UNION ", seeds) : "SELECT NULL WHERE 0")
            + "), matching_armor(id) AS (" + (armorSeeds.Count > 0 ? string.Join(" UNION ", armorSeeds) : "SELECT NULL WHERE 0")
            + "), asset_items(item_id) AS (" + (items.Count > 0 ? string.Join(" UNION ", items) : "SELECT NULL WHERE 0") + ") ";
    }

    public List<ItemRow> GetItemsByIds(IEnumerable<long> itemIds)
    {
        var ids = itemIds.Distinct().ToList();
        var found = new Dictionary<long, ItemRow>();
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        foreach (var batch in ids.Chunk(200))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var parameters = string.Join(',', batch.Select((_, i) => "$id" + i));
            command.CommandText = $"""
                WITH names AS MATERIALIZED (
                    SELECT idx, MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                    WHERE tbl_name='items' AND tbl_column_name='name' AND idx IN ({parameters}) GROUP BY idx)
                SELECT i.id, COALESCE(n.name,i.name), i.impl_id, i.category_id, i.level, i.icon_id, ic.filename
                FROM items i LEFT JOIN names n ON n.idx=i.id LEFT JOIN icons ic ON ic.id=i.icon_id
                WHERE i.id IN ({parameters})
                """;
            for (var i = 0; i < batch.Length; i++) command.Parameters.AddWithValue("$id" + i, batch[i]);
            using var reader = command.ExecuteReader();
            while (reader.Read()) found[reader.GetInt64(0)] = new ItemRow(reader.GetInt64(0), reader.GetString(1),
                reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5), reader.IsDBNull(6) ? null : reader.GetString(6));
        }
        transaction.Commit();
        return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    public ItemDetail Load(long id)
    {
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var detail = Load(connection, transaction, id);
        transaction.Commit();
        return detail;
    }

    public string? GetIconFilename(object? iconId)
    {
        if (iconId is null) return null;
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT filename FROM icons WHERE id=$id";
        command.Parameters.AddWithValue("$id", iconId);
        return command.ExecuteScalar() as string;
    }

    private ItemDetail Load(SqliteConnection connection, SqliteTransaction transaction, long id, bool includeReferences = true)
    {
        var item = ReadRecord(connection, transaction, "items", "items", "id", id)
            ?? throw new InvalidOperationException($"Item {id} no longer exists.");
        var records = new List<ItemRecord> { item };
        var type = Types.FirstOrDefault(t => t.Id == Convert.ToInt32(item.Values["impl_id"]));
        if (type?.Table is { } table && type.JoinColumn is { } join)
        {
            var side = ReadRecord(connection, transaction, table, table, join, id);
            if (side is not null) records.Add(side);
        }
        foreach (var column in new[] { "name", "description" })
        {
            var schema = ReadColumns(connection, transaction, "localized_texts");
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT * FROM localized_texts WHERE tbl_name='items' AND tbl_column_name=$column AND idx=$id";
            command.Parameters.AddWithValue("$column", column);
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            var exists = reader.Read();
            var values = exists ? Values(reader) : schema.ToDictionary(c => c.Name, c =>
                c.Name switch { "id" => (object?)null, "idx" => id, "tbl_name" => "items",
                    "tbl_column_name" => column, _ => "" });
            if (exists && reader.Read())
                throw new InvalidOperationException($"Item {id} has duplicate localized {column} records.");
            records.Add(new ItemRecord("localized:" + column, "localized_texts", schema, values, exists));
        }
        var nameRecord = records.First(r => r.Key == "localized:name");
        var name = ItemField.Format(nameRecord.Values.GetValueOrDefault("en_us"));
        if (string.IsNullOrEmpty(name)) name = ItemField.Format(item.Values["name"]);
        return new ItemDetail(id, name, records,
            includeReferences ? ReadReferences(connection, transaction, records) : null,
            includeReferences ? ReadAssets(connection, transaction, records) : null);
    }

    public void Apply(ItemDetail original, IReadOnlyList<ItemChange> changes)
    {
        if (changes.Count == 0) return;
        using var connection = _database.OpenConnection(readOnly: false);
        using var transaction = connection.BeginTransaction();
        var current = Load(connection, transaction, original.Id, includeReferences: false);
        foreach (var record in original.Records)
        {
            var now = current.Records.FirstOrDefault(r => r.Key == record.Key);
            if (now is null || now.Exists != record.Exists || now.Values.Count != record.Values.Count
                || record.Values.Any(v => !now.Values.TryGetValue(v.Key, out var value) || !Equals(v.Value, value)))
                throw new InvalidOperationException("This item changed in another editor. Discard and reload before applying.");
        }
        foreach (var group in changes.GroupBy(c => c.RecordKey))
        {
            var record = current.Records.Single(r => r.Key == group.Key);
            var converted = new Dictionary<string, object?>();
            foreach (var change in group)
            {
                var column = record.Columns.Single(c => c.Name == change.Column);
                var field = new ItemField { Table = record.Table, RecordKey = record.Key, Column = column };
                if (field.IsReadOnly) throw new InvalidOperationException($"{column.Name} cannot be changed.");
                converted.Add(column.Name, ConvertValue(column, change.Value, record.Values[column.Name]));
            }
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            if (!record.Exists)
            {
                // Only missing localization records can be created by the details editor.
                if (record.Table != "localized_texts") throw new InvalidOperationException("The record is missing.");
                using var nextId = connection.CreateCommand();
                nextId.Transaction = transaction;
                nextId.CommandText = "SELECT COALESCE(MAX(id),0)+1 FROM localized_texts";
                var values = new Dictionary<string, object?>(record.Values) { ["id"] = nextId.ExecuteScalar() };
                foreach (var pair in converted) values[pair.Key] = pair.Value;
                var names = values.Keys.ToList();
                command.CommandText = $"INSERT INTO {Quote(record.Table)} ({string.Join(',', names.Select(Quote))}) "
                    + $"VALUES ({string.Join(',', names.Select((_, i) => "$v" + i))})";
                for (var i = 0; i < names.Count; i++)
                    command.Parameters.AddWithValue("$v" + i, values[names[i]] ?? DBNull.Value);
            }
            else
            {
                var names = converted.Keys.ToList();
                var keys = record.Columns.Where(c => c.PrimaryKey).ToList();
                if (keys.Count == 0) throw new InvalidOperationException("This table has no primary key.");
                command.CommandText = $"UPDATE {Quote(record.Table)} SET "
                    + string.Join(',', names.Select((n, i) => Quote(n) + "=$v" + i)) + " WHERE "
                    + string.Join(" AND ", keys.Select((k, i) => Quote(k.Name) + "=$k" + i));
                for (var i = 0; i < names.Count; i++)
                    command.Parameters.AddWithValue("$v" + i, converted[names[i]] ?? DBNull.Value);
                for (var i = 0; i < keys.Count; i++)
                    command.Parameters.AddWithValue("$k" + i, record.Values[keys[i].Name]!);
            }
            if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("The item record could not be saved.");
        }
        var editedNames = changes.Where(change =>
                (change.RecordKey == "items" && change.Column == "name")
                || (change.RecordKey == "localized:name" && change.Column == "en_us"))
            .Select(change => change.Value).ToList();
        MistCore.Db.Game.Editing.NameSynchronization.Apply(connection, transaction, "items", original.Id, editedNames);
        transaction.Commit();
    }

    private static object? ConvertValue(ItemColumn column, object? value, object? original)
    {
        if (value is null)
        {
            if (column.NotNull) throw new ArgumentException($"{column.Name} cannot be NULL.");
            return null;
        }
        var text = ItemField.Format(value);
        var type = column.Type.ToLowerInvariant();
        if (type.Contains("bool"))
        {
            var normalized = text.Trim().ToLowerInvariant();
            var boolean = normalized switch { "t" or "true" or "1" => true,
                "f" or "false" or "0" => false, _ => throw new ArgumentException($"{column.Name}: use t/f or true/false.") };
            return original is string ? (object)(boolean ? "t" : "f") : boolean ? 1L : 0L;
        }
        if (type.Contains("int"))
            return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer)
                ? integer : throw new ArgumentException($"{column.Name} must be a whole number.");
        if (type.Contains("float") || type.Contains("real") || type.Contains("double") || type.Contains("numeric"))
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
                ? number : throw new ArgumentException($"{column.Name} must be a number.");
        return text;
    }

    private static ItemAssetSummary ReadAssets(SqliteConnection connection, SqliteTransaction transaction,
        List<ItemRecord> records)
    {
        var armorIds = new HashSet<long>();
        var assetIds = new HashSet<long>();
        foreach (var record in records.Where(r => r.Table != "localized_texts"))
        foreach (var (column, value) in record.Values)
        {
            if (!column.StartsWith("asset", StringComparison.Ordinal) || !column.EndsWith("_id", StringComparison.Ordinal)
                || !long.TryParse(ItemField.Format(value), out var id) || id <= 0) continue;
            if (record.Table == "item_armors") armorIds.Add(id);
            else assetIds.Add(id);
        }
        if (armorIds.Count > 0)
        {
            var sources = new List<string>();
            if (ReadColumns(connection, transaction, "armor_assets").Any(c => c.Name == "default_asset_id"))
                sources.Add("SELECT default_asset_id FROM armor_assets WHERE id=$id");
            var mappingColumns = ReadColumns(connection, transaction, "item_armor_assets");
            if (mappingColumns.Any(c => c.Name == "armor_asset_id") && mappingColumns.Any(c => c.Name == "asset_id"))
                sources.Add("SELECT asset_id FROM item_armor_assets WHERE armor_asset_id=$id");
            if (sources.Count > 0)
            foreach (var id in armorIds)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = string.Join(" UNION ", sources);
                command.Parameters.AddWithValue("$id", id);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    if (!reader.IsDBNull(0) && reader.GetInt64(0) > 0) assetIds.Add(reader.GetInt64(0));
            }
        }
        var assets = new List<ItemAsset>();
        var columns = ReadColumns(connection, transaction, "item_assets");
        var hasPath = columns.Any(c => c.Name == "path");
        var hasMore = columns.Any(c => c.Name == "more_asset_id");
        if (columns.Count > 0)
        {
            var pending = new Queue<long>(assetIds);
            while (pending.TryDequeue(out var id))
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT " + (hasPath ? "path" : "NULL") + ","
                    + (hasMore ? "more_asset_id" : "NULL") + " FROM item_assets WHERE id=$id";
                command.Parameters.AddWithValue("$id", id);
                using var reader = command.ExecuteReader();
                if (!reader.Read()) continue;
                var path = reader.IsDBNull(0) ? "" : reader.GetString(0);
                assets.Add(new ItemAsset(id, path.Replace('\\', '/').Split('/')[^1], path));
                if (!reader.IsDBNull(1) && reader.GetInt64(1) is > 0 and var more && assetIds.Add(more))
                    pending.Enqueue(more);
            }
        }
        // Keep referenced IDs visible even when the asset record is missing.
        foreach (var id in assetIds.Where(id => assets.All(a => a.Id != id)))
            assets.Add(new ItemAsset(id, "(missing asset)"));
        return new ItemAssetSummary(armorIds.Order().ToList(), assets.OrderBy(a => a.Id).ToList());
    }

    private List<ItemReference> ReadReferences(SqliteConnection connection, SqliteTransaction transaction,
        List<ItemRecord> records)
    {
        var references = new List<(string Label, string Table, Dictionary<string, object?> Values)>();
        var tables = _relationships.RootElement.GetProperty("tables");
        foreach (var record in records.Where(r => r.Table != "localized_texts"))
        {
            if (!tables.TryGetProperty(record.Table, out var definition)
                || !definition.TryGetProperty("links", out var links)) continue;
            foreach (var link in links.EnumerateObject())
            {
                if (link.Name == "item_id" || !record.Values.TryGetValue(link.Name, out var value)
                    || !long.TryParse(ItemField.Format(value), out var key) || key <= 0) continue;
                var table = link.Value.ValueKind == JsonValueKind.String ? link.Value.GetString()!
                    : link.Value.GetProperty("table").GetString()!;
                if (table is "icons" or "items" or "item_assets" or "item_armor_assets" or "armor_assets") continue;
                var column = link.Value.ValueKind == JsonValueKind.Object
                    && link.Value.TryGetProperty("column", out var col) ? col.GetString()! : "id";
                if (!ReadColumns(connection, transaction, table).Any(c => c.Name == column)) continue;
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"SELECT * FROM {Quote(table)} WHERE {Quote(column)}=$id LIMIT 20";
                command.Parameters.AddWithValue("$id", key);
                using var reader = command.ExecuteReader();
                while (reader.Read()) references.Add((link.Name.Replace("_id", "").Replace('_', ' '), table, Values(reader)));
            }
        }
        var localized = new Dictionary<(string, string, long), string>();
        if (references.Count > 0)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var names = references.Select(r => r.Table).Distinct().ToList();
            var ids = references.Where(r => r.Values.ContainsKey("id"))
                .Select(r => Convert.ToInt64(r.Values["id"])).Distinct().ToList();
            command.CommandText = "SELECT tbl_name,tbl_column_name,idx,en_us FROM localized_texts "
                + "WHERE tbl_column_name IN ('name','description') AND en_us IS NOT NULL AND en_us<>'' AND tbl_name IN ("
                + string.Join(',', names.Select((_, i) => "$t" + i)) + ") AND idx IN ("
                + string.Join(',', ids.Select((_, i) => "$i" + i)) + ")";
            for (var i = 0; i < names.Count; i++) command.Parameters.AddWithValue("$t" + i, names[i]);
            for (var i = 0; i < ids.Count; i++) command.Parameters.AddWithValue("$i" + i, ids[i]);
            using var reader = command.ExecuteReader();
            while (reader.Read()) localized[(reader.GetString(0), reader.GetString(1), reader.GetInt64(2))] = reader.GetString(3);
        }
        return references.Select(r =>
        {
            var id = r.Values.TryGetValue("id", out var key) ? Convert.ToInt64(key) : 0;
            string Text(string column, object? raw) => localized.GetValueOrDefault((r.Table, column, id), ItemField.Format(raw));
            var title = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(r.Label);
            if (r.Values.TryGetValue("name", out var name)) title += " - " + Text("name", name);
            return new ItemReference(title, r.Table, r.Values.Select(v => new ReferenceValue(
                CultureInfo.InvariantCulture.TextInfo.ToTitleCase(v.Key.Replace('_', ' ')),
                v.Value is null ? "NULL" : Text(v.Key, v.Value))).ToList());
        }).ToList();
    }

    private static ItemRecord? ReadRecord(SqliteConnection connection, SqliteTransaction transaction,
        string key, string table, string column, long id)
    {
        var columns = ReadColumns(connection, transaction, table);
        if (columns.Count == 0) return null;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT * FROM {Quote(table)} WHERE {Quote(column)}=$id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var values = Values(reader);
        if (reader.Read()) throw new InvalidOperationException($"Multiple {table} records found for item {id}.");
        return new ItemRecord(key, table, columns, values);
    }

    private static List<ItemColumn> ReadColumns(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info({Quote(table)})";
        using var reader = command.ExecuteReader();
        var columns = new List<ItemColumn>();
        while (reader.Read()) columns.Add(new ItemColumn(reader.GetString(1), reader.GetString(2),
            reader.GetInt64(3) != 0, reader.GetInt64(5) != 0));
        return columns;
    }

    private static Dictionary<string, object?> Values(SqliteDataReader reader)
        => Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName,
            i => reader.IsDBNull(i) ? null : reader.GetValue(i));
    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
