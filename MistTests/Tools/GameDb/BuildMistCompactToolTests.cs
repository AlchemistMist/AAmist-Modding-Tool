// BuildMistCompactToolTests.cs - Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Pipeline;
using MistCore.Tools;
using MistCore.Tools.GameDb;
using MistModules.Contracts;
using MistTests.Helpers;

namespace MistTests.Tools.GameDb;

public class BuildMistCompactToolTests : IDisposable
{
    private readonly string _tempDir;

    public BuildMistCompactToolTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "MistTests_BuildTool_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); }
        catch { /* best-effort cleanup */ }
    }

    // ------------------------------------------------------------------
    // 1. Elements shape
    // ------------------------------------------------------------------

    [Fact]
    public void Elements_HasExpectedShapeAndDefaults()
    {
        var paths = new GameDbPaths(
            "source.db",
            @"C:\fake\sql_base",
            @"C:\fake\sql_update",
            @"C:\fake\mist_compact.sqlite3");

        var tool = new BuildMistCompactTool(
            paths, @"C:\fake\logs", new GameDatabase(TempDbPath()), new Router());

        Assert.Equal(5, tool.Elements.Count);

        var label = Assert.IsType<LabelElement>(tool.Elements[0]);
        Assert.Contains("sql_base", label.Text);

        var sqlBase = Assert.IsType<PathInput>(tool.Elements[1]);
        Assert.Equal("sql_base_dir", sqlBase.Id);
        Assert.Equal(PathKind.Folder, sqlBase.Kind);
        Assert.True(sqlBase.Required);
        Assert.Equal(paths.SqlBaseDir, sqlBase.Default);

        var sqlUpdate = Assert.IsType<PathInput>(tool.Elements[2]);
        Assert.Equal("sql_update_dir", sqlUpdate.Id);
        Assert.Equal(PathKind.Folder, sqlUpdate.Kind);
        Assert.False(sqlUpdate.Required);
        Assert.Equal(paths.SqlUpdateDir, sqlUpdate.Default);

        var outputDb = Assert.IsType<PathInput>(tool.Elements[3]);
        Assert.Equal("output_db", outputDb.Id);
        Assert.Equal(PathKind.SaveFile, outputDb.Kind);
        Assert.True(outputDb.Required);
        Assert.Equal(paths.MistCompactDb, outputDb.Default);

        var button = Assert.IsType<ButtonElement>(tool.Elements[4]);
        Assert.Equal("build", button.Id);
        Assert.Equal("Build", button.Text);
    }

    // ------------------------------------------------------------------
    // 2. ConfirmBeforeRun both branches
    // ------------------------------------------------------------------

    [Fact]
    public void ConfirmBeforeRun_OutputExists_ReturnsReplaceQuestion()
    {
        var outputDb = Path.Combine(_tempDir, "existing.sqlite3");
        File.WriteAllText(outputDb, "placeholder");

        var tool = CreateTool(outputDb);
        var values = new Dictionary<string, string> { ["output_db"] = outputDb };

        var question = tool.ConfirmBeforeRun("build", values);

        Assert.NotNull(question);
        Assert.Contains("Replace", question);
    }

    [Fact]
    public void ConfirmBeforeRun_OutputMissing_ReturnsNull()
    {
        var outputDb = Path.Combine(_tempDir, "nonexistent.sqlite3");
        var tool = CreateTool(outputDb);
        var values = new Dictionary<string, string> { ["output_db"] = outputDb };

        Assert.Null(tool.ConfirmBeforeRun("build", values));
    }

    // ------------------------------------------------------------------
    // 3. Happy path
    // ------------------------------------------------------------------

    [Fact]
    public async Task Build_HappyPath_CreatesDbAndNotifies()
    {
        var sqlBase = CreateSqlBaseDir("happy_base");
        var outputDb = Path.Combine(_tempDir, "happy_mist_compact.sqlite3");
        var logsDir = Path.Combine(_tempDir, "logs_happy");

        using var gameDb = new GameDatabase(outputDb);
        var router = new Router();
        int changedCount = 0;
        router.Handle<GameDbChanged>(_ => changedCount++);

        var paths = new GameDbPaths("unused", sqlBase, "", outputDb);
        var tool = new BuildMistCompactTool(paths, logsDir, gameDb, router);

        var values = new Dictionary<string, string>
        {
            ["sql_base_dir"] = sqlBase,
            ["sql_update_dir"] = "",
            ["output_db"] = outputDb,
        };

        var result = await tool.OnButtonAsync(
            "build", values, new SyncProgress<string>(_ => { }));

        Assert.True(result.Success, result.Message);
        Assert.True(File.Exists(outputDb), "Output db should exist on disk.");
        Assert.True(gameDb.IsOpen, "Game db should be reopened after build.");
        Assert.Equal(1, changedCount);

        // Disk log written.
        Assert.True(Directory.Exists(logsDir));
        var logFiles = Directory.GetFiles(logsDir, "build-mist-compact_*.log");
        Assert.Single(logFiles);

        // Log content has the expected markers.
        var logText = File.ReadAllText(logFiles[0]);
        Assert.Contains("Build mist_compact started", logText);
        Assert.Contains("Build complete", logText);
    }

    // ------------------------------------------------------------------
    // 4. THE lifecycle test - broken SQL
    // ------------------------------------------------------------------

    [Fact]
    public async Task Build_BrokenSql_FailsButReopensAndNotifies()
    {
        var outputDb = Path.Combine(_tempDir, "lifecycle_mist_compact.sqlite3");

        // Start with a valid db so gameDb can open.
        SeedValidDb(outputDb);
        using var gameDb = new GameDatabase(outputDb);
        gameDb.Open();
        Assert.True(gameDb.IsOpen, "Pre-condition: game db open before build.");

        // sql_base with a broken .sql file.
        var sqlBase = Path.Combine(_tempDir, "broken_sql_base");
        Directory.CreateDirectory(sqlBase);
        File.WriteAllText(
            Path.Combine(sqlBase, "broken.sql"),
            "THIS IS NOT VALID SQL;");

        var logsDir = Path.Combine(_tempDir, "logs_lifecycle");
        var router = new Router();
        int changedCount = 0;
        router.Handle<GameDbChanged>(_ => changedCount++);

        var paths = new GameDbPaths("unused", sqlBase, "", outputDb);
        var tool = new BuildMistCompactTool(paths, logsDir, gameDb, router);

        var values = new Dictionary<string, string>
        {
            ["sql_base_dir"] = sqlBase,
            ["sql_update_dir"] = "",
            ["output_db"] = outputDb,
        };

        var result = await tool.OnButtonAsync(
            "build", values, new SyncProgress<string>(_ => { }));

        // Build must fail with the original SQL error.
        Assert.False(result.Success);
        Assert.Contains("syntax error", result.Message, StringComparison.OrdinalIgnoreCase);

        // Guarded reopen: the build service created the file (ReadWriteCreate
        // mode) before attempting the broken SQL, so the file exists and
        // gameDb.Open() succeeds on the empty-but-valid SQLite file.
        Assert.True(gameDb.IsOpen,
            "Game db should reopen after failed build (file still valid).");

        // GameDbChanged always fires, even on failure.
        Assert.Equal(1, changedCount);
    }

    // ------------------------------------------------------------------
    // 5. Missing sql_base - fail, gameDb untouched
    // ------------------------------------------------------------------

    [Fact]
    public async Task Build_MissingSqlBase_FailsWithoutTouchingDb()
    {
        var outputDb = Path.Combine(_tempDir, "untouched_mist_compact.sqlite3");

        SeedValidDb(outputDb);
        using var gameDb = new GameDatabase(outputDb);
        gameDb.Open();
        Assert.True(gameDb.IsOpen, "Pre-condition: game db open.");

        var logsDir = Path.Combine(_tempDir, "logs_missing");
        var router = new Router();
        int changedCount = 0;
        router.Handle<GameDbChanged>(_ => changedCount++);

        var paths = new GameDbPaths("unused", "nonexistent", "", outputDb);
        var tool = new BuildMistCompactTool(paths, logsDir, gameDb, router);

        var values = new Dictionary<string, string>
        {
            ["sql_base_dir"] = Path.Combine(_tempDir, "no_such_dir"),
            ["sql_update_dir"] = "",
            ["output_db"] = outputDb,
        };

        var result = await tool.OnButtonAsync(
            "build", values, new SyncProgress<string>(_ => { }));

        Assert.False(result.Success);
        Assert.Contains("sql_base", result.Message, StringComparison.OrdinalIgnoreCase);

        // gameDb untouched - still open, never closed.
        Assert.True(gameDb.IsOpen);

        // No GameDbChanged because we returned before the lifecycle started.
        Assert.Equal(0, changedCount);
    }

    [Fact]
    public async Task Build_EmptySqlBase_FailsWithoutTouchingDb()
    {
        var outputDb = Path.Combine(_tempDir, "empty_base_mist_compact.sqlite3");

        SeedValidDb(outputDb);
        using var gameDb = new GameDatabase(outputDb);
        gameDb.Open();
        Assert.True(gameDb.IsOpen);

        var emptyBase = Path.Combine(_tempDir, "empty_sql_base");
        Directory.CreateDirectory(emptyBase);
        // No .sql files, just the directory.

        var logsDir = Path.Combine(_tempDir, "logs_empty_base");
        var router = new Router();
        int changedCount = 0;
        router.Handle<GameDbChanged>(_ => changedCount++);

        var paths = new GameDbPaths("unused", emptyBase, "", outputDb);
        var tool = new BuildMistCompactTool(paths, logsDir, gameDb, router);

        var values = new Dictionary<string, string>
        {
            ["sql_base_dir"] = emptyBase,
            ["sql_update_dir"] = "",
            ["output_db"] = outputDb,
        };

        var result = await tool.OnButtonAsync(
            "build", values, new SyncProgress<string>(_ => { }));

        Assert.False(result.Success);
        Assert.Contains("no .sql files", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(gameDb.IsOpen);
        Assert.Equal(0, changedCount);
    }

    // ------------------------------------------------------------------
    // 6. Unknown button
    // ------------------------------------------------------------------

    [Fact]
    public async Task UnknownButton_Fails()
    {
        var tool = CreateTool(Path.Combine(_tempDir, "unused.db"));
        var values = new Dictionary<string, string>();

        var result = await tool.OnButtonAsync(
            "nonexistent", values, new SyncProgress<string>(_ => { }));

        Assert.False(result.Success);
        Assert.Contains("Unknown button", result.Message);
    }

    // ------------------------------------------------------------------
    // Test data helpers
    // ------------------------------------------------------------------

    private string TempDbPath() =>
        Path.Combine(_tempDir, $"db_{Guid.NewGuid():N}.sqlite3");

    private BuildMistCompactTool CreateTool(string outputDbPath)
    {
        var paths = new GameDbPaths("unused", "unused", "unused", outputDbPath);
        var logsDir = Path.Combine(_tempDir, "logs");
        return new BuildMistCompactTool(
            paths, logsDir, new GameDatabase(TempDbPath()), new Router());
    }

    /// <summary>
    /// Creates a valid SQLite db with a single table so
    /// <see cref="GameDatabase.Open"/> succeeds on it.
    /// </summary>
    private void SeedValidDb(string path)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };
        using var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "CREATE TABLE _seed (id INTEGER PRIMARY KEY);";
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Creates a sql_base directory with 2 hand-crafted .sql files,
    /// following the same pattern as GameDbBuildServiceTests.
    /// </summary>
    private string CreateSqlBaseDir(string name)
    {
        var dir = Path.Combine(_tempDir, name);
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
                (2, 'Healing Potion', 1);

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
}
