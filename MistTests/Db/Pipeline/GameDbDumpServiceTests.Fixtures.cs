// Author: AAmistAI

using Microsoft.Data.Sqlite;

namespace MistTests.Db.Pipeline;

public partial class GameDbDumpServiceTests
{
    // ------------------------------------------------------------------
    // Test DB builders
    // ------------------------------------------------------------------

    private string CreateTestDb()
    {
        string dbPath = Path.Combine(_tempDir, $"test_{Guid.NewGuid():N}.sqlite3");
        using var conn = CreateDb(dbPath);

        ExecuteSql(conn, """
            CREATE TABLE items (
                id    INTEGER PRIMARY KEY,
                name  TEXT NOT NULL,
                level INTEGER NOT NULL DEFAULT 0
            );
            INSERT INTO items (id, name, level) VALUES
                (1,  'Iron Sword',     5),
                (2,  'Healing Potion', 1),
                (3,  'Leather Armor',  8),
                (11, 'Steel Sword',    15),
                (20, 'Dragon Shield',  50);

            CREATE TABLE quests (
                id   INTEGER PRIMARY KEY,
                name TEXT NOT NULL
            );
            INSERT INTO quests (id, name) VALUES
                (100, 'Tutorial Quest'),
                (200, 'Dragon Slayer');

            CREATE TABLE tags (
                tag_name  TEXT NOT NULL,
                tag_value TEXT
            );
            INSERT INTO tags (tag_name, tag_value) VALUES
                ('version', '10.2'),
                ('region', 'CN'),
                ('build', '2024');
            """);

        return dbPath;
    }

    private string CreateDbWithEmptyTable()
    {
        string dbPath = Path.Combine(_tempDir, $"empty_{Guid.NewGuid():N}.sqlite3");
        using var conn = CreateDb(dbPath);

        ExecuteSql(conn, """
            CREATE TABLE empty_table (
                id   INTEGER PRIMARY KEY,
                name TEXT
            );
            """);

        return dbPath;
    }

    private string CreateDbWithNulls()
    {
        string dbPath = Path.Combine(_tempDir, $"nulls_{Guid.NewGuid():N}.sqlite3");
        using var conn = CreateDb(dbPath);

        ExecuteSql(conn, """
            CREATE TABLE nullable_test (
                id          INTEGER PRIMARY KEY,
                description TEXT
            );
            INSERT INTO nullable_test (id, description) VALUES (1, NULL);
            INSERT INTO nullable_test (id, description) VALUES (2, 'has value');
            """);

        return dbPath;
    }

    private string CreateDbWithQuotes()
    {
        string dbPath = Path.Combine(_tempDir, $"quotes_{Guid.NewGuid():N}.sqlite3");
        using var conn = CreateDb(dbPath);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE quote_test (
                id   INTEGER PRIMARY KEY,
                name TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();

        // Use parameter to safely insert the quote.
        using var ins = conn.CreateCommand();
        ins.CommandText = "INSERT INTO quote_test (id, name) VALUES (1, @name)";
        ins.Parameters.AddWithValue("@name", "it's a test");
        ins.ExecuteNonQuery();

        return dbPath;
    }

    private string CreateDbWithNulByte()
    {
        string dbPath = Path.Combine(_tempDir, $"nul_{Guid.NewGuid():N}.sqlite3");
        using var conn = CreateDb(dbPath);

        ExecuteSql(conn, """
            CREATE TABLE nul_test (
                id   INTEGER PRIMARY KEY,
                data TEXT NOT NULL
            );
            """);

        // Insert a text value containing an embedded NUL byte via parameter.
        using var ins = conn.CreateCommand();
        ins.CommandText = "INSERT INTO nul_test (id, data) VALUES (1, @data)";
        ins.Parameters.AddWithValue("@data", "before\0after");
        ins.ExecuteNonQuery();

        // Also insert a clean row to confirm only the NUL row warns.
        using var ins2 = conn.CreateCommand();
        ins2.CommandText = "INSERT INTO nul_test (id, data) VALUES (2, @data)";
        ins2.Parameters.AddWithValue("@data", "clean text");
        ins2.ExecuteNonQuery();

        return dbPath;
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>
    /// Minimal rebuild: reads all .sql files from a directory and executes
    /// them against a fresh database. Stands in for GameDbBuildService to
    /// keep dump tests self-contained (build service ported in T-004).
    /// </summary>
    private static void RebuildFromSqlFiles(string sqlDir, string dbPath)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };
        using var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();

        foreach (var file in Directory.GetFiles(sqlDir, "*.sql").OrderBy(f => f))
        {
            string sql = File.ReadAllText(file);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }

    private static SqliteConnection CreateDb(string path)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };
        var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();
        return conn;
    }

    private static SqliteConnection OpenReadOnly(string path)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };
        var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();
        return conn;
    }

    private static void ExecuteSql(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void AssertTableRowCount(string dbPath, string table, int expected)
    {
        using var conn = OpenReadOnly(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM [{table}]";
        long count = (long)cmd.ExecuteScalar()!;
        Assert.Equal(expected, count);
    }
}
