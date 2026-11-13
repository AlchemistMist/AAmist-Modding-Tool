// Author: AAmistAI

using Microsoft.Data.Sqlite;

namespace MistCore.Db.Game;

/// <summary>
/// SQLite-backed game database (Mist_game_data\db\mist_compact.sqlite3).
/// This is the app's own game db, opened and edited directly. It is built
/// from sql_base, which is dumped from the raw client db
/// (game\db\compact.sqlite3) - the client db itself is never edited by the
/// app. The dump/build pipeline is PRD-002 scope. Unlike
/// <see cref="App.AppDatabase"/>, this file may not exist on disk.
/// <see cref="Open"/> never throws when the file is absent - it simply
/// leaves <see cref="IsOpen"/> false so the shell can show a "no game db"
/// state and guide the user to create one.
/// </summary>
public sealed class GameDatabase : IDatabase, IDisposable
{
    private SqliteConnection? _connection;
    private bool _disposed;

    /// <summary>
    /// Absolute path to the game db file (mist_compact.sqlite3 by convention).
    /// </summary>
    public string FilePath { get; }

    public string Name => "game";

    public bool IsOpen => _connection is not null
        && _connection.State == System.Data.ConnectionState.Open
        && !_disposed;

    /// <summary>
    /// True when the database file exists on disk, regardless of whether
    /// the connection is open. The shell uses this to decide between
    /// "db present but closed" vs "no game db at all".
    /// </summary>
    public bool IsPresent => File.Exists(FilePath);

    /// <summary>
    /// Create a GameDatabase instance targeting the given file path.
    /// Call <see cref="Open"/> to attempt opening (tolerates missing file).
    /// </summary>
    /// <param name="filePath">Full path to the game db file.</param>
    public GameDatabase(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("File path must not be empty.", nameof(filePath));

        FilePath = Path.GetFullPath(filePath);
    }

    /// <summary>
    /// Attempt to open the game database. If the file does not exist,
    /// <see cref="IsOpen"/> stays false and no exception is thrown.
    /// If the file exists, a connection is opened with WAL journal mode
    /// and foreign keys enabled.
    /// </summary>
    public void Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (IsOpen)
            return;

        if (!File.Exists(FilePath))
            return; // Not an error - the shell handles the absent state.

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        };

        var conn = new SqliteConnection(csb.ConnectionString);
        conn.Open();

        EnablePragmas(conn);

        _connection = conn;
    }

    /// <summary>
    /// Close the database connection. Safe to call when already closed
    /// or when the file was never opened.
    /// </summary>
    public void Close()
    {
        if (_connection is null) return;

        if (_connection.State != System.Data.ConnectionState.Closed)
            _connection.Close();

        _connection.Dispose();
        _connection = null;
    }

    /// <summary>Creates a scoped connection for a query or transaction, including background work.</summary>
    public SqliteConnection OpenConnection(bool readOnly = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsOpen) throw new InvalidOperationException("The game database is not loaded.");
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ConnectionString);
        try
        {
            connection.Open();
            if (!readOnly) EnablePragmas(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Close();
    }

    // ------------------------------------------------------------------
    // Internal helpers
    // ------------------------------------------------------------------

    private static void EnablePragmas(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
        cmd.ExecuteNonQuery();
    }
}
