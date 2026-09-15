// Author: AAmistAI

using System.Text;
using Microsoft.Data.Sqlite;

namespace MistCore.Db.Game.Pipeline;

/// <summary>
/// Dumps a SQLite database to per-table SQL files. Each file contains
/// the original CREATE TABLE statement followed by INSERT statements
/// wrapped in a transaction. Rows are ordered by primary key (numeric)
/// or rowid for tables without a declared PK.
/// </summary>
public sealed class GameDbDumpService
{
    /// <summary>
    /// Progress data emitted per table during a dump operation.
    /// </summary>
    public readonly record struct DumpProgress(int Current, int Total, string TableName);

    /// <summary>
    /// Warning recorded when a TEXT cell contains a NUL byte (\0).
    /// The dump escapes NUL as literal backslash-zero, which does NOT round-trip -
    /// rebuilding the database produces the two-character string "\0" instead of
    /// the original embedded NUL. This is a known lossy escape (see D-09).
    /// Warnings are surfaced so tool wrappers can log them for the user.
    /// </summary>
    public sealed record DumpWarning(string Table, string Column, string RowPk);

    /// <summary>
    /// Result of a completed dump operation.
    /// </summary>
    public sealed class DumpResult
    {
        public required string OutputDir { get; init; }
        public required int TableCount { get; init; }
        public required long TotalRows { get; init; }
        public required TimeSpan Elapsed { get; init; }

        /// <summary>
        /// Warnings for TEXT cells that contained NUL bytes. These cells were
        /// dumped with a lossy backslash-zero escape and will not round-trip.
        /// Empty when no NUL bytes were encountered.
        /// </summary>
        public required IReadOnlyList<DumpWarning> Warnings { get; init; }
    }

    /// <summary>
    /// Number of rows per INSERT statement. Keeps individual SQL statements
    /// manageable while being faster to execute than single-row INSERTs.
    /// </summary>
    private const int RowsPerInsert = 100;

    /// <summary>
    /// Dumps every table from <paramref name="sourceDbPath"/> into
    /// per-table SQL files under <paramref name="outputDir"/>.
    /// Creates the output directory if it does not exist.
    /// </summary>
    /// <param name="sourceDbPath">Path to the source SQLite database.</param>
    /// <param name="outputDir">Directory to write SQL files into.</param>
    /// <param name="progress">Optional progress callback, fired once per table.</param>
    /// <returns>Summary of the dump operation.</returns>
    public DumpResult Dump(
        string sourceDbPath,
        string outputDir,
        IProgress<DumpProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDir);

        if (!File.Exists(sourceDbPath))
            throw new FileNotFoundException(
                $"Source database not found: {sourceDbPath}", sourceDbPath);

