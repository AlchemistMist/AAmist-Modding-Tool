// Author: AAmistAI

using Microsoft.Data.Sqlite;
using MistCore.Db.Game.Pipeline;
using MistTests.Helpers;

namespace MistTests.Db.Pipeline;

public class GameDbDumpServiceTests : IDisposable
{
    private readonly string _tempDir;

    public GameDbDumpServiceTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "MistTests_Dump_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); }
        catch { }
    }

    // ------------------------------------------------------------------
    // Dump produces per-table SQL files
    // ------------------------------------------------------------------

    [Fact]
    public void Dump_CreatesOneFilePerTable()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        var result = svc.Dump(dbPath, outDir);

        Assert.Equal(3, result.TableCount);
        Assert.True(File.Exists(Path.Combine(outDir, "items.sql")));
        Assert.True(File.Exists(Path.Combine(outDir, "quests.sql")));
        Assert.True(File.Exists(Path.Combine(outDir, "tags.sql")));
    }

    [Fact]
    public void Dump_TotalRowsMatchesSource()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        var result = svc.Dump(dbPath, outDir);

        // 5 items + 2 quests + 3 tags = 10
        Assert.Equal(10, result.TotalRows);
    }

    [Fact]
    public void Dump_SqlFileContainsCreateTable()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        svc.Dump(dbPath, outDir);

        string sql = File.ReadAllText(Path.Combine(outDir, "items.sql"));
        Assert.Contains("CREATE TABLE", sql);
        Assert.Contains("[id]", sql);
        Assert.Contains("[name]", sql);
    }

    [Fact]
    public void Dump_SqlFileContainsInsertStatements()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        svc.Dump(dbPath, outDir);

        string sql = File.ReadAllText(Path.Combine(outDir, "items.sql"));
        Assert.Contains("INSERT INTO [items]", sql);
        Assert.Contains("BEGIN TRANSACTION", sql);
        Assert.Contains("COMMIT", sql);
    }

    [Fact]
    public void Dump_RowsOrderedByPkNumerically()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        svc.Dump(dbPath, outDir);

        string sql = File.ReadAllText(Path.Combine(outDir, "items.sql"));

        // Rows should appear in order: 1, 2, 3, 11, 20
        int pos1 = sql.IndexOf("(1, ");
        int pos2 = sql.IndexOf("(2, ");
        int pos3 = sql.IndexOf("(3, ");
        int pos11 = sql.IndexOf("(11, ");
        int pos20 = sql.IndexOf("(20, ");

        Assert.True(pos1 < pos2, "id 1 should come before id 2");
        Assert.True(pos2 < pos3, "id 2 should come before id 3");
        Assert.True(pos3 < pos11, "id 3 should come before id 11");
        Assert.True(pos11 < pos20, "id 11 should come before id 20");
    }

    [Fact]
    public void Dump_EmptyTableProducesNoInserts()
    {
        string dbPath = CreateDbWithEmptyTable();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        var result = svc.Dump(dbPath, outDir);

        string sql = File.ReadAllText(Path.Combine(outDir, "empty_table.sql"));
        Assert.Contains("CREATE TABLE", sql);
        Assert.DoesNotContain("INSERT", sql);
        Assert.Equal(0, result.TotalRows);
    }

    [Fact]
    public void Dump_NullValuesFormattedAsNull()
    {
        string dbPath = CreateDbWithNulls();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        svc.Dump(dbPath, outDir);

        string sql = File.ReadAllText(Path.Combine(outDir, "nullable_test.sql"));
        Assert.Contains("NULL", sql);
    }

    [Fact]
    public void Dump_SingleQuotesEscaped()
    {
        string dbPath = CreateDbWithQuotes();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        svc.Dump(dbPath, outDir);

        string sql = File.ReadAllText(Path.Combine(outDir, "quote_test.sql"));
        // Value "it's" should be escaped as "it''s"
        Assert.Contains("it''s", sql);
    }

    [Fact]
    public void Dump_NoPkTableDumpsSuccessfully()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        svc.Dump(dbPath, outDir);

        // tags table has no PK, should still dump.
        string sql = File.ReadAllText(Path.Combine(outDir, "tags.sql"));
        Assert.Contains("INSERT INTO [tags]", sql);
    }

    [Fact]
    public void Dump_ReportsProgress()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");
        var reports = new List<GameDbDumpService.DumpProgress>();

        var svc = new GameDbDumpService();
        // Progress<T> posts callbacks asynchronously (thread pool), which made
        // this test flaky in its v1 form. SyncProgress invokes inline instead.
        svc.Dump(dbPath, outDir, new SyncProgress<GameDbDumpService.DumpProgress>(reports.Add));

        // At least one report per table.
        Assert.True(reports.Count >= 3);
        Assert.Equal(3, reports[^1].Total);
    }

    [Fact]
    public void Dump_ThrowsOnMissingSource()
    {
        var svc = new GameDbDumpService();
        Assert.Throws<FileNotFoundException>(
            () => svc.Dump("nonexistent.sqlite3", _tempDir));
    }

    [Fact]
    public void Dump_CreatesOutputDirIfMissing()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "nested", "sql_base");

        var svc = new GameDbDumpService();
        svc.Dump(dbPath, outDir);

        Assert.True(Directory.Exists(outDir));
    }

    // ------------------------------------------------------------------
    // NUL byte warning (D-09)
    // ------------------------------------------------------------------

    [Fact]
    public void Dump_NulByteInText_RecordsWarning()
    {
        string dbPath = CreateDbWithNulByte();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        var result = svc.Dump(dbPath, outDir);

        // Exactly one warning for the one NUL-containing cell.
        Assert.Single(result.Warnings);
        var w = result.Warnings[0];
        Assert.Equal("nul_test", w.Table);
        Assert.Equal("data", w.Column);
        Assert.Equal("1", w.RowPk);

        // Dump still completes with correct row count.
        Assert.Equal(2, result.TotalRows);

        // The dumped file still contains the row (lossy escape).
        string sql = File.ReadAllText(Path.Combine(outDir, "nul_test.sql"));
        Assert.Contains("INSERT INTO [nul_test]", sql);
        Assert.Contains("\\0", sql);
    }

    [Fact]
    public void Dump_NoNulBytes_WarningsEmpty()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");

        var svc = new GameDbDumpService();
        var result = svc.Dump(dbPath, outDir);

        Assert.Empty(result.Warnings);
    }

    // ------------------------------------------------------------------
    // Round-trip: dump then rebuild
    // ------------------------------------------------------------------
    // Round-trip tests rebuild from dumped SQL files using a local helper
    // instead of GameDbBuildService (ported separately in T-004). This
    // keeps the dump test suite self-contained.

    [Fact]
    public void RoundTrip_DumpAndRebuild_ProducesSameData()
    {
        string sourceDb = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");
        string rebuiltDb = Path.Combine(_tempDir, "rebuilt.sqlite3");

        var dumpSvc = new GameDbDumpService();
        dumpSvc.Dump(sourceDb, outDir);

        RebuildFromSqlFiles(outDir, rebuiltDb);

        // Verify row counts match.
        AssertTableRowCount(rebuiltDb, "items", 5);
        AssertTableRowCount(rebuiltDb, "quests", 2);
        AssertTableRowCount(rebuiltDb, "tags", 3);
    }

    [Fact]
    public void RoundTrip_DumpAndRebuild_PreservesValues()
    {
        string sourceDb = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base");
        string rebuiltDb = Path.Combine(_tempDir, "rebuilt_values.sqlite3");

        var dumpSvc = new GameDbDumpService();
        dumpSvc.Dump(sourceDb, outDir);

        RebuildFromSqlFiles(outDir, rebuiltDb);

        // Verify specific values survived the round trip.
        using var conn = OpenReadOnly(rebuiltDb);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name, level FROM items WHERE id = 1";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal("Iron Sword", reader.GetString(0));
        Assert.Equal(5, reader.GetInt64(1));
    }

    [Fact]
    public void RoundTrip_NullValuesPreserved()
    {
        string sourceDb = CreateDbWithNulls();
        string outDir = Path.Combine(_tempDir, "sql_base");
        string rebuiltDb = Path.Combine(_tempDir, "rebuilt_nulls.sqlite3");

        var dumpSvc = new GameDbDumpService();
        dumpSvc.Dump(sourceDb, outDir);

        RebuildFromSqlFiles(outDir, rebuiltDb);

        using var conn = OpenReadOnly(rebuiltDb);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT description FROM nullable_test WHERE id = 1";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.True(reader.IsDBNull(0));
    }

    [Fact]
    public void RoundTrip_QuotedStringsPreserved()
    {
        string sourceDb = CreateDbWithQuotes();
        string outDir = Path.Combine(_tempDir, "sql_base");
        string rebuiltDb = Path.Combine(_tempDir, "rebuilt_quotes.sqlite3");

        var dumpSvc = new GameDbDumpService();
        dumpSvc.Dump(sourceDb, outDir);

        RebuildFromSqlFiles(outDir, rebuiltDb);

        using var conn = OpenReadOnly(rebuiltDb);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM quote_test WHERE id = 1";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal("it's a test", reader.GetString(0));
    }

    // ------------------------------------------------------------------
    // FormatSqlValue / EscapeSqlString
    // ------------------------------------------------------------------

    [Fact]
    public void EscapeSqlString_NoSpecialChars_ReturnsUnchanged()
    {
        Assert.Equal("hello world", GameDbDumpService.EscapeSqlString("hello world"));
    }

    [Fact]
    public void EscapeSqlString_SingleQuote_Doubled()
    {
        Assert.Equal("it''s", GameDbDumpService.EscapeSqlString("it's"));
    }

    [Fact]
    public void EscapeSqlString_MultipleQuotes_AllDoubled()
    {
        Assert.Equal("''it''s a ''test''",
            GameDbDumpService.EscapeSqlString("'it's a 'test'"));
    }

    // ------------------------------------------------------------------
    // Integration test against real game DB
    // ------------------------------------------------------------------

    // Resolved via repo root so the test works from any clone location.
    // Skips when game\db\compact.sqlite3 is absent (CI, fresh clones).
    private static readonly string RealGameDbPath = Path.Combine(
        Helpers.ProjectTestHelper.RepoRoot, "game", "db", "compact.sqlite3");

    [SkippableFact]
    public void Integration_RealGameDb_DumpsAllTables()
    {
        Skip.IfNot(File.Exists(RealGameDbPath),
            "Real game DB not found, skipping integration test.");

        string outDir = Path.Combine(_tempDir, "sql_base_real");

        var svc = new GameDbDumpService();
        var result = svc.Dump(RealGameDbPath, outDir);

        Assert.True(result.TableCount > 1000,
            $"Expected 1000+ tables, got {result.TableCount}");
        Assert.True(result.TotalRows > 100_000,
            $"Expected 100k+ rows, got {result.TotalRows}");
    }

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
