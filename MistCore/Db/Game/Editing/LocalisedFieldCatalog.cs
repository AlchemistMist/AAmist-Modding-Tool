// Author: AAmistAI
using Microsoft.Data.Sqlite;

namespace MistCore.Db.Game.Editing;

public sealed record LocalisedField(string Table, string Field, string? SourceKey);

/// <summary>Reads the table/field inventory from the active Compact, including tables without an app module.</summary>
public static class LocalisedFieldCatalog
{
    public static IReadOnlyList<LocalisedField> Read(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_schema WHERE type='table' AND name='localized_texts'";
        if (command.ExecuteScalar() is null
            || !ReadColumns(connection, transaction, "localized_texts").IsSupersetOf(["tbl_name", "tbl_column_name"]))
            return [];
        command.CommandText = """
            SELECT DISTINCT tbl_name, tbl_column_name FROM localized_texts
            WHERE tbl_name IS NOT NULL AND tbl_column_name IS NOT NULL
            ORDER BY tbl_name, tbl_column_name
            """;
        var pairs = new List<(string Table, string Field)>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) pairs.Add((reader.GetString(0), reader.GetString(1)));

        var fields = new List<LocalisedField>(pairs.Count);
        foreach (var table in pairs.GroupBy(pair => pair.Table, StringComparer.Ordinal))
        {
            var columns = ReadColumns(connection, transaction, table.Key);
            var key = SourceKey(table.Key, columns);
            foreach (var pair in table)
                fields.Add(new(pair.Table, pair.Field, columns.Contains(pair.Field) ? key : null));
        }
        return fields;
    }

    public static string? GetSourceKey(SqliteConnection connection, SqliteTransaction? transaction, string table, string field)
    {
        var columns = ReadColumns(connection, transaction, table);
        return columns.Contains(field) ? SourceKey(table, columns) : null;
    }

    public static string? GetRecordKey(SqliteConnection connection, SqliteTransaction? transaction, string table)
        => SourceKey(table, ReadColumns(connection, transaction, table));

    private static string? SourceKey(string table, HashSet<string> columns)
    {
        var expected = table switch
        {
            "festival_zones" => "zone_group_id",
            "hotkeys" => "action_id",
            "tradegood_priceindices" => "stock",
            _ => "id"
        };
        return columns.Contains(expected) ? expected : null;
    }

    private static HashSet<string> ReadColumns(SqliteConnection connection, SqliteTransaction? transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA table_info(" + Quote(table) + ")";
        using var reader = command.ExecuteReader();
        var columns = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read()) columns.Add(reader.GetString(1));
        return columns;
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
}
