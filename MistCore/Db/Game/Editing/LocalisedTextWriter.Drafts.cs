// Author: AAmistAI
using Microsoft.Data.Sqlite;
using SQLitePCL;
using MistCore.Localisation;

namespace MistCore.Db.Game.Editing;

public sealed partial class LocalisedTextWriter
{
    public const string DraftTable = "mist_localised_draft_fields";

    public static bool HasDraftTable(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = Command(connection, transaction,
            "SELECT 1 FROM sqlite_schema WHERE type='table' AND name=$table");
        command.Parameters.AddWithValue("$table", DraftTable);
        return command.ExecuteScalar() is not null;
    }

    /// <summary>Creates one explicitly requested record whose source text is owned by the display language until base text is supplied.</summary>
    public long CreateDraftRecord(string table, IReadOnlyDictionary<string, object?> values)
    {
        if (database.CanEditSource) throw new InvalidOperationException(UiText.Get("Compact.DraftCreationRequiresNonBaseLanguage"));
        using var connection = database.OpenCreationConnection();
        using var transaction = connection.BeginTransaction();
        var id = InsertRecord(connection, transaction, table, values);
        transaction.Commit();
        return id;
    }

    private void SeedDraftRecord(SqliteConnection connection, SqliteTransaction transaction, string table, long id,
        string key, IReadOnlyList<string> fields, string language,
        IReadOnlyDictionary<(string Table, long Id, string Field), string?> copies)
    {
        var languages = GameLocalisation.AvailableColumns(connection, transaction);
        if (!languages.Contains(language) || !languages.Contains(Localisation.BaseColumn))
            throw new InvalidOperationException(UiText.Get("Compact.DraftAndBaseLanguagesUnavailable"));
        PrepareDraftTable(connection, transaction);
        RequireSource(connection, transaction, table, id, fields[0], key);
        foreach (var field in fields)
        {
            if (ReadRows(connection, transaction, table, id, field, language).Count != 0)
                throw new InvalidOperationException(UiText.Get("Compact.RecordIdAlreadyHasTranslationData"));
            using var read = Command(connection, transaction, $"SELECT {Quote(field)} FROM {Quote(table)} WHERE {Quote(key)}=$idx");
            read.Parameters.AddWithValue("$idx", id);
            var value = read.ExecuteScalar();
            if (value is not string and not DBNull)
                throw new InvalidOperationException(UiText.Format("Compact.DraftFieldReadFailed", table, field, id));
            var copy = copies.GetValueOrDefault((table, id, field));
            var text = !string.IsNullOrEmpty(copy) ? copy : value as string;
            if (field is "name" or "title" && string.IsNullOrWhiteSpace(text))
                throw new ArgumentException(UiText.Format("Compact.DraftFieldTextRequiredBeforeCreation", field));
            WriteSource(connection, transaction, table, id, field, key, DraftSourceText(language, text), draft: true);
            Insert(connection, transaction, table, id, field, language, text, languages);
            SetDraftOwner(connection, transaction, ReadRows(connection, transaction, table, id, field, language).Single().Id, language);
        }
    }

    private static void MirrorDraftEdit(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id, string field, long rowId, string language, string? oldText, string? newText)
    {
        if (oldText == newText || GetDraftOwner(connection, transaction, rowId) != language) return;
        if (field is "name" or "title" && string.IsNullOrWhiteSpace(newText))
            throw new ArgumentException(UiText.Format("Compact.DraftFieldCannotBeBlank", field));
        var key = LocalisedFieldCatalog.GetSourceKey(connection, transaction, table, field)
            ?? throw new InvalidOperationException(UiText.Format("Compact.NoSourceMappingForField", table, field));
        RequireSource(connection, transaction, table, id, field, key);
        using var current = Command(connection, transaction, $"SELECT {Quote(field)} FROM {Quote(table)} WHERE {Quote(key)}=$idx");
        current.Parameters.AddWithValue("$idx", id);
        if (!Equals(current.ExecuteScalar(), DraftSourceText(language, oldText)))
            throw new InvalidOperationException(UiText.Format("Compact.DraftSourceAndTranslationNoLongerMatch", language));
        WriteSource(connection, transaction, table, id, field, key, DraftSourceText(language, newText), draft: true);
    }

    private static void PrepareDraftTable(SqliteConnection connection, SqliteTransaction transaction)
    {
        if (HasDraftTable(connection, transaction)) return;
        using var command = Command(connection, transaction, $"""
            CREATE TABLE IF NOT EXISTS {DraftTable} (
                localized_id INTEGER PRIMARY KEY REFERENCES localized_texts(id) ON DELETE CASCADE,
                language TEXT NOT NULL
            )
            """);
        LocalisedWriteGuard.Execute(command, raw.SQLITE_CREATE_TABLE, DraftTable, draft: true);
    }

    private static void SetDraftOwner(SqliteConnection connection, SqliteTransaction transaction, long rowId, string language)
    {
        using var command = Command(connection, transaction, $"INSERT INTO {DraftTable}(localized_id,language) VALUES($id,$language)");
        command.Parameters.AddWithValue("$id", rowId);
        command.Parameters.AddWithValue("$language", language);
        LocalisedWriteGuard.Execute(command, raw.SQLITE_INSERT, DraftTable, draft: true);
    }

    private static string? GetDraftOwner(SqliteConnection connection, SqliteTransaction transaction, long rowId)
    {
        if (!HasDraftTable(connection, transaction)) return null;
        using var command = Command(connection, transaction, $"SELECT language FROM {DraftTable} WHERE localized_id=$id");
        command.Parameters.AddWithValue("$id", rowId);
        return command.ExecuteScalar() as string;
    }

    private static bool ClearDraftOwner(SqliteConnection connection, SqliteTransaction transaction, long rowId)
    {
        if (!HasDraftTable(connection, transaction)) return false;
        using var command = Command(connection, transaction, $"DELETE FROM {DraftTable} WHERE localized_id=$id");
        command.Parameters.AddWithValue("$id", rowId);
        return LocalisedWriteGuard.Execute(command, raw.SQLITE_DELETE, DraftTable) == 1;
    }

    private static string DraftSourceText(string language, string? text) => language.ToUpperInvariant() + ": " + (text ?? "");
}
