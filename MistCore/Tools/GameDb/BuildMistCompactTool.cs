// BuildMistCompactTool.cs - Author: AAmistAI
using MistCore.Db.Game;
using MistCore.Db.Game.Pipeline;
using MistModules.Contracts;

namespace MistCore.Tools.GameDb;

/// <summary>
/// Builds mist_compact.sqlite3 from sql_base, optionally applying sql_update
/// patches. Implements the D-06 lifecycle: close the game database before
/// building, reopen in a finally block (guarded), and always send
/// <see cref="GameDbChanged"/> so the shell can refresh its state.
/// </summary>
public class BuildMistCompactTool : ITool
{
    private readonly string _logsDir;
    private readonly GameDatabase _gameDb;
    private readonly Router _router;

    public BuildMistCompactTool(
        GameDbPaths paths, string logsDir, GameDatabase gameDb, Router router)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(logsDir);
        ArgumentNullException.ThrowIfNull(gameDb);
        ArgumentNullException.ThrowIfNull(router);

        _logsDir = logsDir;
        _gameDb = gameDb;
        _router = router;

        Elements = new ToolElement[]
        {
            new LabelElement(
                "Builds the app's editable game db from sql_base, " +
                "applying sql_update patches if present."),
            new PathInput("sql_base_dir", "sql_base folder",
                PathKind.Folder, Required: true, Default: paths.SqlBaseDir),
            new PathInput("sql_update_dir", "sql_update folder (optional)",
                PathKind.Folder, Required: false, Default: paths.SqlUpdateDir),
            new PathInput("output_db", "Output game db",
                PathKind.SaveFile, Required: true, Default: paths.MistCompactDb),
            new ButtonElement("build", "Build"),
        };
    }

    public string MenuPath => "Game DB/Build mist_compact";

    public IReadOnlyList<ToolElement> Elements { get; }

    public string? ConfirmBeforeRun(
        string buttonId, IReadOnlyDictionary<string, string> values)
    {
        if (buttonId != "build") return null;

        if (values.TryGetValue("output_db", out var outputDb)
            && !string.IsNullOrWhiteSpace(outputDb)
            && File.Exists(outputDb))
        {
            return "Game database already exists. Replace it?";
        }

        return null;
    }

    public Task<ToolResult> OnButtonAsync(
        string buttonId,
        IReadOnlyDictionary<string, string> values,
        IProgress<string> log)
    {
        if (buttonId != "build")
            return Task.FromResult(ToolResult.Fail($"Unknown button: \"{buttonId}\""));

        values.TryGetValue("sql_base_dir", out var sqlBaseDir);
        values.TryGetValue("sql_update_dir", out var sqlUpdateDir);
        values.TryGetValue("output_db", out var outputDb);

        // Step 1: sql_base must exist and contain at least one .sql file.
        // Fail early without touching the game database.
        if (string.IsNullOrWhiteSpace(sqlBaseDir)
            || !Directory.Exists(sqlBaseDir)
            || Directory.GetFiles(sqlBaseDir, "*.sql").Length == 0)
        {
            return Task.FromResult(ToolResult.Fail(
                "No sql_base found. The sql_base folder is missing or contains no .sql files."));
        }

        // Step 2: Open disk log.
        using var tee = new LogTee(
            log, LogTee.CreateLogPath(_logsDir, "build-mist-compact"));
        tee.Report("Build mist_compact started.");

        // Step 3: Close the game database before writing the output file.
        tee.Report("Closing game database.");
        _gameDb.Close();

        // Steps 4-6: Build, guarded reopen, notify.
        Exception? buildError = null;
        GameDbBuildService.BuildResult? buildResult = null;

        try
        {
            if (!string.IsNullOrWhiteSpace(outputDb) && File.Exists(outputDb))
                tee.Report("Replacing existing game database.");

            string? updateDir = null;
            if (!string.IsNullOrEmpty(sqlUpdateDir) && Directory.Exists(sqlUpdateDir))
            {
                updateDir = sqlUpdateDir;
            }
            else
            {
                tee.Report("No sql_update patches, base only.");
            }

            var svc = new GameDbBuildService();
            buildResult = svc.Build(
                sqlBaseDir, outputDb!, updateDir,
                new BuildProgressReporter(tee));

            tee.Report(
                $"Build complete: {buildResult.BaseFilesApplied} base files, " +
                $"{buildResult.PatchesApplied} patches applied in " +
                $"{buildResult.Elapsed.TotalSeconds:F1}s.");
        }
        catch (Exception ex)
        {
            buildError = ex;
            tee.Report($"Build failed: {ex.Message}");
        }
        finally
        {
            // Guarded reopen - a corrupt partial file must not mask the
            // original build exception. Log the reopen failure but do not
            // rethrow.
            try
            {
                _gameDb.Open();
            }
            catch (Exception ex)
            {
                tee.Report(
                    $"Failed to reopen game db after build error: {ex.Message}");
            }

            // Always notify so the shell refreshes, even after failure.
            _router.Send(new GameDbChanged());
        }

        if (buildError != null)
            return Task.FromResult(ToolResult.Fail(buildError.Message));

        return Task.FromResult(ToolResult.Ok(
            $"Build complete: {buildResult!.BaseFilesApplied} base files, " +
            $"{buildResult.PatchesApplied} patches applied in " +
            $"{buildResult.Elapsed.TotalSeconds:F1}s."));
    }

    /// <summary>
    /// Formats <see cref="GameDbBuildService.BuildProgress"/> as
    /// "(current/total) fileName" and reports through a <see cref="LogTee"/>.
    /// Invoked synchronously on the calling thread so log order is preserved.
    /// </summary>
    private sealed class BuildProgressReporter
        : IProgress<GameDbBuildService.BuildProgress>
    {
        private readonly LogTee _tee;

        public BuildProgressReporter(LogTee tee) => _tee = tee;

        public void Report(GameDbBuildService.BuildProgress value)
            => _tee.Report($"({value.Current}/{value.Total}) {value.FileName}");
    }
}
