// Author: AAmistAI
using Microsoft.Data.Sqlite;
using SQLitePCL;
using MistCore.Db.App;
using MistCore.Localisation;

namespace MistCore.Db.Game.Editing;

/// <summary>Shared writer for paired source text, translations, and review flags.</summary>
public sealed partial class LocalisedTextWriter(GameDatabase database)
{
    private GameLocalisation Localisation => database.Localisation;

    public HashSet<long> ReadReviewFlags(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id, string language)
    {
        if (database.TranslationReviewPath is not { } path || language == Localisation.BaseColumn) return [];
        using var command = Command(connection, transaction, $"""
            SELECT r.localized_id FROM {TranslationReviewStore.QualifiedTable} r
            JOIN main.localized_texts l ON l.id=r.localized_id
            WHERE r.compact_path=$path AND r.language=$language AND l.tbl_name=$table AND l.idx=$id
            """);
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$language", language);
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$id", id);
        using var rows = command.ExecuteReader();
        var flags = new HashSet<long>();
        while (rows.Read()) flags.Add(rows.GetInt64(0));
        return flags;
    }

    /// <summary>Saves one language edit, with no draft snapshot. Use a batch for an existing editor transaction.</summary>
    public void SaveTranslation(string table, long id, string field, string language, string? text)
    {
        ValidateSourceTable(table);
        using var connection = database.OpenTranslationConnection();
        using var transaction = connection.BeginTransaction();
        if (!GameLocalisation.AvailableColumns(connection, transaction).Contains(language))
            throw new ArgumentException(UiText.Get("Compact.UnknownLanguageColumn"), nameof(language));
        if (ReadRows(connection, transaction, table, id, field, language).Count == 0)
        {
            var key = LocalisedFieldCatalog.GetSourceKey(connection, transaction, table, field)
                ?? throw new ArgumentException(UiText.Format("Compact.NoSourceMappingForField", table, field));
            RequireSource(connection, transaction, table, id, field, key);
        }
        Apply(connection, transaction, table, id, field, null, [(language, text, null)]);
        transaction.Commit();
    }

    /// <summary>Edits to the source text are base-language edits. Other languages never touch it.</summary>
    public void Apply(SqliteConnection connection, SqliteTransaction transaction, string table, long id, string field,
        string? sourceText, IReadOnlyList<(string Language, string? Text, long? RowId)> translations,
        bool sourceEdited = false)
    {
        if (!sourceEdited && translations.Count == 0) return;
        ValidateSourceTable(table);
        WithSavepoint(transaction, () => ApplyCore(connection, transaction, table, id, field, sourceText, translations, sourceEdited));
    }

    private void ApplyCore(SqliteConnection connection, SqliteTransaction transaction, string table, long id, string field,
        string? sourceText, IReadOnlyList<(string Language, string? Text, long? RowId)> translations, bool sourceEdited)
    {
        var languages = GameLocalisation.AvailableColumns(connection, transaction);
        var baseColumn = Localisation.BaseColumn;
        if (translations.Any(edit => !languages.Contains(edit.Language)))
            throw new InvalidOperationException(UiText.Get("Compact.RequestedTranslationLanguageUnavailable"));
        var baseEdits = translations.Where(edit => edit.Language == baseColumn).ToArray();
        if (sourceEdited || baseEdits.Length != 0)
        {
            if (sourceEdited && !languages.Contains(baseColumn) && languages.Count != 0)
                throw new InvalidOperationException(UiText.Get("Compact.ConfiguredBaseLanguageUnavailable"));
            database.RequireSourceEdits();
            var text = sourceEdited ? sourceText : baseEdits[0].Text;
            if (field == "name" && text is null) throw new ArgumentException(UiText.Get("Compact.BaseNameCannotBeNull"));
            if (baseEdits.Any(edit => edit.Text != text))
                throw new ArgumentException(UiText.Format("Compact.SourceAndBaseFieldTextMustMatch", field));

            var key = LocalisedFieldCatalog.GetSourceKey(connection, transaction, table, field)
                ?? throw new InvalidOperationException(UiText.Format("Compact.NoSourceMappingForField", table, field));
            RequireSource(connection, transaction, table, id, field, key);
            WriteSource(connection, transaction, table, id, field, key, text);
            if (languages.Contains(baseColumn))
            {
                var rows = ReadRows(connection, transaction, table, id, field, baseColumn);
                if (rows.Count == 0)
                {
                    Insert(connection, transaction, table, id, field, baseColumn, text, languages);
                    rows = ReadRows(connection, transaction, table, id, field, baseColumn);
                    foreach (var row in rows) FlagOthers(connection, transaction, row.Id, languages);
                }
                else foreach (var row in rows)
                {
                    if (field is "name" or "title" && string.IsNullOrWhiteSpace(text)
                        && GetDraftOwner(connection, transaction, row.Id) is not null)
                        throw new ArgumentException(UiText.Format("Compact.BaseFieldTextRequiredForDraftHandover", field));
                    var handedOver = ClearDraftOwner(connection, transaction, row.Id);
                    if (row.Text != text) WriteCell(connection, transaction, row.Id, baseColumn, text);
                    if (row.Text != text || handedOver) FlagOthers(connection, transaction, row.Id, languages);
                }
            }
        }

        foreach (var (language, text, rowId) in translations.Where(edit => edit.Language != baseColumn))
        {
            var rows = ReadRows(connection, transaction, table, id, field, language);
            if (rows.Count == 0 && rowId is null)
            {
                Insert(connection, transaction, table, id, field, language, text, languages);
                continue;
            }
            foreach (var row in rows.Where(row => rowId is null || row.Id == rowId))
            {
                if (row.Text != text)
                {
                    MirrorDraftEdit(connection, transaction, table, id, field, row.Id, language, row.Text, text);
                    WriteCell(connection, transaction, row.Id, language, text);
                }
                if (LocalisedWriteGuard.ReviewPath(connection) is { } path)
                {
                    using var reviewed = Command(connection, transaction,
                        $"DELETE FROM {TranslationReviewStore.QualifiedTable} WHERE compact_path=$path AND localized_id=$id AND language=$language");
                    reviewed.Parameters.AddWithValue("$path", path);
                    reviewed.Parameters.AddWithValue("$id", row.Id);
                    reviewed.Parameters.AddWithValue("$language", language);
                    LocalisedWriteGuard.Execute(reviewed, raw.SQLITE_DELETE, TranslationReviewStore.Table);
                }
            }
        }
    }

