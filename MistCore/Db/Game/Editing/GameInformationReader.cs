// Author: AAmistAI
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using MistCore.DataWindow;
using MistCore.Localisation;
using MistModules.Contracts;

namespace MistCore.Db.Game.Editing;

public sealed record EntityInformation(PinnedReference Reference, string Name, string? Icon, bool Exists,
    IReadOnlyDictionary<string, object?> Values);
public sealed record FieldPresentation(FieldDefinition Definition, IReadOnlyList<EnumOption> Options);

/// <summary>A read-only snapshot with bounded lifetime. Reloads never reuse stale names or enum values.</summary>
public sealed class GameInformationReader : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;
    private readonly Dictionary<string, HashSet<string>> _columns = [];
    private readonly GameLocalisation _localisation;
    private readonly Dictionary<PinnedReference, EntityInformation> _entities = [];
    private readonly Dictionary<string, IReadOnlyList<EnumOption>> _enums = [];
    public GameInformationReader(GameDatabase database)
    {
        _connection = database.OpenConnection();
        _localisation = database.Localisation;
        _transaction = _connection.BeginTransaction(deferred: true);
    }
    private static string Table(string name)
    {
        if (!Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z")) throw new ArgumentException(UiText.Get("Entities.InvalidInformationTableError"));
        return '"' + name + '"';
    }
    private SqliteCommand Command(string sql)
    {
        var cmd = _connection.CreateCommand(); cmd.Transaction = _transaction; cmd.CommandText = sql; return cmd;
    }
    public HashSet<string> Columns(string table)
    {
        if (_columns.TryGetValue(table, out var cached)) return cached;
        using var cmd = Command($"PRAGMA table_info({Table(table)})"); using var r = cmd.ExecuteReader();
        var result = new HashSet<string>(); while (r.Read()) result.Add(r.GetString(1));
        return _columns[table] = result;
    }
    public string? Translate(string table, long id, string column)
    {
        var columns = Columns("localized_texts");
        if (!columns.IsSupersetOf(["tbl_name", "tbl_column_name", "idx"])) return null;
        var display = _localisation.SqlAggregate(columns);
        using var cmd = Command($"SELECT {display} FROM localized_texts WHERE tbl_name=$table AND idx=$id AND tbl_column_name=$column");
        cmd.Parameters.AddWithValue("$table", table); cmd.Parameters.AddWithValue("$id", id); cmd.Parameters.AddWithValue("$column", column);
        return cmd.ExecuteScalar() as string;
    }
    public EntityInformation Resolve(PinnedReference reference)
    {
        if (_entities.TryGetValue(reference, out var cached)) return cached;
        var values = new Dictionary<string, object?>();
        if (Columns(reference.Table).Contains("id"))
        {
            using var cmd = Command($"SELECT * FROM {Table(reference.Table)} WHERE id=$id"); cmd.Parameters.AddWithValue("$id", reference.Id);
            using var r = cmd.ExecuteReader();
            if (r.Read()) for (var i = 0; i < r.FieldCount; i++) values[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
        }
        var exists = values.Count > 0;
        var name = exists ? Translate(reference.Table, reference.Id, "name") ?? EntityValue.Format(values.GetValueOrDefault("name")) : UiText.Get("Entities.MissingDefinitionLabel");
        if (string.IsNullOrWhiteSpace(name)) name = UiText.Get("Entities.UnnamedDefinitionLabel");
        string? icon = null;
        if (long.TryParse(EntityValue.Format(values.GetValueOrDefault("icon_id")), out var iconId) && iconId > 0 && Columns("icons").IsSupersetOf(["id", "filename"]))
        {
            using var cmd = Command("SELECT filename FROM icons WHERE id=$id"); cmd.Parameters.AddWithValue("$id", iconId); icon = cmd.ExecuteScalar() as string;
        }
        return _entities[reference] = new(reference, name, icon, exists, values);
    }
    public IReadOnlyList<EnumOption> EnumOptions(string table, IReadOnlyDictionary<long, string>? fallback = null)
    {
        if (!_enums.TryGetValue(table, out var options))
        {
            var result = new List<EnumOption>();
            if (Columns(table).IsSupersetOf(["id", "name"]))
            {
                using var cmd = Command($"SELECT id,name FROM {Table(table)} ORDER BY id"); using var r = cmd.ExecuteReader();
                while (r.Read()) result.Add(new(r.GetInt64(0), r.IsDBNull(1) ? UiText.Get("Entities.UnnamedDefinitionLabel") : Humanize(r.GetString(1))));
            }
            options = _enums[table] = result;
        }
        return options.Count > 0 ? options : fallback?.OrderBy(p => p.Key).Select(p => new EnumOption(p.Key, p.Value)).ToArray() ?? [];
    }
    public string EnumName(string table, long id, IReadOnlyDictionary<long, string>? fallback = null)
        => EnumOptions(table, fallback).FirstOrDefault(o => o.Id == id)?.Name ?? UiText.Format("Entities.UnknownEnumValueWithId", id);
    public static string FieldCaption(string name) => name switch
    {
        "level" => UiText.Get("Common.Level"),
        "description" => UiText.Get("Common.Description"),
        "desc" => UiText.Get("Entities.ShortDescriptionFieldLabel"),
        "npc_kind_id" => UiText.Get("Entities.NpcKindFieldLabel"),
        "npc_grade_id" => UiText.Get("Entities.NpcGradeFieldLabel"),
        "char_race_id" => UiText.Get("Entities.RaceIdFieldLabel"),
        "model_kind_id" => UiText.Get("Entities.ModelKindIdFieldLabel"),
        "faction_id" => UiText.Get("Entities.FactionIdFieldLabel"),
        "model" => UiText.Get("Entities.ModelFieldLabel"),
        "model_id" => UiText.Get("Entities.ModelIdFieldLabel"),
        "group_id" => UiText.Get("Entities.GroupIdFieldLabel"),
        _ => Humanize(name)
    };

    public static string Humanize(string name)
    {
        var text = Regex.Replace(name.Replace('_', ' '), "(?<=[a-z])(?=[A-Z])", " ");
        return text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }
    public void Dispose() { _transaction.Dispose(); _connection.Dispose(); }
}
