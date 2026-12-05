// Author: AAmistAI
using Microsoft.Data.Sqlite;

namespace MistCore.Db.App;

internal sealed class TranslationReviewStore(string appPath, string compactPath)
{
    internal const string Schema = "mist_app";
    internal const string Table = "mist_name_translation_review";
    internal const string QualifiedTable = Schema + "." + Table;
    internal const string CreateTable = """
        CREATE TABLE IF NOT EXISTS mist_name_translation_review (
            compact_path TEXT NOT NULL COLLATE NOCASE,
            localized_id INTEGER NOT NULL,
            language TEXT NOT NULL,
            PRIMARY KEY (compact_path, localized_id, language)
        ) WITHOUT ROWID;
        """;

    internal string CompactPath => compactPath;

    internal void Attach(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"ATTACH DATABASE $path AS {Schema}";
        command.Parameters.AddWithValue("$path", appPath);
        command.ExecuteNonQuery();
    }

    internal void MigrateLegacy(SqliteConnection compact)
    {
        using var check = compact.CreateCommand();
        check.CommandText = $"SELECT 1 FROM main.sqlite_schema WHERE type='table' AND name='{Table}'";
        if (check.ExecuteScalar() is null) return;

        // Keep the Compact locked until the app copy is committed. If the process
        // stops before the drop, the next open can repeat the copy safely.
        using var source = Open(compactPath);
        using var sourceTransaction = source.BeginTransaction();
        check.Connection = source;
        check.Transaction = sourceTransaction;
        if (check.ExecuteScalar() is null) return;
        using var app = Open(appPath);
        using (var appTransaction = app.BeginTransaction())
        {
            using var read = source.CreateCommand();
            read.Transaction = sourceTransaction;
            read.CommandText = $"SELECT localized_id,language FROM main.{Table}";
            using var rows = read.ExecuteReader();
            using var copy = app.CreateCommand();
            copy.Transaction = appTransaction;
            copy.CommandText = $"INSERT OR IGNORE INTO main.{Table} VALUES ($path,$id,$language)";
            copy.Parameters.AddWithValue("$path", compactPath);
            var id = copy.Parameters.Add("$id", SqliteType.Integer);
            var language = copy.Parameters.Add("$language", SqliteType.Text);
            while (rows.Read())
            {
                id.Value = rows.GetInt64(0);
                language.Value = rows.GetString(1);
                copy.ExecuteNonQuery();
            }
            appTransaction.Commit();
        }

        check.CommandText = $"DROP TABLE main.{Table}";
        check.ExecuteNonQuery();
        sourceTransaction.Commit();
    }

    internal void ClearCompact()
    {
        using var app = Open(appPath);
        using var command = app.CreateCommand();
        command.CommandText = $"DELETE FROM main.{Table} WHERE compact_path=$path";
        command.Parameters.AddWithValue("$path", compactPath);
        command.ExecuteNonQuery();
    }

    private static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ConnectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
