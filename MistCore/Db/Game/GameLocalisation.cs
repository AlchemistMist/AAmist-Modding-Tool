// Author: AAmistAI
using Microsoft.Data.Sqlite;

namespace MistCore.Db.Game;

/// <summary>Independent display and base-language choices for one game database session.</summary>
public sealed class GameLocalisation(string? preferredColumn, string? baseColumn = null)
{
    public const string English = "en_us";

    private static readonly string[] KnownColumns =
        [English, "de", "fr", "ko", "zh_cn", "ja", "ru", "zh_tw", "th", "ind", "en_sg", "pt", "es"];

    public string PreferredColumn { get; } = Normalize(preferredColumn);
    public string BaseColumn { get; } = Normalize(baseColumn);
    public static bool IsLanguageColumn(string? column) => KnownColumns.Contains(column);
    public static string Normalize(string? column) => IsLanguageColumn(column) ? column! : English;

    public static IReadOnlyList<string> AvailableColumns(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA table_info(localized_texts)";
        using var reader = command.ExecuteReader();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read()) columns.Add(reader.GetString(1));
        return KnownColumns.Where(columns.Contains).ToArray();
    }

    // The only identifiers put in SQL come from the allowlist and exist in this database.
    public string SqlAggregate(IReadOnlyCollection<string> available)
    {
        var parts = FallbackOrder().Where(available.Contains).Select(column => $"MAX(NULLIF(\"{column}\",''))").ToArray();
        return parts.Length switch { 0 => "NULL", 1 => parts[0], _ => $"COALESCE({string.Join(',', parts)})" };
    }

    public string? DisplayText(IEnumerable<IReadOnlyDictionary<string, object?>> records)
    {
        var rows = records.ToArray();
        foreach (var column in FallbackOrder())
        {
            var text = rows.Select(row => row.GetValueOrDefault(column) as string)
                .FirstOrDefault(value => !string.IsNullOrEmpty(value));
            if (text is not null) return text;
        }
        return null;
    }

    private IEnumerable<string> FallbackOrder()
    {
        yield return PreferredColumn;
        if (BaseColumn != PreferredColumn) yield return BaseColumn;
        if (English != PreferredColumn && English != BaseColumn) yield return English;
    }
}
