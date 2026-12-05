// Author: AAmistAI

using Microsoft.Data.Sqlite;
using MistCore.Db.App;
using MistCore.Db.Game.Editing;
using MistCore.Localisation;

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
    private readonly object _coverageLock = new();
    private LocalisedWriteGuard.Coverage? _coverage;

    /// <summary>
    /// Absolute path to the game db file (mist_compact.sqlite3 by convention).
    /// </summary>
    public string FilePath { get; }

    public string Name => "game";

    public GameLocalisation Localisation { get; }
    public LocalisedTextWriter Text { get; }
    private readonly TranslationReviewStore? _reviews;
    internal string? TranslationReviewPath => _reviews?.CompactPath;
    public bool CanEditSource => Localisation.PreferredColumn == Localisation.BaseColumn;
    public const string TranslationOnlyMessage =
        "This source edit is locked. Set the Compact display language to the base language to edit existing source records.";

    public static string SourceEditLockedMessage => UiText.GetOrDefault("Compact.SourceEditLocked", TranslationOnlyMessage);

    public void RequireSourceEdits()
    {
        if (!CanEditSource) throw new InvalidOperationException(SourceEditLockedMessage);
    }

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
    public GameDatabase(string filePath, string? displayLanguage = null, string? baseLanguage = null,
        AppDatabase? appDatabase = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException(UiText.Get("Compact.EmptyDatabaseFilePath"), nameof(filePath));

        FilePath = Path.GetFullPath(filePath);
        if (appDatabase is not null) _reviews = new(appDatabase.FilePath, FilePath);
        Localisation = new(displayLanguage, baseLanguage);
        Text = new(this);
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
            Mode = CanEditSource ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            Pooling = false
        };

        var conn = new SqliteConnection(csb.ConnectionString);
        try
        {
            conn.Open();
            if (CanEditSource) EnablePragmas(conn);
            _reviews?.MigrateLegacy(conn);
            _connection = conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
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
        lock (_coverageLock) _coverage = null;
    }

    /// <summary>Creates a scoped connection for a query or transaction, including background work.</summary>
    public SqliteConnection OpenConnection(bool readOnly = true)
    {
        if (!readOnly) RequireSourceEdits();
        return OpenScopedConnection(readOnly);
    }

    /// <summary>Opens a guarded connection for the text writer's new-record operations in any display language.</summary>
    public SqliteConnection OpenCreationConnection() => OpenScopedConnection(readOnly: false);

    internal SqliteConnection OpenTranslationConnection() => OpenScopedConnection(readOnly: false);

    public SqliteConnection OpenTranslationReadConnection() => OpenScopedConnection(readOnly: true, includeReviews: true);

    internal void ClearTranslationReviews() => _reviews?.ClearCompact();

    private LocalisedWriteGuard.Coverage GetCoverage(SqliteConnection connection)
    {
        lock (_coverageLock)
        {
            if (_coverage is not null) return _coverage;
            var coverage = new LocalisedWriteGuard.Coverage();
            foreach (var field in LocalisedFieldCatalog.Read(connection))
            {
                coverage.Register(field.Table, field.Field);
                if (field.SourceKey is not null) coverage.Register(field.Table, field.SourceKey);
            }
            // Editors support these fields even on a Compact with no translation rows for them yet.
            foreach (var (table, field) in LocalisedSchemaFields.Known)
            {
                if (LocalisedFieldCatalog.GetSourceKey(connection, null, table, field) is not { } key) continue;
                coverage.Register(table, field);
                coverage.Register(table, key);
            }
            return _coverage = coverage;
        }
    }

    private SqliteConnection OpenScopedConnection(bool readOnly, bool includeReviews = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsOpen) throw new InvalidOperationException(UiText.Get("Compact.GameDatabaseNotLoaded"));
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ConnectionString);
        try
        {
            connection.Open();
            if (!readOnly || includeReviews) _reviews?.Attach(connection);
            if (!readOnly)
            {
                EnablePragmas(connection);
                LocalisedWriteGuard.Attach(connection, GetCoverage(connection), CanEditSource, Localisation.BaseColumn,
                    _reviews?.CompactPath);
            }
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
