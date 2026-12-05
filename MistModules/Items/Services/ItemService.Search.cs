// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Contracts;

namespace MistModules.Items.Services;

public sealed partial class ItemService
{
    public ItemPage Search(string text, int? implId, int page, int pageSize = 500,
        long? categoryId = null, long? afterId = null, bool includeTotal = true, bool assetLookup = false)
    {
        if (page < 1 || pageSize < 1 || pageSize > 500) throw new ArgumentOutOfRangeException(nameof(page));
        using var connection = _database.OpenConnection();
        // Materialize localization once: this database does not have lookup indexes.
        var name = _database.Localisation.SqlAggregate(GameLocalisation.AvailableColumns(connection));
        var from = $"""
            WITH names AS MATERIALIZED (
                SELECT idx, {name} AS en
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
            """ + " " + predicate;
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
        var name = _database.Localisation.SqlAggregate(GameLocalisation.AvailableColumns(connection));
        command.CommandText = $"""
            WITH names AS MATERIALIZED (
                SELECT idx, {name} AS name FROM localized_texts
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
        var name = _database.Localisation.SqlAggregate(GameLocalisation.AvailableColumns(connection));
        var from = $"""
            WITH names AS MATERIALIZED (
                SELECT idx, {name} AS name FROM localized_texts
                WHERE tbl_name='items' AND tbl_column_name='name' GROUP BY idx)
            """;
        if (assetLookup) from += BuildAssetLookup(connection);
        var predicate = assetLookup ? "i.id IN (SELECT item_id FROM asset_items)" : """
            ($text='' OR i.id=$id OR i.name LIKE $pattern ESCAPE '\' OR n.name LIKE $pattern ESCAPE '\')
            """;
        command.CommandText = from + """
             SELECT i.impl_id,i.category_id,COUNT(*) FROM items i LEFT JOIN names n ON n.idx=i.id
             WHERE
            """ + " " + predicate + " GROUP BY i.impl_id,i.category_id";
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
            categories.Add(new(category, UiText.Format("Items.UnknownCategoryFallback", category)));
        var types = Types.ToList();
        foreach (var type in counts.Select(c => c.TypeId).Distinct().Where(id => types.All(t => t.Id != id)))
            types.Add(new(type, UiText.Format("Items.UnknownImplementationFallback", type), null, null));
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
        => FindItems(itemIds).Select(row => new ItemRow(row.Id, row.Name, row.ImplId, row.CategoryId, row.Level,
            row.IconId, row.IconFilename)).ToList();

    public IReadOnlyList<ItemLookupRow> FindItems(IEnumerable<long> itemIds)
    {
        var ids = itemIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        var found = new Dictionary<long, ItemLookupRow>();
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var quest = ReadColumns(connection, transaction, "items").Any(c => c.Name == "loot_quest_id") ? "COALESCE(i.loot_quest_id,0)" : "0";
        var name = _database.Localisation.SqlAggregate(GameLocalisation.AvailableColumns(connection, transaction));
        foreach (var batch in ids.Chunk(200))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var parameters = string.Join(',', batch.Select((_, i) => "$id" + i));
            command.CommandText = $"""
                WITH names AS MATERIALIZED (
                    SELECT idx, {name} AS name FROM localized_texts
                    WHERE tbl_name='items' AND tbl_column_name='name' AND idx IN ({parameters}) GROUP BY idx)
                SELECT i.id, COALESCE(n.name,i.name,$unnamedItem), i.impl_id, i.category_id, i.level, i.icon_id, ic.filename, {quest}
                FROM items i LEFT JOIN names n ON n.idx=i.id LEFT JOIN icons ic ON ic.id=i.icon_id
                WHERE i.id IN ({parameters})
                """;
            command.Parameters.AddWithValue("$unnamedItem", UiText.Get("Items.UnnamedItemFallback"));
            for (var i = 0; i < batch.Length; i++) command.Parameters.AddWithValue("$id" + i, batch[i]);
            using var reader = command.ExecuteReader();
            while (reader.Read()) found[reader.GetInt64(0)] = new ItemLookupRow(reader.GetInt64(0), reader.GetString(1),
                reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5), reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetInt64(7));
        }
        transaction.Commit();
        return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }
}
