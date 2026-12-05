// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Contracts;

namespace MistModules.Crafts.Services;

public sealed partial class CraftService(GameDatabase database, IItemLookup items)
{
    public string EditLanguage => database.Localisation.PreferredColumn;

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
        return WithItemTitles(detail);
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
                records.Add(new($"{table}:{values["id"]}", table, table == "crafts" ? UiText.Get("Crafts.RecipePropertiesHeading")
                    : (table == "craft_materials" ? UiText.Get("Crafts.RecipeMaterialColumn") : UiText.Get("Crafts.RecipeProductLabel")) + UiText.Format("Crafts.RecipeComponentSourceItemSuffix", values["item_id"]), columns, values));
            }
        }
        var craft = records.FirstOrDefault(r => r.Table == "crafts")
            ?? throw new InvalidOperationException(UiText.Format("Crafts.CraftNumberNoLongerExists", id));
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
            if (exists && reader.Read()) throw new InvalidOperationException(UiText.Format("Crafts.RecipeHasDuplicateLocalisedRecords", id, column));
            records.Add(new("localized:" + column, "localized_texts", column == "title" ? UiText.Get("Crafts.RecipeEnglishTitleLabel") : UiText.Get("Crafts.RecipeEnglishDescriptionLabel"), schema, values, exists));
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
            records.Add(new($"skills:{skillId}", "skills", UiText.Get("Crafts.RecipeSkillInformationHeading"), columns, Values(reader)));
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
                    column == "name" ? UiText.Get("Crafts.RecipeSkillNameLabel") : UiText.Get("Crafts.RecipeSkillDescriptionLabel"), localizedColumns, values));
            }
        }
    }

    public string GetItemName(long itemId) => GetOverviewItem(itemId).Name;

    private CraftDetail WithItemTitles(CraftDetail detail)
    {
        var components = detail.Records.Where(r => r.Table is "craft_materials" or "craft_products").ToArray();
        long ItemId(CraftRecord row) => Convert.ToInt64(row.Values["item_id"], CultureInfo.InvariantCulture);
        var names = GetOverviewItems(components.Select(ItemId));
        return detail with
        {
            Records = detail.Records.Select(row => row.Table is "craft_materials" or "craft_products"
                ? row with { Title = (row.Table == "craft_materials" ? UiText.Get("Crafts.RecipeMaterialColumn") : UiText.Get("Crafts.RecipeProductLabel")) +
                    UiText.Format("Crafts.RecipeComponentNameAndAmountSuffix", names[ItemId(row)].Name, CraftField.Format(row.Values.GetValueOrDefault("amount"))) }
                : row).ToList()
        };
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