        Directory.CreateDirectory(outputDir);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        long totalRows = 0;
        var warnings = new List<DumpWarning>();

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(sourceDbPath),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };

        using var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();

        var tables = GetTableList(conn);

        for (int i = 0; i < tables.Count; i++)
        {
            var (name, createSql) = tables[i];
            progress?.Report(new DumpProgress(i + 1, tables.Count, name));

            long rowCount = DumpTable(conn, name, createSql, outputDir, warnings);
            totalRows += rowCount;
        }

        sw.Stop();

        return new DumpResult
        {
            OutputDir = Path.GetFullPath(outputDir),
            TableCount = tables.Count,
            TotalRows = totalRows,
            Elapsed = sw.Elapsed,
            Warnings = warnings
        };
    }

    /// <summary>
    /// Dumps a single table to a SQL file. Returns the row count.
    /// </summary>
    internal long DumpTable(
        SqliteConnection conn,
        string tableName,
        string createSql,
        string outputDir,
        List<DumpWarning> warnings)
    {
        string filePath = Path.Combine(outputDir, $"{tableName}.sql");
        var pkColumn = GetPrimaryKeyColumn(conn, tableName);

        using var writer = new StreamWriter(filePath, false, Encoding.UTF8);

        writer.WriteLine($"-- Table: {tableName}");
        writer.WriteLine($"-- Dumped: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
        writer.WriteLine();
        writer.WriteLine($"{createSql};");
        writer.WriteLine();

        // Read all rows ordered by PK (numeric) or rowid.
        string orderBy = pkColumn != null
            ? $"ORDER BY CAST([{pkColumn}] AS INTEGER), [{pkColumn}]"
            : "ORDER BY rowid";

        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT * FROM [{tableName}] {orderBy}";
        using var reader = cmd.ExecuteReader();

        if (!reader.HasRows)
            return 0;

        // Get column names from the reader.
        int fieldCount = reader.FieldCount;
        var columnNames = new string[fieldCount];
        for (int c = 0; c < fieldCount; c++)
            columnNames[c] = reader.GetName(c);

        string colList = string.Join(", ", columnNames.Select(n => $"[{n}]"));

        writer.WriteLine("BEGIN TRANSACTION;");
        writer.WriteLine();

        long rowCount = 0;
        var batch = new List<string>(RowsPerInsert);

        while (reader.Read())
        {
            var values = new string[fieldCount];
            for (int c = 0; c < fieldCount; c++)
            {
                values[c] = FormatSqlValue(reader, c);

                // D-09: Detect NUL bytes in TEXT values. The lossy \0 -> literal
                // backslash-zero escape in EscapeSqlString means NUL bytes do not
                // survive a dump/rebuild round-trip. Record a warning so the tool
                // wrapper can surface it to the user.
                if (!reader.IsDBNull(c))
                {
                    var ft = reader.GetFieldType(c);
                    if (ft != typeof(long) && ft != typeof(int)
                        && ft != typeof(double) && ft != typeof(float)
                        && ft != typeof(byte[]))
                    {
                        string text = reader.GetString(c);
                        if (text.Contains('\0'))
                        {
                            string rowPk = pkColumn != null
                                ? reader[pkColumn]?.ToString() ?? "?"
                                : $"rowid:{rowCount + 1}";
                            warnings.Add(new DumpWarning(tableName, columnNames[c], rowPk));
                        }
                    }
                }
            }

            batch.Add($"({string.Join(", ", values)})");
            rowCount++;

            if (batch.Count >= RowsPerInsert)
            {
                WriteInsertBatch(writer, tableName, colList, batch);
                batch.Clear();
            }
        }

        if (batch.Count > 0)
            WriteInsertBatch(writer, tableName, colList, batch);

        writer.WriteLine();
        writer.WriteLine("COMMIT;");

        return rowCount;
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static List<(string Name, string CreateSql)> GetTableList(SqliteConnection conn)
    {
        var tables = new List<(string, string)>();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT name, sql FROM sqlite_master
            WHERE type = 'table' AND name NOT LIKE 'sqlite_%'
            ORDER BY name;
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string name = reader.GetString(0);
            string sql = reader.GetString(1);
            tables.Add((name, sql));
        }

        return tables;
    }

    private static string? GetPrimaryKeyColumn(SqliteConnection conn, string tableName)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info([{tableName}])";
        using var reader = cmd.ExecuteReader();

        string? pkCol = null;
        int pkCount = 0;

        while (reader.Read())
        {
            int pkOrder = reader.GetInt32(5);
            if (pkOrder > 0)
            {
                pkCol = reader.GetString(1);
                pkCount++;
            }
        }

        // Only return single-column PKs for ordering.
        // Composite PKs fall back to rowid ordering.
        return pkCount == 1 ? pkCol : null;
    }

    private static void WriteInsertBatch(
        StreamWriter writer,
        string tableName,
        string colList,
        List<string> valueSets)
    {
        writer.Write($"INSERT INTO [{tableName}] ({colList}) VALUES\n");
        for (int i = 0; i < valueSets.Count; i++)
        {
            writer.Write("    ");
            writer.Write(valueSets[i]);
            writer.WriteLine(i < valueSets.Count - 1 ? "," : ";");
        }
    }

    /// <summary>
    /// Formats a single field value as a SQL literal.
    /// NULL -> NULL, integers and reals as literals, text with escaped
    /// single quotes, BLOBs as X'hex'.
    /// </summary>
    internal static string FormatSqlValue(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
            return "NULL";

        // SQLite type affinity detection via GetFieldType.
        var fieldType = reader.GetFieldType(ordinal);

        if (fieldType == typeof(long) || fieldType == typeof(int))
            return reader.GetInt64(ordinal).ToString();

        if (fieldType == typeof(double) || fieldType == typeof(float))
        {
            double val = reader.GetDouble(ordinal);
            // Use round-trip format to preserve precision.
            return val.ToString("R");
        }

        if (fieldType == typeof(byte[]))
        {
            var bytes = (byte[])reader.GetValue(ordinal);
            return $"X'{Convert.ToHexString(bytes)}'";
        }

        // Default: treat as text.
        // NOTE: EscapeSqlString replaces NUL (\0) with literal backslash-zero.
        // This is LOSSY - the two-char sequence "\0" does not convert back to
        // a NUL byte on rebuild. This is a known limitation documented in D-09.
        // DumpTable records a DumpWarning for every cell affected.
        string text = reader.GetString(ordinal);
        return $"'{EscapeSqlString(text)}'";
    }

    /// <summary>
    /// Escapes a string for use in a SQL literal by doubling single quotes
    /// and escaping embedded NUL characters (lossy - see FormatSqlValue).
    /// </summary>
    internal static string EscapeSqlString(string value)
    {
        if (value.IndexOf('\'') < 0 && value.IndexOf('\0') < 0)
            return value;

        var sb = new StringBuilder(value.Length + 8);
        foreach (char c in value)
        {
            if (c == '\'')
                sb.Append("''");
            else if (c == '\0')
                sb.Append("\\0");
            else
                sb.Append(c);
        }
        return sb.ToString();
    }
}
