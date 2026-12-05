// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MistModules.Items.Services;

public sealed partial class ItemService
{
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
            assets.Add(new ItemAsset(id, UiText.Get("Items.MissingAssetFallback")));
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
                while (reader.Read()) references.Add((link.Name, table, Values(reader)));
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
            var title = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(r.Label.Replace("_id", "").Replace('_', ' '));
            var displayTitle = ItemDisplayText.RelationshipLabel(r.Label, title);
            if (r.Values.TryGetValue("name", out var name))
            {
                var targetName = Text("name", name);
                title += " - " + targetName;
                displayTitle = UiText.Format("Items.ItemReferenceHeading", displayTitle, targetName);
            }
            return new ItemReference(title, r.Table, r.Values.Select(v => new ReferenceValue(
                CultureInfo.InvariantCulture.TextInfo.ToTitleCase(v.Key.Replace('_', ' ')),
                v.Value is null ? "NULL" : Text(v.Key, v.Value))
                {
                    DisplayName = ItemDisplayText.FieldLabel(v.Key)
                }).ToList()) { DisplayTitle = displayTitle };
        }).ToList();
    }
}
