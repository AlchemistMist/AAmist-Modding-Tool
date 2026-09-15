// GameDbBuildServiceTests.cs - Author: AAmistAI
// Ported from v1 MistTests\Data\GameDbBuildServiceTests.cs.
// BuildTables tests removed per D-10 (partial rebuild unsound).
// Integration tests use Xunit.SkippableFact to skip when game data is absent.
using Microsoft.Data.Sqlite;
using MistCore.Db.Game.Pipeline;
using MistTests.Helpers;

namespace MistTests.Db.Pipeline;

public class GameDbBuildServiceTests : IDisposable
{
    private readonly string _tempDir;

    public GameDbBuildServiceTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "MistTests_Build_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); }
        catch { }
    }

    // ------------------------------------------------------------------
    // Build from sql_base
    // ------------------------------------------------------------------

    [Fact]
    public void Build_CreatesDbFromSqlFiles()
    {
        string sqlBase = CreateSqlBaseDir();
        string dbPath = Path.Combine(_tempDir, "built.sqlite3");

        var svc = new GameDbBuildService();
        var result = svc.Build(sqlBase, dbPath);

        Assert.True(File.Exists(dbPath));
        Assert.Equal(2, result.BaseFilesApplied);
        Assert.Equal(0, result.PatchesApplied);
    }

    [Fact]
    public void Build_DatabaseContainsExpectedTables()
    {
        string sqlBase = CreateSqlBaseDir();
        string dbPath = Path.Combine(_tempDir, "tables.sqlite3");

        var svc = new GameDbBuildService();
        svc.Build(sqlBase, dbPath);

        var tables = GetTableNames(dbPath);
        Assert.Contains("items", tables);
        Assert.Contains("quests", tables);
    }

    [Fact]
    public void Build_DatabaseContainsExpectedRows()
    {
        string sqlBase = CreateSqlBaseDir();
        string dbPath = Path.Combine(_tempDir, "rows.sqlite3");

        var svc = new GameDbBuildService();
        svc.Build(sqlBase, dbPath);

        AssertRowCount(dbPath, "items", 3);
        AssertRowCount(dbPath, "quests", 1);
    }

    [Fact]
    public void Build_OverwritesExistingDb()
    {
        string sqlBase = CreateSqlBaseDir();
        string dbPath = Path.Combine(_tempDir, "overwrite.sqlite3");

        // Create a DB with different data.
        using (var conn = CreateDb(dbPath))
        {
            ExecuteSql(conn, "CREATE TABLE old_table (id INTEGER PRIMARY KEY);");
        }

        var svc = new GameDbBuildService();
        svc.Build(sqlBase, dbPath);

        var tables = GetTableNames(dbPath);
        Assert.DoesNotContain("old_table", tables);
        Assert.Contains("items", tables);
    }

    [Fact]
    public void Build_ThrowsOnMissingSqlBaseDir()
    {
        var svc = new GameDbBuildService();
        Assert.Throws<DirectoryNotFoundException>(
            () => svc.Build("nonexistent_dir", Path.Combine(_tempDir, "out.db")));
    }

    [Fact]
    public void Build_ReportsProgress()
    {
        string sqlBase = CreateSqlBaseDir();
        string dbPath = Path.Combine(_tempDir, "progress.sqlite3");
        var reports = new List<GameDbBuildService.BuildProgress>();

        var svc = new GameDbBuildService();
        svc.Build(sqlBase, dbPath, progress:
            new Progress<GameDbBuildService.BuildProgress>(r => reports.Add(r)));

        // Progress<T> posts to SynchronizationContext, which in a test runner
        // may be null (ThreadPool). Give it a moment, but the callback list
        // should have at least 2 entries (one per base file).
        Assert.True(reports.Count >= 2);
    }

    // ------------------------------------------------------------------
    // Build with patches
    // ------------------------------------------------------------------

    [Fact]
    public void Build_AppliesPatchesInSequenceOrder()
    {
        string sqlBase = CreateSqlBaseDir();
        string patchDir = CreatePatchDir();
        string dbPath = Path.Combine(_tempDir, "patched.sqlite3");

        var svc = new GameDbBuildService();
        var result = svc.Build(sqlBase, dbPath, patchDir);

        Assert.Equal(2, result.PatchesApplied);

        // Patch 000000 updates Iron Sword level to 10.
        // Patch 000001 inserts a new item.
        using var conn = OpenReadOnly(dbPath);

        using var cmd1 = conn.CreateCommand();
        cmd1.CommandText = "SELECT level FROM items WHERE id = 1";
        Assert.Equal(10L, (long)cmd1.ExecuteScalar()!);

        using var cmd2 = conn.CreateCommand();
        cmd2.CommandText = "SELECT name FROM items WHERE id = 99";
        Assert.Equal("Patched Item", (string)cmd2.ExecuteScalar()!);
    }

    [Fact]
    public void Build_PatchesAppliedAfterBase()
    {
        string sqlBase = CreateSqlBaseDir();
        string patchDir = CreatePatchDir();
        string dbPath = Path.Combine(_tempDir, "order.sqlite3");

        var svc = new GameDbBuildService();
        svc.Build(sqlBase, dbPath, patchDir);

        // Patch 000000 references items table created by base.
        // If patches ran before base, they'd fail.
        AssertRowCount(dbPath, "items", 4); // 3 base + 1 from patch 000001
    }

    [Fact]
    public void Build_NoPatchDir_SkipsPatches()
    {
        string sqlBase = CreateSqlBaseDir();
        string dbPath = Path.Combine(_tempDir, "nopatches.sqlite3");

        var svc = new GameDbBuildService();
        var result = svc.Build(sqlBase, dbPath, sqlUpdateDir: null);

        Assert.Equal(0, result.PatchesApplied);
        AssertRowCount(dbPath, "items", 3);
    }

    [Fact]
    public void Build_EmptyPatchDir_SkipsPatches()
    {
        string sqlBase = CreateSqlBaseDir();
        string emptyPatchDir = Path.Combine(_tempDir, "empty_patches");
        Directory.CreateDirectory(emptyPatchDir);
        string dbPath = Path.Combine(_tempDir, "emptypatches.sqlite3");

        var svc = new GameDbBuildService();
        var result = svc.Build(sqlBase, dbPath, emptyPatchDir);

        Assert.Equal(0, result.PatchesApplied);
    }

    // ------------------------------------------------------------------
    // GetOrderedPatches
    // ------------------------------------------------------------------

    [Fact]
    public void GetOrderedPatches_SortsBySequenceNumber()
    {
        string dir = Path.Combine(_tempDir, "patch_order");
        Directory.CreateDirectory(dir);

        // Create files out of order.
        File.WriteAllText(Path.Combine(dir, "000002_third_20260915.sql"), "");
        File.WriteAllText(Path.Combine(dir, "000000_first_20260913.sql"), "");
        File.WriteAllText(Path.Combine(dir, "000001_second_20260914.sql"), "");

        var result = GameDbBuildService.GetOrderedPatches(dir);

        Assert.Equal(3, result.Length);
        Assert.Contains("000000_first", Path.GetFileName(result[0]));
        Assert.Contains("000001_second", Path.GetFileName(result[1]));
        Assert.Contains("000002_third", Path.GetFileName(result[2]));
    }

    [Fact]
    public void ExtractSequenceNumber_ValidFormat_ReturnsNumber()
    {
        Assert.Equal(0, GameDbBuildService.ExtractSequenceNumber("000000_test_20260915.sql"));
        Assert.Equal(42, GameDbBuildService.ExtractSequenceNumber("000042_fix_20260915.sql"));
        Assert.Equal(999999, GameDbBuildService.ExtractSequenceNumber("999999_max_20260915.sql"));
    }

    [Fact]
    public void ExtractSequenceNumber_InvalidFormat_ReturnsMaxValue()
    {
        Assert.Equal(int.MaxValue, GameDbBuildService.ExtractSequenceNumber("no_number.sql"));
        Assert.Equal(int.MaxValue, GameDbBuildService.ExtractSequenceNumber("abc_test.sql"));
    }

    // ------------------------------------------------------------------
    // Integration: hand-crafted sql_base round-trip
    // Uses SkippableFact so CI stays green when game data is absent.
    // ------------------------------------------------------------------

    [SkippableFact]
    public void Build_HandCraftedSqlBase_RoundTrips()
    {
        // Build from a tiny hand-crafted sql_base with 2 .sql files,
        // then verify the output db contains the expected tables and rows.
        string sqlBase = Path.Combine(_tempDir, "integration_sql_base");
        Directory.CreateDirectory(sqlBase);

        File.WriteAllText(Path.Combine(sqlBase, "ai_files.sql"),
            """
            CREATE TABLE [ai_files] (
                [id] INTEGER PRIMARY KEY,
                [name] TEXT NOT NULL
            );

            BEGIN TRANSACTION;

            INSERT INTO [ai_files] ([id], [name]) VALUES
                (1, 'combat_basic'),
                (2, 'patrol_town');

            COMMIT;
            """);

        File.WriteAllText(Path.Combine(sqlBase, "characters.sql"),
            """
            CREATE TABLE [characters] (
                [id] INTEGER PRIMARY KEY,
                [name] TEXT NOT NULL,
                [level] INTEGER NOT NULL DEFAULT 1
            );

            BEGIN TRANSACTION;

            INSERT INTO [characters] ([id], [name], [level]) VALUES
                (100, 'TestNpc', 55);

            COMMIT;
            """);

        string patchDir = Path.Combine(_tempDir, "integration_sql_update");
        Directory.CreateDirectory(patchDir);

        File.WriteAllText(
            Path.Combine(patchDir, "000000_ai_fix_20260915_0900.sql"),
            "UPDATE [ai_files] SET [name] = 'combat_advanced' WHERE [id] = 1;");

        string dbPath = Path.Combine(_tempDir, "integration_built.sqlite3");

        var svc = new GameDbBuildService();
        var result = svc.Build(sqlBase, dbPath, patchDir);

        Assert.Equal(2, result.BaseFilesApplied);
        Assert.Equal(1, result.PatchesApplied);

        using var conn = OpenReadOnly(dbPath);

        // Verify tables exist.
        var tables = GetTableNames(dbPath);
        Assert.Contains("ai_files", tables);
        Assert.Contains("characters", tables);

        // Verify patch applied.
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT [name] FROM [ai_files] WHERE [id] = 1";
        Assert.Equal("combat_advanced", (string)cmd.ExecuteScalar()!);

        // Verify base data intact.
        AssertRowCount(dbPath, "characters", 1);
    }

    // ------------------------------------------------------------------
    // Integration: real client db sanity check
    // Skips when game\db\compact.sqlite3 is absent (CI, fresh clones).
    // Full round-trip (dump + build) lands in T-007 once both services are merged.
    // ------------------------------------------------------------------

    [SkippableFact]
    public void RealClientDb_OpensReadOnly_HasManyTables()
    {
        string clientDbPath = Path.Combine(
            ProjectTestHelper.RepoRoot, "game", "db", "compact.sqlite3");

        Skip.IfNot(File.Exists(clientDbPath),
            "Real client db not present at: " + clientDbPath);

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = clientDbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };

        using var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*) FROM sqlite_master
            WHERE type = 'table' AND name NOT LIKE 'sqlite_%';
            """;
        long tableCount = (long)cmd.ExecuteScalar()!;

        // compact.sqlite3 has 1000+ tables. If this ever drops below 1000
        // something is wrong with the path or the file.
        Assert.True(tableCount > 1000,
            $"Expected >1000 tables in client db, found {tableCount}");
    }

    // ------------------------------------------------------------------
    // Test data builders
    // ------------------------------------------------------------------

    private string CreateSqlBaseDir()
    {
        string dir = Path.Combine(_tempDir, $"sql_base_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);

        File.WriteAllText(Path.Combine(dir, "items.sql"), """
            CREATE TABLE items (
                id    INTEGER PRIMARY KEY,
                name  TEXT NOT NULL,
                level INTEGER NOT NULL DEFAULT 0
            );

            BEGIN TRANSACTION;

            INSERT INTO [items] ([id], [name], [level]) VALUES
                (1, 'Iron Sword', 5),
                (2, 'Healing Potion', 1),
                (3, 'Leather Armor', 8);

            COMMIT;
            """);

        File.WriteAllText(Path.Combine(dir, "quests.sql"), """
            CREATE TABLE quests (
                id   INTEGER PRIMARY KEY,
                name TEXT NOT NULL
            );

            BEGIN TRANSACTION;

            INSERT INTO [quests] ([id], [name]) VALUES
                (100, 'Tutorial Quest');

            COMMIT;
            """);

        return dir;
    }

    private string CreatePatchDir()
    {
        string dir = Path.Combine(_tempDir, "sql_update");
        Directory.CreateDirectory(dir);

        File.WriteAllText(
            Path.Combine(dir, "000000_level_fix_20260915_0900.sql"),
            "UPDATE items SET level = 10 WHERE id = 1;");

        File.WriteAllText(
            Path.Combine(dir, "000001_new_item_20260915_1100.sql"),
            "INSERT INTO items (id, name, level) VALUES (99, 'Patched Item', 30);");

        return dir;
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

    private static void AssertRowCount(string dbPath, string table, int expected)
    {
        using var conn = OpenReadOnly(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM [{table}]";
        long count = (long)cmd.ExecuteScalar()!;
        Assert.Equal(expected, count);
    }

    private static List<string> GetTableNames(string dbPath)
    {
        using var conn = OpenReadOnly(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT name FROM sqlite_master
            WHERE type = 'table' AND name NOT LIKE 'sqlite_%'
            ORDER BY name;
            """;
        var names = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            names.Add(reader.GetString(0));
        return names;
    }
}
