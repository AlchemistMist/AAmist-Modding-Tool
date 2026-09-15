// GameDbBuildService.cs - Author: AAmistAI
// Ported from v1 MistCore\Data\GameDbBuildService.cs (namespace change only,
// BuildTables removed per D-10). See PRD-002 for decisions.
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace MistCore.Db.Game.Pipeline;

/// <summary>
/// Builds a SQLite database from per-table SQL files (sql_base) and
/// optionally applies sequenced SQL update patches (sql_update).
/// The resulting DB is a self-contained project copy of the game data.
/// </summary>
public sealed class GameDbBuildService
{
    /// <summary>
    /// Progress data emitted during a build operation.
    /// </summary>
    public readonly record struct BuildProgress(int Current, int Total, string FileName);

    /// <summary>
    /// Result of a completed build operation.
    /// </summary>
    public sealed class BuildResult
    {
        public required string OutputDbPath { get; init; }
        public required int BaseFilesApplied { get; init; }
        public required int PatchesApplied { get; init; }
        public required TimeSpan Elapsed { get; init; }
    }

    /// <summary>
    /// Regex to extract the sequence number from a patch filename.
    /// Format: NNNNNN_name_datetime.sql
    /// </summary>
    private static readonly Regex PatchSequenceRegex =
        new(@"^(\d{6})_", RegexOptions.Compiled);

    /// <summary>
    /// Builds a SQLite database at <paramref name="outputDbPath"/> by executing
    /// all .sql files from <paramref name="sqlBaseDir"/>, then optionally
    /// applying patches from <paramref name="sqlUpdateDir"/> in sequence order.
    /// </summary>
    /// <param name="sqlBaseDir">Directory containing per-table SQL files.</param>
    /// <param name="outputDbPath">Path for the output SQLite database. Overwrites if exists.</param>
    /// <param name="sqlUpdateDir">Optional directory containing sequenced patch files.</param>
    /// <param name="progress">Optional progress callback.</param>
    /// <returns>Summary of the build operation.</returns>
    public BuildResult Build(
        string sqlBaseDir,
        string outputDbPath,
        string? sqlUpdateDir = null,
        IProgress<BuildProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sqlBaseDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDbPath);

        if (!Directory.Exists(sqlBaseDir))
            throw new DirectoryNotFoundException(
                $"sql_base directory not found: {sqlBaseDir}");

        string fullOutputPath = Path.GetFullPath(outputDbPath);

        // Remove existing DB to start fresh.
        if (File.Exists(fullOutputPath))
            File.Delete(fullOutputPath);

        // Also clean up any leftover WAL/SHM files.
        string walPath = fullOutputPath + "-wal";
        string shmPath = fullOutputPath + "-shm";
        if (File.Exists(walPath)) File.Delete(walPath);
        if (File.Exists(shmPath)) File.Delete(shmPath);

        var sw = System.Diagnostics.Stopwatch.StartNew();

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = fullOutputPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };

        using var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();

        // Enable WAL for faster bulk writes, disable FK checks during import.
        ExecuteSql(conn, "PRAGMA journal_mode=WAL;");
        ExecuteSql(conn, "PRAGMA foreign_keys=OFF;");

        // Apply base SQL files (per-table, any order since FKs are off).
        var baseFiles = Directory.GetFiles(sqlBaseDir, "*.sql")
            .OrderBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase)
            .ToArray();

        int totalFiles = baseFiles.Length;
        var patches = Array.Empty<string>();

        if (!string.IsNullOrWhiteSpace(sqlUpdateDir) && Directory.Exists(sqlUpdateDir))
        {
            patches = GetOrderedPatches(sqlUpdateDir);
            totalFiles += patches.Length;
        }

        int current = 0;

        foreach (var file in baseFiles)
        {
            current++;
            progress?.Report(new BuildProgress(current, totalFiles, Path.GetFileName(file)));
            ExecuteSqlFile(conn, file);
        }

        // Apply patches in sequence order.
        foreach (var patch in patches)
        {
            current++;
            progress?.Report(new BuildProgress(current, totalFiles, Path.GetFileName(patch)));
            ExecuteSqlFile(conn, patch);
        }

        // Re-enable FK checks.
        ExecuteSql(conn, "PRAGMA foreign_keys=ON;");

        sw.Stop();

        return new BuildResult
        {
            OutputDbPath = fullOutputPath,
            BaseFilesApplied = baseFiles.Length,
            PatchesApplied = patches.Length,
            Elapsed = sw.Elapsed
        };
    }

    // Partial rebuild removed as unsound, see v1 GameDbBuildService.cs for history.

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>
    /// Returns patch files sorted by their 6-digit sequence number prefix.
    /// Files without the expected prefix are sorted to the end alphabetically.
    /// </summary>
    public static string[] GetOrderedPatches(string sqlUpdateDir)
    {
        var files = Directory.GetFiles(sqlUpdateDir, "*.sql");

        return files
            .Select(f => (Path: f, Seq: ExtractSequenceNumber(f)))
            .OrderBy(x => x.Seq)
            .ThenBy(x => Path.GetFileName(x.Path), StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Path)
            .ToArray();
    }

    /// <summary>
    /// Extracts the 6-digit sequence number from a patch filename.
    /// Returns int.MaxValue if the filename doesn't match the expected pattern.
    /// </summary>
    public static int ExtractSequenceNumber(string filePath)
    {
        string fileName = Path.GetFileName(filePath);
        var match = PatchSequenceRegex.Match(fileName);
        if (match.Success && int.TryParse(match.Groups[1].Value, out int seq))
            return seq;
        return int.MaxValue;
    }

    // TODO: File.ReadAllText holds the entire file as a single string (~100 MB for
    // localized_texts.sql). Streaming execution is a future option. (D-11)
    private static void ExecuteSqlFile(SqliteConnection conn, string filePath)
    {
        string sql = File.ReadAllText(filePath);
        ExecuteSql(conn, sql);
    }

    private static void ExecuteSql(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
