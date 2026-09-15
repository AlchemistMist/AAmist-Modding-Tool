// Author: AAmistAI

using MistCore.Db.Game;
using MistCore.Db.Game.Pipeline;

namespace MistCore.Tools.GameDb;

/// <summary>
/// Tool that dumps the raw client database into per-table .sql files under
/// sql_base. These files are the editable source of truth for game data mods.
/// Wraps <see cref="GameDbDumpService"/> with Elements, path prefills,
/// formatted progress, and a timestamped disk log.
/// </summary>
public class DumpSqlBaseTool : ITool
{
    private readonly GameDbPaths _paths;
    private readonly string _logsDir;

    public DumpSqlBaseTool(GameDbPaths paths, string logsDir)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _logsDir = logsDir ?? throw new ArgumentNullException(nameof(logsDir));

        Elements = new ToolElement[]
        {
            new LabelElement(
                "Dumps the raw client db into per-table .sql files - the editable source of truth."),
            new PathInput("source_db", "Source client db (compact.sqlite3)",
                PathKind.File, Required: true, Default: _paths.SourceClientDb),
            new PathInput("sql_base_dir", "Output sql_base folder",
                PathKind.Folder, Required: true, Default: _paths.SqlBaseDir),
            new ButtonElement("dump", "Dump"),
        };
    }

    public string MenuPath => "Game DB/Dump sql_base";

    public IReadOnlyList<ToolElement> Elements { get; }

    public string? ConfirmBeforeRun(
        string buttonId,
        IReadOnlyDictionary<string, string> values)
    {
        if (buttonId != "dump")
            return null;

        if (!values.TryGetValue("sql_base_dir", out var dir)
            || string.IsNullOrWhiteSpace(dir)
            || !Directory.Exists(dir))
            return null;

        int sqlCount = Directory.GetFiles(dir, "*.sql").Length;
        if (sqlCount == 0)
            return null;

        return $"sql_base already contains {sqlCount} file(s). Overwrite?";
    }

    public async Task<ToolResult> OnButtonAsync(
        string buttonId,
        IReadOnlyDictionary<string, string> values,
        IProgress<string> log)
    {
        if (buttonId != "dump")
            return ToolResult.Fail($"Unknown button: \"{buttonId}\"");

        values.TryGetValue("source_db", out var sourceDb);
        values.TryGetValue("sql_base_dir", out var sqlBaseDir);

        if (string.IsNullOrWhiteSpace(sourceDb))
            return ToolResult.Fail("Missing required input: source_db");
        if (string.IsNullOrWhiteSpace(sqlBaseDir))
            return ToolResult.Fail("Missing required input: sql_base_dir");

        if (!File.Exists(sourceDb))
            return ToolResult.Fail($"Source database not found: {sourceDb}");

        var logPath = LogTee.CreateLogPath(_logsDir, "dump-sql-base");
        using var tee = new LogTee(log, logPath);

        try
        {
            tee.Report($"Dump started: {sourceDb} -> {sqlBaseDir}");

            var service = new GameDbDumpService();

            var adapter = new DumpProgressAdapter(tee);
            var result = service.Dump(sourceDb, sqlBaseDir, adapter);

            // Log grouped NUL warnings if any (D-09).
            if (result.Warnings.Count > 0)
            {
                tee.Report($"{result.Warnings.Count} NUL-byte warnings:");
                foreach (var w in result.Warnings)
                    tee.Report($"  {w.Table}/{w.Column} pk={w.RowPk}");
            }

            tee.Report(
                $"Done: {result.TableCount} tables, {result.TotalRows} rows, "
                + $"{result.Elapsed.TotalSeconds:F1}s. Log: {logPath}");

            int warnCount = result.Warnings.Count;
            string summary = $"Dumped {result.TableCount} tables ({result.TotalRows} rows)"
                + (warnCount > 0 ? $", {warnCount} NUL warning(s)" : "");

            // Yield so the method is genuinely async (required by the interface).
            await Task.CompletedTask;

            return ToolResult.Ok(summary);
        }
        catch (Exception ex)
        {
            tee.Report($"FAILED: {ex.Message}");
            return ToolResult.Fail(ex.Message);
        }
    }

    // ------------------------------------------------------------------
    // Progress adapter
    // ------------------------------------------------------------------

    /// <summary>
    /// Formats <see cref="GameDbDumpService.DumpProgress"/> as a string and
    /// forwards it synchronously to the <see cref="LogTee"/>. Using a real
    /// class instead of <c>Progress&lt;T&gt;</c> avoids the thread-pool post
    /// that <c>Progress&lt;T&gt;</c> does when there is no SynchronizationContext.
    /// </summary>
    private sealed class DumpProgressAdapter : IProgress<GameDbDumpService.DumpProgress>
    {
        private readonly IProgress<string> _target;

        public DumpProgressAdapter(IProgress<string> target) => _target = target;

        public void Report(GameDbDumpService.DumpProgress value)
            => _target.Report($"({value.Current}/{value.Total}) {value.TableName}");
    }
}
