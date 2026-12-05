// Author: AAmistAI

using System.Globalization;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Tools;
using MistCore.Tools.GameDb;
using MistTests.Helpers;

namespace MistTests.Tools.GameDb;

public class DumpSqlBaseToolTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _logsDir;
    private readonly GameDbPaths _paths;

    public DumpSqlBaseToolTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "MistTests_DumpTool_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        _logsDir = Path.Combine(_tempDir, "logs");

        // Paths point into temp so tests stay isolated.
        _paths = new GameDbPaths(
            SourceClientDb: Path.Combine(_tempDir, "compact.sqlite3"),
            SqlBaseDir: Path.Combine(_tempDir, "sql_base"),
            SqlUpdateDir: Path.Combine(_tempDir, "sql_update"),
            MistCompactDb: Path.Combine(_tempDir, "mist_compact.sqlite3"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); }
        catch { }
    }

    // ------------------------------------------------------------------
    // 1. Elements shape
    // ------------------------------------------------------------------

    [Fact]
    public void Elements_HasExpectedShape()
    {
        var tool = CreateTool();

        Assert.Equal("Game DB/Dump sql_base", tool.MenuPath);

        var elements = tool.Elements;

        // LabelElement first
        Assert.IsType<LabelElement>(elements[0]);

        // Two PathInputs
        var sourceInput = Assert.IsType<PathInput>(elements[1]);
        Assert.Equal("source_db", sourceInput.Id);
        Assert.Equal(PathKind.File, sourceInput.Kind);
        Assert.True(sourceInput.Required);
        Assert.Equal(_paths.SourceClientDb, sourceInput.Default);

        var outputInput = Assert.IsType<PathInput>(elements[2]);
        Assert.Equal("sql_base_dir", outputInput.Id);
        Assert.Equal(PathKind.Folder, outputInput.Kind);
        Assert.True(outputInput.Required);
        Assert.Equal(_paths.SqlBaseDir, outputInput.Default);

        // ButtonElement
        var button = Assert.IsType<ButtonElement>(elements[3]);
        Assert.Equal("dump", button.Id);
    }

    // ------------------------------------------------------------------
    // 2. ConfirmBeforeRun
    // ------------------------------------------------------------------

    [Fact]
    public void ConfirmBeforeRun_OutputDirMissing_ReturnsNull()
    {
        var tool = CreateTool();
        var values = MakeValues(
            Path.Combine(_tempDir, "source.sqlite3"),
            Path.Combine(_tempDir, "nonexistent_dir"));

        Assert.Null(tool.ConfirmBeforeRun("dump", values));
    }

    [Fact]
    public void ConfirmBeforeRun_OutputDirEmpty_ReturnsNull()
    {
        string outDir = Path.Combine(_tempDir, "empty_out");
        Directory.CreateDirectory(outDir);

        var tool = CreateTool();
        var values = MakeValues(
            Path.Combine(_tempDir, "source.sqlite3"),
            outDir);

        Assert.Null(tool.ConfirmBeforeRun("dump", values));
    }

    [Fact]
    public void ConfirmBeforeRun_OutputDirHasSqlFiles_ReturnsMessage()
    {
        string outDir = Path.Combine(_tempDir, "sql_out");
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "items.sql"), "-- test");
        File.WriteAllText(Path.Combine(outDir, "quests.sql"), "-- test");

        var tool = CreateTool();
        var values = MakeValues(
            Path.Combine(_tempDir, "source.sqlite3"),
            outDir);

        string? msg = tool.ConfirmBeforeRun("dump", values);
        Assert.NotNull(msg);
        Assert.Contains("2", msg);
        Assert.Contains("file(s)", msg);
    }

    [Fact]
    public void ConfirmBeforeRun_UnknownButton_ReturnsNull()
    {
        var tool = CreateTool();
        var values = MakeValues("a", "b");

        Assert.Null(tool.ConfirmBeforeRun("unknown", values));
    }

    // ------------------------------------------------------------------
    // 3. Happy path
    // ------------------------------------------------------------------

    [Fact]
    public async Task OnButtonAsync_HappyPath_DumpsAndLogs()
    {
        string dbPath = CreateTestDb();
        string outDir = Path.Combine(_tempDir, "sql_base_out");

        var progressLines = new List<string>();
        var progress = new SyncProgress<string>(progressLines.Add);

        var tool = CreateTool();
        var values = MakeValues(dbPath, outDir);

        var result = await tool.OnButtonAsync("dump", values, progress);

        // Success
        Assert.True(result.Success, result.Message);

        // .sql files created
        var sqlFiles = Directory.GetFiles(outDir, "*.sql");
        Assert.True(sqlFiles.Length >= 1, "Expected at least one .sql file");

        // Progress lines received
        Assert.True(progressLines.Count >= 1, "Expected at least one progress line");

        // Disk log exists
        Directory.CreateDirectory(_logsDir); // may already exist from tool
        var logFiles = Directory.GetFiles(_logsDir, "dump-sql-base_*.log");
        Assert.Single(logFiles);
    }

    [Theory]
    [InlineData("fr", "Exporter", "Export d\u00e9marr\u00e9")]
    [InlineData("de", "Exportieren", "Export gestartet")]
    public async Task OnButtonAsync_UsesAppLanguageInDialogButKeepsDiskLogAndDumpStable(
        string language, string buttonLabel, string progressLabel)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var tool = CreateTool();
            Assert.Equal("Game DB/Dump sql_base", tool.MenuPath);
            Assert.Equal(buttonLabel, Assert.Single(tool.Elements.OfType<ButtonElement>()).Text);
            var output = Path.Combine(_tempDir, "localized_output");
            var progress = new List<string>();

            var result = await tool.OnButtonAsync("dump", MakeValues(CreateTestDb(), output),
                new SyncProgress<string>(progress.Add));

            Assert.True(result.Success, result.Message);
            Assert.Contains(progress, line => line.Contains(progressLabel, StringComparison.Ordinal));
            var logFile = Assert.Single(Directory.GetFiles(_logsDir, "dump-sql-base_*.log"));
            Assert.Contains("Dump started:", await File.ReadAllTextAsync(logFile));
            Assert.Contains("'Sword'", await File.ReadAllTextAsync(Path.Combine(output, "items.sql")));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    // ------------------------------------------------------------------
    // 4. Missing source
    // ------------------------------------------------------------------

    [Fact]
    public async Task OnButtonAsync_MissingSource_ReturnsFail()
    {
        string outDir = Path.Combine(_tempDir, "sql_base_out2");

        var tool = CreateTool();
        var values = MakeValues(
            Path.Combine(_tempDir, "does_not_exist.sqlite3"),
            outDir);

        var result = await tool.OnButtonAsync("dump", values, new SyncProgress<string>(_ => { }));

        Assert.False(result.Success);
        Assert.Contains("not found", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------
    // 5. Unknown button
    // ------------------------------------------------------------------

    [Fact]
    public async Task OnButtonAsync_UnknownButton_ReturnsFail()
    {
        var tool = CreateTool();
        var values = MakeValues("a", "b");

        var result = await tool.OnButtonAsync("nope", values, new SyncProgress<string>(_ => { }));

        Assert.False(result.Success);
        Assert.Contains("Unknown button", result.Message);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private DumpSqlBaseTool CreateTool() => new(_paths, _logsDir);

    private static Dictionary<string, string> MakeValues(string sourceDb, string sqlBaseDir)
    {
        return new Dictionary<string, string>
        {
            ["source_db"] = sourceDb,
            ["sql_base_dir"] = sqlBaseDir,
        };
    }

    private string CreateTestDb()
    {
        string dbPath = Path.Combine(_tempDir, $"test_{Guid.NewGuid():N}.sqlite3");
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };
        using var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE items (
                id   INTEGER PRIMARY KEY,
                name TEXT NOT NULL
            );
            INSERT INTO items (id, name) VALUES (1, 'Sword'), (2, 'Shield');
            """;
        cmd.ExecuteNonQuery();

        return dbPath;
    }
}
