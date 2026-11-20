// Author: AAmistAI
using Microsoft.Data.Sqlite;

namespace MistCore.Db.Game.Editing;

/// <summary>Keeps a renamed definition and its English display name in one transaction.</summary>
public static class NameSynchronization
{
    public static void Apply(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id, IReadOnlyList<object?> editedNames)
    {
        if (editedNames.Count == 0) return;
        if (table is not ("items" or "skills")) throw new ArgumentException("Unsupported name table.");
        var name = editedNames[0] as string
            ?? throw new ArgumentException("The name cannot be NULL.");
        if (editedNames.Any(value => !Equals(value, name)))
            throw new ArgumentException("The base name and English name must match. Change only one, or set both to the same name.");

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"UPDATE {table} SET name=$name WHERE id=$id";
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$id", id);
        if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("The renamed record is missing.");
        command.Parameters.AddWithValue("$table", table);
        command.CommandText = "UPDATE localized_texts SET en_us=$name WHERE tbl_name=$table AND tbl_column_name='name' AND idx=$id";
        if (command.ExecuteNonQuery() > 0) return;

        // Match the item editor's missing-localisation defaults, including other language columns.
        using var schema = connection.CreateCommand();
        schema.Transaction = transaction;
        schema.CommandText = "PRAGMA table_info(localized_texts)";
        var columns = new List<string>();
        using (var reader = schema.ExecuteReader())
            while (reader.Read()) columns.Add(reader.GetString(1));
        if (!columns.Contains("en_us")) throw new InvalidOperationException("English localisation is not available.");
        static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
        command.CommandText = "INSERT INTO localized_texts (" + string.Join(',', columns.Select(Quote))
            + ") SELECT " + string.Join(',', columns.Select(column => column switch
            {
                "id" => "(SELECT COALESCE(MAX(id),0)+1 FROM localized_texts)",
                "tbl_name" => "$table", "tbl_column_name" => "'name'", "idx" => "$id", "en_us" => "$name", _ => "''"
            }));
        command.ExecuteNonQuery();
    }
}
