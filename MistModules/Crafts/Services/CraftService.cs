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