    private void FlagOthers(SqliteConnection connection, SqliteTransaction transaction, long id,
        IReadOnlyList<string> languages)
    {
        if (LocalisedWriteGuard.ReviewPath(connection) is not { } path) return;
        using var command = Command(connection, transaction,
            $"DELETE FROM {TranslationReviewStore.QualifiedTable} WHERE compact_path=$path AND localized_id=$id AND language=$language");
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$language", Localisation.BaseColumn);
        LocalisedWriteGuard.Execute(command, raw.SQLITE_DELETE, TranslationReviewStore.Table);
        command.CommandText = $"INSERT OR IGNORE INTO {TranslationReviewStore.QualifiedTable}(compact_path,localized_id,language) VALUES($path,$id,$language)";
        foreach (var language in languages.Where(language => language != Localisation.BaseColumn))
        {
            command.Parameters["$language"].Value = language;
            LocalisedWriteGuard.Execute(command, raw.SQLITE_INSERT, TranslationReviewStore.Table);
        }
    }

    private static List<(long Id, string? Text)> ReadRows(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id, string field, string language)
    {
        using var command = Command(connection, transaction,
            $"SELECT id,{Quote(language)} FROM localized_texts WHERE tbl_name=$table AND tbl_column_name=$field AND idx=$idx");
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$field", field);
        command.Parameters.AddWithValue("$idx", id);
        using var reader = command.ExecuteReader();
        var result = new List<(long, string?)>();
        while (reader.Read()) result.Add((reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
        return result;
    }

    private static void Insert(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id, string field, string language, string? text, IReadOnlyList<string> languages)
    {
        using var command = Command(connection, transaction, $"""
            INSERT INTO localized_texts(id,tbl_name,tbl_column_name,idx,{string.Join(',', languages.Select(Quote))})
            SELECT COALESCE(MAX(id),0)+1,$table,$field,$idx,{string.Join(',', languages.Select(column => column == language ? "$text" : "''"))}
            FROM localized_texts
            """);
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$field", field);
        command.Parameters.AddWithValue("$idx", id);
        command.Parameters.AddWithValue("$text", (object?)text ?? DBNull.Value);
        LocalisedWriteGuard.Execute(command, raw.SQLITE_INSERT, "localized_texts");
        LocalisedWriteGuard.Register(connection, table, field, LocalisedFieldCatalog.GetSourceKey(connection, transaction, table, field));
    }

    private static void WriteCell(SqliteConnection connection, SqliteTransaction transaction, long rowId, string language, string? text)
    {
        using var command = Command(connection, transaction, $"UPDATE localized_texts SET {Quote(language)}=$text WHERE id=$id");
        command.Parameters.AddWithValue("$id", rowId);
        command.Parameters.AddWithValue("$text", (object?)text ?? DBNull.Value);
        if (LocalisedWriteGuard.Execute(command, raw.SQLITE_UPDATE, "localized_texts", language) != 1)
            throw new InvalidOperationException(UiText.Get("Compact.TranslationRowNoLongerExists"));
    }

    public EditBatch BeginBatch(SqliteConnection connection, SqliteTransaction transaction)
        => new(this, connection, transaction);

    public sealed class EditBatch(LocalisedTextWriter writer, SqliteConnection connection, SqliteTransaction transaction)
    {
        private sealed class Change
        {
            public bool HasSource;
            public string? Source;
            public List<(string Language, string? Text, long? RowId)> Translations { get; } = [];
        }

        private readonly Dictionary<(string Table, long Id, string Field), Change> _changes = [];

        private Change For(string table, long id, string field)
        {
            var key = (table, id, field);
            if (!_changes.TryGetValue(key, out var change)) _changes[key] = change = new();
            return change;
        }

        public void SetSource(string table, long id, string field, object? value)
        {
            var change = For(table, id, field);
            change.HasSource = true;
            change.Source = Text(value);
        }

        public void SetDisplayText(string table, long id, string field, string? value, long? rowId = null)
            => SetTranslation(table, id, field, writer.Localisation.PreferredColumn, value, rowId);

        public void SetTranslation(string table, long id, string field, string language, object? value, long? rowId)
            => For(table, id, field).Translations.Add((language, Text(value), rowId));

        public void Apply()
        {
            if (_changes.Count == 0) return;
            WithSavepoint(transaction, () =>
            {
                foreach (var (key, change) in _changes)
                {
                    ValidateSourceTable(key.Table);
                    writer.ApplyCore(connection, transaction, key.Table, key.Id, key.Field,
                        change.Source, change.Translations, change.HasSource);
                }
            });
        }

        private static string? Text(object? value) => value switch
        {
            null => null,
            string text => text,
            _ => throw new ArgumentException(UiText.Get("Compact.TranslationFieldRequiresTextOrNull"))
        };
    }

    public static bool IsMapped(SqliteConnection connection, string table, string field)
        => LocalisedWriteGuard.IsProtected(connection, table, field);

    public long InsertRecord(SqliteConnection connection, SqliteTransaction transaction,
        string table, IReadOnlyDictionary<string, object?> values)
        => InsertRecords(connection, transaction, [(table, values)]).Single();

    // Modules keep their existing validation and insert order. The writer owns language routing.
    public IReadOnlyList<long> InsertRecords(SqliteConnection connection, SqliteTransaction transaction,
        IEnumerable<(string Table, IReadOnlyDictionary<string, object?> Values)> records)
    {
        var draft = !database.CanEditSource;
        var language = Localisation.PreferredColumn;
        var ids = new List<long>();
        WithSavepoint(transaction, () =>
        {
            var inserted = new List<(string Table, long Id, string Key)>();
            var draftCopies = new Dictionary<(string Table, long Id, string Field), string?>();
            var explicitCopies = new HashSet<long>();
            foreach (var (table, values) in records)
            {
                if (table.Equals("localized_texts", StringComparison.OrdinalIgnoreCase))
                {
                    if (!draft)
                    {
                        InsertTranslationCopy(connection, transaction, values);
                        explicitCopies.Add(Convert.ToInt64(values["id"]));
                    }
                    else
                    {
                        var (sourceTable, sourceId, field) = TranslationIdentity(values);
                        if (!inserted.Any(row => row.Table == sourceTable && row.Id == sourceId))
                            throw new InvalidOperationException(UiText.Get("Compact.DraftCopyRequiresRecordFromCurrentSave"));
                        LocalisedWriteGuard.Register(connection, sourceTable, field,
                            LocalisedFieldCatalog.GetSourceKey(connection, transaction, sourceTable, field));
                        if (!draftCopies.TryAdd((sourceTable, sourceId, field), values.GetValueOrDefault(language) as string))
                            throw new ArgumentException(UiText.Get("Compact.DraftFieldHasMultipleTranslations"));
                    }
                    ids.Add(Convert.ToInt64(values["id"]));
                    continue;
                }
                ValidateSourceTable(table);
                ExecuteInsert(connection, transaction, table, values, draft: draft);
                var key = LocalisedFieldCatalog.GetRecordKey(connection, transaction, table);
                var suppliedId = key is not null ? values.GetValueOrDefault(key) : null;
                using var last = Command(connection, transaction, "SELECT last_insert_rowid()");
                var id = suppliedId is not null ? Convert.ToInt64(suppliedId) : key is null or "id"
                    ? (long)last.ExecuteScalar()! : throw new ArgumentException(UiText.Format("Compact.RecordKeyValueRequired", key, table));
                ids.Add(id);
                if (key is not null) inserted.Add((table, id, key));
                else if (draft && LocalisedWriteGuard.Fields(connection, table).Count > 0)
                    throw new InvalidOperationException(UiText.Format("Compact.NoSupportedRecordKey", table));
            }
            foreach (var (table, id, key) in inserted)
            {
                var fields = LocalisedWriteGuard.Fields(connection, table).Where(field => field != key
                    && LocalisedFieldCatalog.GetSourceKey(connection, transaction, table, field) is not null).ToArray();
                if (fields.Length == 0) continue;
                if (draft) SeedDraftRecord(connection, transaction, table, id, key, fields, language, draftCopies);
                else SeedNewRecord(connection, transaction, table, id, key, fields, explicitCopies);
            }
        });
        return ids;
    }

    private static (string Table, long Id, string Field) TranslationIdentity(IReadOnlyDictionary<string, object?> values)
    {
        if (values.GetValueOrDefault("tbl_name") is not string table || values.GetValueOrDefault("tbl_column_name") is not string field
            || values.GetValueOrDefault("idx") is not long id)
            throw new ArgumentException(UiText.Get("Compact.TranslationRowIdentityRequired"));
        return (table, id, field);
    }

    private static void InsertTranslationCopy(SqliteConnection connection, SqliteTransaction transaction,
        IReadOnlyDictionary<string, object?> values)
    {
        var (source, _, field) = TranslationIdentity(values);
        ExecuteInsert(connection, transaction, "localized_texts", values);
        LocalisedWriteGuard.Register(connection, source, field, LocalisedFieldCatalog.GetSourceKey(connection, transaction, source, field));
    }

    private void SeedNewRecord(SqliteConnection connection, SqliteTransaction transaction, string table, long id,
        string key, IReadOnlyList<string> fields, IReadOnlySet<long> explicitCopies)
    {
        var languages = GameLocalisation.AvailableColumns(connection, transaction);
        if (languages.Count == 0) return;
        var baseLanguage = Localisation.BaseColumn;
        if (!languages.Contains(baseLanguage)) throw new InvalidOperationException(UiText.Get("Compact.ConfiguredBaseLanguageUnavailable"));
        foreach (var field in fields)
        {
            var copies = ReadRows(connection, transaction, table, id, field, baseLanguage);
            if (copies.Any(copy => !explicitCopies.Contains(copy.Id)))
                throw new InvalidOperationException(UiText.Get("Compact.RecordIdAlreadyHasTranslationData"));
            using var read = Command(connection, transaction, $"SELECT {Quote(field)} FROM {Quote(table)} WHERE {Quote(key)}=$idx");
            read.Parameters.AddWithValue("$idx", id);
            var value = read.ExecuteScalar();
            var text = value as string;
            if (value is null) throw new InvalidOperationException(UiText.Format("Compact.NewSourceRecordReadFailed", table, id));
            if (copies.Count == 0) Insert(connection, transaction, table, id, field, baseLanguage, text, languages);
            else
            {
                // Both copies must agree on the new record. A supplied base translation is the text shown by its editor.
                var supplied = copies.Select(copy => copy.Text).FirstOrDefault(text => !string.IsNullOrEmpty(text)) ?? text;
                WriteSource(connection, transaction, table, id, field, key, supplied);
                foreach (var copy in copies.Where(copy => copy.Text != supplied))
                    WriteCell(connection, transaction, copy.Id, baseLanguage, supplied);
            }
        }
    }

    public long AddField(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id, string field, string language, string? text)
    {
        ValidateSourceTable(table);
        var languages = GameLocalisation.AvailableColumns(connection, transaction);
        if (!languages.Contains(language)) throw new ArgumentException(UiText.Get("Compact.UnknownLanguageColumn"), nameof(language));
        if (language == Localisation.BaseColumn) database.RequireSourceEdits();
        if (ReadRows(connection, transaction, table, id, field, language).Count != 0)
            throw new InvalidOperationException(UiText.Get("Compact.TranslationFieldAlreadyExists"));
        Insert(connection, transaction, table, id, field, language, text, languages);
        return ReadRows(connection, transaction, table, id, field, language).Single().Id;
    }

    private static void ExecuteInsert(SqliteConnection connection, SqliteTransaction transaction,
        string table, IReadOnlyDictionary<string, object?> values, bool draft = false)
    {
        var fields = values.Keys.ToArray();
        using var command = Command(connection, transaction,
            $"INSERT OR ABORT INTO {Quote(table)} ({string.Join(',', fields.Select(Quote))}) VALUES ({string.Join(',', fields.Select((_, i) => "$v" + i))})");
        for (var i = 0; i < fields.Length; i++) command.Parameters.AddWithValue("$v" + i, values[fields[i]] ?? DBNull.Value);
        if (LocalisedWriteGuard.Execute(command, raw.SQLITE_INSERT, table, draft: draft) != 1)
            throw new InvalidOperationException(UiText.Get("Compact.InsertCompactRecordFailed"));
    }

    public static int DeleteRecord(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id)
    {
        ValidateSourceTable(table);
        var key = LocalisedFieldCatalog.GetRecordKey(connection, transaction, table)
            ?? throw new ArgumentException(UiText.Format("Compact.NoKnownRecordKey", table));
        var removed = 0;
        WithSavepoint(transaction, () => removed = DeleteRecordCore(connection, transaction, table, key, id));
        return removed;
    }

    private static int DeleteRecordCore(SqliteConnection connection, SqliteTransaction transaction, string table, string key, long id)
    {
        using var command = Command(connection, transaction, $"DELETE FROM {Quote(table)} WHERE {Quote(key)}=$id");
        command.Parameters.AddWithValue("$id", id);
        var removed = LocalisedWriteGuard.Execute(command, raw.SQLITE_DELETE, table);
        if (removed > 1) throw new InvalidOperationException(UiText.Format("Compact.RecordIdMatchesMultipleRows", table, id));
        if (removed != 0 && GameLocalisation.AvailableColumns(connection, transaction).Count != 0)
        {
            if (LocalisedWriteGuard.ReviewPath(connection) is { } path)
            {
                using var flags = Command(connection, transaction, $"""
                    DELETE FROM {TranslationReviewStore.QualifiedTable}
                    WHERE compact_path=$path AND localized_id IN
                        (SELECT id FROM main.localized_texts WHERE tbl_name=$table AND idx=$id)
                    """);
                flags.Parameters.AddWithValue("$path", path);
                flags.Parameters.AddWithValue("$table", table);
                flags.Parameters.AddWithValue("$id", id);
                LocalisedWriteGuard.Execute(flags, raw.SQLITE_DELETE, TranslationReviewStore.Table);
            }
            using var translations = Command(connection, transaction, "DELETE FROM localized_texts WHERE tbl_name=$table AND idx=$id");
            translations.Parameters.AddWithValue("$table", table);
            translations.Parameters.AddWithValue("$id", id);
            LocalisedWriteGuard.Execute(translations, raw.SQLITE_DELETE, "localized_texts");
        }
        return removed;
    }

    private static void WriteSource(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id, string field, string key, string? text, bool draft = false)
    {
        using var update = Command(connection, transaction,
            $"UPDATE {Quote(table)} SET {Quote(field)}=$text WHERE {Quote(key)}=$idx AND {Quote(field)} IS NOT $text");
        update.Parameters.AddWithValue("$text", (object?)text ?? DBNull.Value);
        update.Parameters.AddWithValue("$idx", id);
        LocalisedWriteGuard.Execute(update, raw.SQLITE_UPDATE, table, field, draft: draft);
    }

    private static void RequireSource(SqliteConnection connection, SqliteTransaction transaction,
        string table, long id, string field, string key)
    {
        // Match exactly one source row. Some legacy keys are not database constraints.
        using var count = Command(connection, transaction, $"SELECT COUNT(*) FROM {Quote(table)} WHERE {Quote(key)}=$idx");
        count.Parameters.AddWithValue("$idx", id);
        if ((long)count.ExecuteScalar()! != 1)
            throw new InvalidOperationException(UiText.Format("Compact.SourceFieldRequiresExactlyOneMatchingRow", table, field, id));
    }

    private static void ValidateSourceTable(string table)
    {
        if (string.IsNullOrWhiteSpace(table) || table.Equals("localized_texts", StringComparison.OrdinalIgnoreCase)
            || table.StartsWith("mist_", StringComparison.OrdinalIgnoreCase) || table.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(UiText.Get("Compact.ChooseCompactSourceTable"), nameof(table));
    }

    private static void WithSavepoint(SqliteTransaction transaction, Action write)
    {
        const string name = "mist_localised_write";
        transaction.Save(name);
        try { write(); }
        catch
        {
            transaction.Rollback(name);
            transaction.Release(name);
            throw;
        }
        transaction.Release(name);
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
}
