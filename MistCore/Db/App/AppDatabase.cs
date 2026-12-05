// Author: AAmistAI

using Microsoft.Data.Sqlite;

namespace MistCore.Db.App;

/// <summary>
/// SQLite-backed application database (data\app.sqlite3). Always created on
/// first boot. Stores app_meta key-value pairs (game_folder_path, etc.) and
/// will later host edit_log and pinboard tables.
/// </summary>
public sealed class AppDatabase : IDatabase, IDisposable
{
    private SqliteConnection? _connection;
    private bool _disposed;

    /// <summary>
    /// Absolute path to the app.sqlite3 file.
    /// </summary>
    public string FilePath { get; }

    public string Name => "app";

    public bool IsOpen => _connection is not null
        && _connection.State == System.Data.ConnectionState.Open
        && !_disposed;

    /// <summary>
    /// Create an AppDatabase instance targeting the given file path.
    /// Call <see cref="Open"/> to establish the connection.
    /// </summary>
    /// <param name="filePath">
    /// Full path to app.sqlite3. The directory and file are created if missing.
    /// </param>
    public AppDatabase(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("File path must not be empty.", nameof(filePath));

        FilePath = Path.GetFullPath(filePath);
    }

    /// <summary>
    /// Open the database. Creates the directory, file, and app_meta table if
    /// they do not exist. Sets WAL journal mode and enables foreign keys.
    /// </summary>
    public void Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (IsOpen)
            return;

        // Ensure directory exists so SQLite can create the file.
        string? dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };

        var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();

        EnablePragmas(conn);
        CreateTables(conn);

        _connection = conn;
    }

    /// <summary>
    /// Close the database connection. Safe to call when already closed.
    /// </summary>
    public void Close()
    {
        if (_connection is null) return;

        if (_connection.State != System.Data.ConnectionState.Closed)
            _connection.Close();

        _connection.Dispose();
        _connection = null;
    }

    /// <summary>
    /// Read a value from the app_meta table by key.
    /// Returns null if the key does not exist or has a NULL value.
    /// </summary>
    public string? ReadMeta(string key)
    {
        EnsureOpen();

        using var cmd = _connection!.CreateCommand();
        cmd.CommandText = "SELECT value FROM app_meta WHERE key = @key";
        cmd.Parameters.AddWithValue("@key", key);

        var result = cmd.ExecuteScalar();
        return result is DBNull or null ? null : result.ToString();
    }

    /// <summary>
    /// Write or update a value in the app_meta table (upsert).
    /// </summary>
    public void WriteMeta(string key, string value)
    {
        EnsureOpen();

        using var cmd = _connection!.CreateCommand();
        cmd.CommandText = """
            INSERT INTO app_meta (key, value) VALUES (@key, @value)
            ON CONFLICT(key) DO UPDATE SET value = @value
            """;
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@value", value);
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Close();
    }

    public IReadOnlyDictionary<long, SummonModelAnnotation> ReadSummonModelAnnotations()
    {
        EnsureOpen();
        using var cmd = _connection!.CreateCommand();
        cmd.CommandText = "SELECT model_id, group_name, notes FROM summon_model_annotations";
        using var reader = cmd.ExecuteReader();
        var annotations = new Dictionary<long, SummonModelAnnotation>();
        while (reader.Read()) annotations.Add(reader.GetInt64(0), new(reader.GetString(1), reader.GetString(2)));
        return annotations;
    }

    public void WriteSummonModelAnnotation(long modelId, SummonModelAnnotation value)
    {
        EnsureOpen();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(modelId);
        using var cmd = _connection!.CreateCommand();
        cmd.CommandText = value == SummonModelAnnotation.Empty
            ? "DELETE FROM summon_model_annotations WHERE model_id = $id"
            : """
              INSERT INTO summon_model_annotations(model_id, group_name, notes) VALUES ($id, $group, $notes)
              ON CONFLICT(model_id) DO UPDATE SET group_name = $group, notes = $notes
              """;
        cmd.Parameters.AddWithValue("$id", modelId);
        if (value != SummonModelAnnotation.Empty)
        {
            cmd.Parameters.AddWithValue("$group", value.Group);
            cmd.Parameters.AddWithValue("$notes", value.Notes);
        }
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------
    // Internal helpers
    // ------------------------------------------------------------------

    private void EnsureOpen()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsOpen)
            throw new InvalidOperationException(
                "AppDatabase is not open. Call Open() before reading or writing.");
    }

    private static void EnablePragmas(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
        cmd.ExecuteNonQuery();
    }

    private static void CreateTables(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS app_meta (
                key   TEXT PRIMARY KEY,
                value TEXT
            );
            CREATE TABLE IF NOT EXISTS summon_model_annotations (
                model_id INTEGER PRIMARY KEY,
                group_name TEXT NOT NULL,
                notes TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
        cmd.CommandText = TranslationReviewStore.CreateTable;
        cmd.ExecuteNonQuery();
    }
}

public sealed record SummonModelAnnotation(string Group, string Notes)
{
    public static SummonModelAnnotation Empty { get; } = new("", "");
}
