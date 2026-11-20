// Author: AAmistAI
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;

namespace MistModules.Items.Services;

public sealed partial class ItemService
{
    private readonly GameDatabase _database;
    private readonly JsonDocument _relationships;
    public IReadOnlyList<ItemType> Types { get; }

    public ItemService(GameDatabase database)
    {
        _database = database;
        using var stream = typeof(ItemService).Assembly.GetManifestResourceStream(
            "MistModules.Items.Services.item_impl_map.json")!;
        using var json = JsonDocument.Parse(stream);
        Types = json.RootElement.GetProperty("impls").EnumerateArray().Select(e => new ItemType(
            e.GetProperty("impl_id").GetInt32(), e.GetProperty("enum_name").GetString()!,
            e.GetProperty("side_table").GetString(), e.GetProperty("join_column").GetString())).ToList();
        using var relationships = typeof(ItemService).Assembly.GetManifestResourceStream(
            "MistModules.Items.Services.relationships.json")!;
        _relationships = JsonDocument.Parse(relationships);
    }

    public ItemDetail Load(long id)
    {
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var detail = Load(connection, transaction, id);
        transaction.Commit();
        return detail;
    }

    public string? GetIconFilename(object? iconId)
    {
        if (iconId is null) return null;
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT filename FROM icons WHERE id=$id";
        command.Parameters.AddWithValue("$id", iconId);
        return command.ExecuteScalar() as string;
    }

    private ItemDetail Load(SqliteConnection connection, SqliteTransaction transaction, long id, bool includeReferences = true)
    {
        var item = ReadRecord(connection, transaction, "items", "items", "id", id)
            ?? throw new InvalidOperationException($"Item {id} no longer exists.");
        var records = new List<ItemRecord> { item };
        var type = Types.FirstOrDefault(t => t.Id == Convert.ToInt32(item.Values["impl_id"]));
        if (type?.Table is { } table && type.JoinColumn is { } join)
        {
            var side = ReadRecord(connection, transaction, table, table, join, id);
            if (side is not null) records.Add(side);
        }
        foreach (var column in new[] { "name", "description" })
        {
            var schema = ReadColumns(connection, transaction, "localized_texts");
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT * FROM localized_texts WHERE tbl_name='items' AND tbl_column_name=$column AND idx=$id";
            command.Parameters.AddWithValue("$column", column);
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            var exists = reader.Read();
            var values = exists ? Values(reader) : schema.ToDictionary(c => c.Name, c =>
                c.Name switch { "id" => (object?)null, "idx" => id, "tbl_name" => "items",
                    "tbl_column_name" => column, _ => "" });
            if (exists && reader.Read())
                throw new InvalidOperationException($"Item {id} has duplicate localized {column} records.");
            records.Add(new ItemRecord("localized:" + column, "localized_texts", schema, values, exists));
        }
        var nameRecord = records.First(r => r.Key == "localized:name");
        var name = ItemField.Format(nameRecord.Values.GetValueOrDefault("en_us"));
        if (string.IsNullOrEmpty(name)) name = ItemField.Format(item.Values["name"]);
        return new ItemDetail(id, name, records,
            includeReferences ? ReadReferences(connection, transaction, records) : null,
            includeReferences ? ReadAssets(connection, transaction, records) : null);
    }

