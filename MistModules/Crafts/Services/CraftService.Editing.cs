// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;

namespace MistModules.Crafts.Services;

public sealed partial class CraftService
{
    public CraftRecord NewComponent(string table, long craftId, long itemId, long temporaryId)
    {
        if (table is not ("craft_materials" or "craft_products")) throw new ArgumentException(UiText.Get("Crafts.RecipeComponentTableRequired"));
        if (temporaryId >= 0) throw new ArgumentException(UiText.Get("Crafts.NewRecipeComponentRequiresTemporaryId"));
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var columns = ReadColumns(connection, transaction, table);
        var values = new Dictionary<string, object?>();
        foreach (var column in columns)
        {
            object? value = column.Name switch { "id" => temporaryId, "craft_id" => craftId, "item_id" => itemId, _ => null };
            if (value is null && column.Default is { } expression)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT " + expression;
                value = command.ExecuteScalar();
                if (value is DBNull) value = null;
            }
            values[column.Name] = value;
        }
        transaction.Commit();
        return new($"{table}:{temporaryId}", table, (table == "craft_materials" ? UiText.Get("Crafts.RecipeMaterialColumn") : UiText.Get("Crafts.RecipeProductLabel")) + UiText.Format("Crafts.RecipeComponentNameAndAmountSuffix", GetItemName(itemId), CraftField.Format(values.GetValueOrDefault("amount"))), columns, values, false);
    }

    public CraftDetail NewCraft(long? cloneId = null)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        if (cloneId is { } sourceId)
        {
            var source = Load(connection, transaction, sourceId);
            long temporaryId = -1;
            var records = source.Records.Select(record =>
            {
                // A cloned recipe continues to use the existing shared skill.
                if (record.IsSkillInfo) return record;
                var values = new Dictionary<string, object?>(record.Values);
                values["id"] = temporaryId--;
                if (record.Table is "craft_materials" or "craft_products") values["craft_id"] = -1L;
                if (record.Table == "localized_texts") values["idx"] = -1L;
                return record with { Key = record.Table == "localized_texts" ? record.Key : $"{record.Table}:{values["id"]}", Values = values, Exists = false };
            }).ToList();
            transaction.Commit();
            return WithItemTitles(new(-1, source.Title, records, true));
        }
        var craftColumns = ReadColumns(connection, transaction, "crafts");
        var craftValues = craftColumns.ToDictionary(c => c.Name, c => DefaultValue(connection, transaction, c));
        craftValues["id"] = -1L;
        craftValues["title"] = "New craft";
        var draft = new List<CraftRecord> { new("crafts:-1", "crafts", UiText.Get("Crafts.RecipePropertiesHeading"), craftColumns, craftValues, false) };
        var localizedColumns = ReadColumns(connection, transaction, "localized_texts");
        foreach (var column in new[] { "title", "desc" })
        {
            var values = localizedColumns.ToDictionary(c => c.Name, c => DefaultValue(connection, transaction, c));
            values["id"] = null;
            values["idx"] = -1L;
            values["tbl_name"] = "crafts";
            values["tbl_column_name"] = column;
            if (values.ContainsKey(EditLanguage)) values[EditLanguage] = column == "title" ? "New craft" : "";
            draft.Add(new("localized:" + column, "localized_texts", column == "title" ? UiText.Get("Crafts.RecipeLocalisedTitleLabel") : UiText.Get("Crafts.RecipeLocalisedDescriptionLabel"), localizedColumns, values, false));
        }
        transaction.Commit();
        return new(-1, "New craft", draft, true);
    }

    private static object? DefaultValue(SqliteConnection connection, SqliteTransaction transaction, CraftColumn column)
    {
        if (column.Default is null)
            return column.NotNull && !column.PrimaryKey ? (column.Type.Contains("text", StringComparison.OrdinalIgnoreCase) ? "" : 0L) : null;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT " + column.Default;
        var value = command.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    public static bool SameSnapshot(CraftDetail first, CraftDetail second) => first.Id == second.Id
        && first.Records.Count == second.Records.Count
        && first.Records.All(r => second.Records.FirstOrDefault(n => n.Key == r.Key) is { } now
            && now.Table == r.Table && now.Exists == r.Exists && now.Values.Count == r.Values.Count
            && r.Values.All(v => now.Values.TryGetValue(v.Key, out var value) && SameValue(v.Value, value)));

    public long Apply(CraftDetail original, IReadOnlyList<CraftRecord> edited, IEnumerable<long>? addToPacks = null)
    {
        using var connection = database.OpenCreationConnection();
        using var transaction = connection.BeginTransaction();
        var current = original.IsNew ? original : Load(connection, transaction, original.Id);
        if (original.IsNew && original.Records.Any(r => r.IsSkillInfo))
        {
            var shared = new List<CraftRecord>();
            AddSkillInfo(connection, transaction, original.Records.Single(r => r.Table == "crafts"), shared);
            if (!SameSnapshot(original with { Records = original.Records.Where(r => r.IsSkillInfo).ToList() },
                original with { Records = shared }))
                throw new InvalidOperationException(UiText.Get("Crafts.SharedSkillChangedBeforeCloningRecipe"));
        }
        if (original.IsNew)
        {
            using var next = connection.CreateCommand();
            next.Transaction = transaction;
            next.CommandText = "SELECT COALESCE(MAX(id),0)+1 FROM crafts";
            var id = (long)next.ExecuteScalar()!;
            edited = edited.Select(record =>
            {
                var values = new Dictionary<string, object?>(record.Values);
                if (record.Table == "crafts") values["id"] = id;
                if (record.Table is "craft_materials" or "craft_products") values["craft_id"] = id;
                if (record.Table == "localized_texts" && !record.IsSkillInfo) values["idx"] = id;
                return record with { Values = values };
            }).ToList();
            original = original with { Id = id };
        }
        if (!original.IsNew && !SameSnapshot(original, current))
            throw new InvalidOperationException(UiText.Get("Crafts.ConcurrentRecipeChangesRequireReload"));
        if (current.Records.Any(r => (r.Table is "crafts" or "localized_texts" || r.IsSkillInfo) && edited.All(e => e.Key != r.Key)))
            throw new ArgumentException(UiText.Get("Crafts.CannotRemoveRecipeOrLocalisationRows"));
        if (edited.Select(r => r.Key).Distinct().Count() != edited.Count) throw new ArgumentException(UiText.Get("Crafts.DuplicateRecipeRowsValidation"));
        foreach (var old in current.Records.Where(r => r.Exists && edited.All(e => e.Key != r.Key)))
        {
            if (old.Table is not ("craft_materials" or "craft_products")) throw new ArgumentException(UiText.Get("Crafts.CannotRemoveRecipeOrLocalisationRows"));
            using var delete = connection.CreateCommand();
            delete.Transaction = transaction;
            delete.CommandText = $"DELETE FROM {Quote(old.Table)} WHERE id=$id AND craft_id=$craft";
            delete.Parameters.AddWithValue("$id", old.Values["id"]!);
            delete.Parameters.AddWithValue("$craft", original.Id);
            if (delete.ExecuteNonQuery() != 1) throw new InvalidOperationException(UiText.Get("Crafts.RecipeRowCouldNotBeRemoved"));
        }
        var textEdits = database.Text.BeginBatch(connection, transaction);
        foreach (var record in edited.OrderBy(r => r.Table == "crafts" ? 0 : r.Table == "localized_texts" ? 1 : 2))
        {
            var old = current.Records.FirstOrDefault(r => r.Key == record.Key);
            if (old is null && (record.Exists || record.Table is not ("craft_materials" or "craft_products")))
                throw new ArgumentException(UiText.Get("Crafts.RecipeOnlyAllowsNewMaterialAndProductRows"));
            if (old is not null && old.Table != record.Table) throw new ArgumentException(UiText.Get("Crafts.RecipeRecordTableCannotChange"));
            var schema = old?.Columns ?? ReadColumns(connection, transaction, record.Table);
            if (record.Values.Count != schema.Count || schema.Any(c => !record.Values.ContainsKey(c.Name)))
                throw new ArgumentException(UiText.Get("Crafts.RecipeColumnsChangedRequireReload"));
            var changes = new Dictionary<string, object?>();
            foreach (var column in schema)
            {
                var before = old?.Values.GetValueOrDefault(column.Name);
                var after = record.Values[column.Name];
                if (old is not null && (!original.IsNew || record.IsSkillInfo) && SameValue(before, after)) continue;
                var field = new CraftField { Column = column, Table = record.Table };
                if (old is { Exists: true } && field.IsReadOnly) throw new ArgumentException(UiText.Format("Crafts.RecipeFieldCannotChange", column.Name));
                if ((old is null || !old.Exists) && column.PrimaryKey) continue;
                changes[column.Name] = ConvertValue(column, after, before);
            }
            if (record.Table == "localized_texts")
            {
                var table = CraftField.Format(record.Values["tbl_name"]);
                var field = CraftField.Format(record.Values["tbl_column_name"]);
                foreach (var pair in changes.Where(pair => GameLocalisation.IsLanguageColumn(pair.Key)
                    && (!original.IsNew || record.IsSkillInfo || database.CanEditSource || pair.Key == EditLanguage)
                    && (!original.IsNew || database.CanEditSource || field is not ("name" or "title")
                        || !string.IsNullOrWhiteSpace(pair.Value as string))))
                    textEdits.SetTranslation(table, long.Parse(CraftField.Format(record.Values["idx"]), CultureInfo.InvariantCulture), field, pair.Key, pair.Value,
                        old is { Exists: true } ? Convert.ToInt64(old.Values["id"]) : null);
                continue;
            }
            if (old is { Exists: true })
                foreach (var field in changes.Keys.Where(field => LocalisedTextWriter.IsMapped(connection, record.Table, field)).ToArray())
                {
                    textEdits.SetSource(record.Table, Convert.ToInt64(old.Values["id"]), field, changes[field]);
                    changes.Remove(field);
                }
            if (changes.Count == 0) continue;
            if (record.Table == "crafts" && changes.TryGetValue("skill_id", out var skillRef)
                && skillRef is not null && Convert.ToInt64(skillRef) > 0)
            {
                using var check = connection.CreateCommand(); check.Transaction = transaction;
                check.CommandText = "SELECT COUNT(*) FROM skills WHERE id=$id";
                check.Parameters.AddWithValue("$id", skillRef);
                if ((long)check.ExecuteScalar()! != 1) throw new ArgumentException(UiText.Format("Crafts.RecipeSkillIdDoesNotExist", skillRef));
            }
            var insert = old is null || !old.Exists;
            if (record.Table is "craft_materials" or "craft_products")
            {
                if (old is null && !SameValue(record.Values["craft_id"], original.Id)) throw new ArgumentException(UiText.Get("Crafts.RecipeIdMismatch"));
                if (changes.TryGetValue("item_id", out var itemId))
                {
                    using var check = connection.CreateCommand();
                    check.Transaction = transaction;
                    check.CommandText = "SELECT COUNT(*) FROM items WHERE id=$id";
                    check.Parameters.AddWithValue("$id", itemId!);
                    if ((long)check.ExecuteScalar()! != 1) throw new ArgumentException(UiText.Format("Crafts.RecipeItemIdDoesNotExist", itemId));
                }
                if (changes.TryGetValue("amount", out var amount) && amount is not null && Convert.ToInt64(amount) <= 0)
                    throw new ArgumentException(UiText.Get("Crafts.RecipeComponentAmountMustBePositive"));
            }
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            if (insert)
            {
                using var next = connection.CreateCommand();
                next.Transaction = transaction;
                next.CommandText = $"SELECT COALESCE(MAX(id),0)+1 FROM {Quote(record.Table)}";
                var values = schema.ToDictionary(c => c.Name, c => ConvertValue(c, record.Values[c.Name], record.Values[c.Name]));
                values["id"] = next.ExecuteScalar();
                if (record.Table is "craft_materials" or "craft_products") values["craft_id"] = original.Id;
                foreach (var change in changes) values[change.Key] = change.Value;
                database.Text.InsertRecord(connection, transaction, record.Table, values);
                continue;
            }
            else
            {
                var names = changes.Keys.ToList();
                command.CommandText = $"UPDATE {Quote(record.Table)} SET {string.Join(',', names.Select((n, i) => Quote(n) + "=$v" + i))} WHERE id=$id";
                for (var i = 0; i < names.Count; i++) command.Parameters.AddWithValue("$v" + i, changes[names[i]] ?? DBNull.Value);
                command.Parameters.AddWithValue("$id", old!.Values["id"]!);
            }
            if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException(UiText.Get("Crafts.RecipeRecordCouldNotBeSaved"));
        }
        textEdits.Apply();
        AddPackMemberships(connection, transaction, original.Id, addToPacks ?? []);
        transaction.Commit();
        return original.Id;
    }

    private static bool SameValue(object? first, object? second) => (first is null) == (second is null)
        && CraftField.Format(first) == CraftField.Format(second);

    private static object? ConvertValue(CraftColumn column, object? value, object? original)
    {
        if (value is null)
        {
            if (column.NotNull && !column.PrimaryKey) throw new ArgumentException(UiText.Format("Crafts.RecipeFieldCannotBeNull", column.Name));
            return null;
        }
        var text = CraftField.Format(value);
        var type = column.Type.ToLowerInvariant();
        if (type.Contains("bool"))
        {
            var flag = text.Trim().ToLowerInvariant() switch { "t" or "true" or "1" => true, "f" or "false" or "0" => false,
                _ => throw new ArgumentException(UiText.Format("Crafts.RecipeFieldBooleanInputValidation", column.Name)) };
            // Existing rows or a quoted default ('f') mean the column stores text booleans; new rows have no original to infer from.
            var asText = original is string || CraftField.Format(original) is "t" or "f"
                || column.Default?.Trim() is ['\'', .., '\''];
            return asText ? flag ? "t" : "f" : (object)(flag ? 1L : 0L);
        }
        if (type.Contains("int")) return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer)
            ? integer : throw new ArgumentException(UiText.Format("Crafts.RecipeFieldRequiresWholeNumber", column.Name));
        if (type.Contains("real") || type.Contains("float") || type.Contains("double") || type.Contains("numeric"))
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
                ? number : throw new ArgumentException(UiText.Format("Crafts.RecipeFieldRequiresNumber", column.Name));
        return text;
    }
}
