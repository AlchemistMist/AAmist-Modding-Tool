// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistCore.Localisation;

namespace MistModules.Localisation;

public sealed record TranslationRow(long Id, string Table, long RecordId, string Field,
    string BaseText, string Language, string? Text, string BaseLanguage, bool NeedsReview, string? DraftLanguage = null);

/// <summary>Read and edit existing Mist Compact translation rows, independently of the display language.</summary>
public sealed class TranslationService(GameDatabase database)
{
    public bool CanEditLanguage(string language) =>
        database.CanEditSource || language != database.Localisation.BaseColumn;

    public IReadOnlyList<string> Languages()
    {
        if (!database.IsOpen) return [];
        using var connection = database.OpenConnection();
        return GameLocalisation.AvailableColumns(connection);
    }

    public IReadOnlyList<LocalisedField> Fields()
    {
        if (!database.IsOpen) return [];
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        return LocalisedFieldCatalog.Read(connection, transaction);
    }

    public IReadOnlyList<TranslationRow> Load(string table, long id, string language)
    {
        using var connection = database.OpenTranslationReadConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        return Load(connection, transaction, table, id, language);
    }

    private IReadOnlyList<TranslationRow> Load(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id, string language)
    {
        var available = GameLocalisation.AvailableColumns(connection, transaction);
        var selected = LanguageIdentifier(available, language);
        var baseLanguage = database.Localisation.BaseColumn;
        var source = available.Contains(baseLanguage) ? LanguageIdentifier(available, baseLanguage) : "NULL";
        var flags = database.Text.ReadReviewFlags(connection, transaction, table, id, language);
        var draftLanguage = LocalisedTextWriter.HasDraftTable(connection, transaction)
            ? $"(SELECT language FROM {LocalisedTextWriter.DraftTable} WHERE localized_id=l.id)" : "NULL";
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT l.id,l.tbl_column_name,COALESCE({source},''),{selected},{draftLanguage}
            FROM localized_texts l WHERE l.tbl_name=$table AND l.idx=$idx
            ORDER BY l.tbl_column_name,l.id
            """;
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$idx", id);
        using var reader = command.ExecuteReader();
        var rows = new List<TranslationRow>();
        while (reader.Read())
            rows.Add(new(reader.GetInt64(0), table, id, reader.GetString(1), reader.GetString(2), language,
                reader.IsDBNull(3) ? null : reader.GetString(3), baseLanguage, flags.Contains(reader.GetInt64(0)), reader.IsDBNull(4) ? null : reader.GetString(4)));
        return rows;
    }

    public bool Save(TranslationRow baseline, string? text)
    {
        if (!CanEditLanguage(baseline.Language)) database.RequireSourceEdits();
        using var connection = database.OpenTranslationConnection();
        using var transaction = connection.BeginTransaction();
        var current = Load(connection, transaction, baseline.Table, baseline.RecordId, baseline.Language)
            .SingleOrDefault(row => row.Id == baseline.Id);
        if (current != baseline) return false;

        database.Text.Apply(connection, transaction, baseline.Table, baseline.RecordId, baseline.Field, null,
            [(baseline.Language, text, baseline.Id)]);
        transaction.Commit();
        return true;
    }

    /// <summary>Creates a translation row for an existing text field, not a new source definition.</summary>
    public long AddField(string table, long id, string field, string language)
    {
        if (!CanEditLanguage(language)) database.RequireSourceEdits();
        using var connection = database.OpenTranslationConnection();
        using var transaction = connection.BeginTransaction();
        using var schema = connection.CreateCommand();
        schema.Transaction = transaction;
        schema.CommandText = "SELECT 1 FROM sqlite_schema WHERE type='table' AND name=$table";
        schema.Parameters.AddWithValue("$table", table);
        if (schema.ExecuteScalar() is null) throw new ArgumentException(UiText.Get("Compact.ChooseExistingGameTable"));
        schema.Parameters.Clear();
        schema.CommandText = "PRAGMA table_info(" + Quote(table) + ")";
        var hasTextField = false;
        using (var reader = schema.ExecuteReader())
            while (reader.Read())
            {
                var name = reader.GetString(1);
                var type = reader.GetString(2);
                hasTextField |= name == field && (type.Contains("CHAR", StringComparison.OrdinalIgnoreCase)
                    || type.Contains("TEXT", StringComparison.OrdinalIgnoreCase) || type.Contains("CLOB", StringComparison.OrdinalIgnoreCase));
            }
        var key = LocalisedFieldCatalog.GetSourceKey(connection, transaction, table, field);
        if (key is null || !hasTextField || table == "localized_texts" || table.StartsWith("mist_", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(UiText.Get("Compact.ChooseTextFieldOnExistingGameRecord"));

        using var source = connection.CreateCommand();
        source.Transaction = transaction;
        source.CommandText = $"SELECT {Quote(field)} FROM {Quote(table)} WHERE {Quote(key)}=$id";
        source.Parameters.AddWithValue("$id", id);
        string? value;
        using (var reader = source.ExecuteReader())
        {
            if (!reader.Read()) throw new InvalidOperationException(UiText.Get("Compact.SourceRecordDoesNotExist"));
            value = reader.IsDBNull(0) ? null : reader.GetString(0);
            if (reader.Read()) throw new InvalidOperationException(UiText.Get("Compact.SourceRecordKeyNotUnique"));
        }
        var rowId = database.Text.AddField(connection, transaction, table, id, field, language,
            language == database.Localisation.BaseColumn ? value : "");
        transaction.Commit();
        return rowId;
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    private static string LanguageIdentifier(IReadOnlyList<string> available, string language)
        => available.Contains(language) ? "\"" + language + "\"" : throw new ArgumentException(UiText.Get("Compact.UnknownLanguageColumn"), nameof(language));
}