    public void Apply(ItemDetail original, IReadOnlyList<ItemChange> changes)
    {
        if (changes.Count == 0) return;
        using var connection = _database.OpenConnection(readOnly: false);
        using var transaction = connection.BeginTransaction();
        var current = Load(connection, transaction, original.Id, includeReferences: false);
        foreach (var record in original.Records)
        {
            var now = current.Records.FirstOrDefault(r => r.Key == record.Key);
            if (now is null || now.Exists != record.Exists || now.Values.Count != record.Values.Count
                || record.Values.Any(v => !now.Values.TryGetValue(v.Key, out var value) || !Equals(v.Value, value)))
                throw new InvalidOperationException("This item changed in another editor. Discard and reload before applying.");
        }
        foreach (var group in changes.GroupBy(c => c.RecordKey))
        {
            var record = current.Records.Single(r => r.Key == group.Key);
            var converted = new Dictionary<string, object?>();
            foreach (var change in group)
            {
                var column = record.Columns.Single(c => c.Name == change.Column);
                var field = new ItemField { Table = record.Table, RecordKey = record.Key, Column = column };
                if (field.IsReadOnly) throw new InvalidOperationException($"{column.Name} cannot be changed.");
                converted.Add(column.Name, ConvertValue(column, change.Value, record.Values[column.Name]));
            }
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            if (!record.Exists)
            {
                // Only missing localization records can be created by the details editor.
                if (record.Table != "localized_texts") throw new InvalidOperationException("The record is missing.");
                using var nextId = connection.CreateCommand();
                nextId.Transaction = transaction;
                nextId.CommandText = "SELECT COALESCE(MAX(id),0)+1 FROM localized_texts";
                var values = new Dictionary<string, object?>(record.Values) { ["id"] = nextId.ExecuteScalar() };
                foreach (var pair in converted) values[pair.Key] = pair.Value;
                var names = values.Keys.ToList();
                command.CommandText = $"INSERT INTO {Quote(record.Table)} ({string.Join(',', names.Select(Quote))}) "
                    + $"VALUES ({string.Join(',', names.Select((_, i) => "$v" + i))})";
                for (var i = 0; i < names.Count; i++)
                    command.Parameters.AddWithValue("$v" + i, values[names[i]] ?? DBNull.Value);
            }
            else
            {
                var names = converted.Keys.ToList();
                var keys = record.Columns.Where(c => c.PrimaryKey).ToList();
                if (keys.Count == 0) throw new InvalidOperationException("This table has no primary key.");
                command.CommandText = $"UPDATE {Quote(record.Table)} SET "
                    + string.Join(',', names.Select((n, i) => Quote(n) + "=$v" + i)) + " WHERE "
                    + string.Join(" AND ", keys.Select((k, i) => Quote(k.Name) + "=$k" + i));
                for (var i = 0; i < names.Count; i++)
                    command.Parameters.AddWithValue("$v" + i, converted[names[i]] ?? DBNull.Value);
                for (var i = 0; i < keys.Count; i++)
                    command.Parameters.AddWithValue("$k" + i, record.Values[keys[i].Name]!);
            }
            if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("The item record could not be saved.");
        }
        var editedNames = changes.Where(change =>
                (change.RecordKey == "items" && change.Column == "name")
                || (change.RecordKey == "localized:name" && change.Column == "en_us"))
            .Select(change => change.Value).ToList();
        MistCore.Db.Game.Editing.NameSynchronization.Apply(connection, transaction, "items", original.Id, editedNames);
        transaction.Commit();
    }

    private static object? ConvertValue(ItemColumn column, object? value, object? original)
    {
        if (value is null)
        {
            if (column.NotNull) throw new ArgumentException($"{column.Name} cannot be NULL.");
            return null;
        }
        var text = ItemField.Format(value);
        var type = column.Type.ToLowerInvariant();
        if (type.Contains("bool"))
        {
            var normalized = text.Trim().ToLowerInvariant();
            var boolean = normalized switch { "t" or "true" or "1" => true,
                "f" or "false" or "0" => false, _ => throw new ArgumentException($"{column.Name}: use t/f or true/false.") };
            return original is string ? (object)(boolean ? "t" : "f") : boolean ? 1L : 0L;
        }
        if (type.Contains("int"))
            return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer)
                ? integer : throw new ArgumentException($"{column.Name} must be a whole number.");
        if (type.Contains("float") || type.Contains("real") || type.Contains("double") || type.Contains("numeric"))
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
                ? number : throw new ArgumentException($"{column.Name} must be a number.");
        return text;
    }

    private static ItemRecord? ReadRecord(SqliteConnection connection, SqliteTransaction transaction,
        string key, string table, string column, long id)
    {
        var columns = ReadColumns(connection, transaction, table);
        if (columns.Count == 0) return null;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT * FROM {Quote(table)} WHERE {Quote(column)}=$id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var values = Values(reader);
        if (reader.Read()) throw new InvalidOperationException($"Multiple {table} records found for item {id}.");
        return new ItemRecord(key, table, columns, values);
    }

    private static List<ItemColumn> ReadColumns(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info({Quote(table)})";
        using var reader = command.ExecuteReader();
        var columns = new List<ItemColumn>();
        while (reader.Read()) columns.Add(new ItemColumn(reader.GetString(1), reader.GetString(2),
            reader.GetInt64(3) != 0, reader.GetInt64(5) != 0));
        return columns;
    }

    private static Dictionary<string, object?> Values(SqliteDataReader reader)
        => Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName,
            i => reader.IsDBNull(i) ? null : reader.GetValue(i));
    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
