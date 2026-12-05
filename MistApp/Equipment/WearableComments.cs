// Author: AAmistAI
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MistApp.Equipment;

internal sealed class WearableComments
{
    private readonly Dictionary<string, EquipmentComment> subjects = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> families = new(StringComparer.OrdinalIgnoreCase);
    internal static WearableComments Read(string? appDatabase)
    {
        var result = new WearableComments();
        if (appDatabase is null || !File.Exists(appDatabase)) return result;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = appDatabase,
            Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT name FROM sqlite_master WHERE name IN ('equipment_annotations','equipment_baseline')";
        var tables = new HashSet<string>();
        using (var reader = query.ExecuteReader()) while (reader.Read()) tables.Add(reader.GetString(0));
        if (!tables.Contains("equipment_annotations")) return result;
        query.CommandText = "SELECT subject_key,note,action FROM equipment_annotations";
        using (var reader = query.ExecuteReader()) while (reader.Read())
            result.subjects[reader.GetString(0)] = new(reader.GetString(1), reader.GetString(2));
        if (!tables.Contains("equipment_baseline") || !result.subjects.Keys.Any(key => key.StartsWith("family:", StringComparison.OrdinalIgnoreCase))) return result;
        query.CommandText = "SELECT b.row_id,b.source_parts FROM equipment_baseline b JOIN equipment_annotations a ON a.subject_key='family:'||b.row_id";
        using (var reader = query.ExecuteReader()) while (reader.Read())
        {
            using var parts = JsonDocument.Parse(reader.GetString(1));
            if (parts.RootElement.ValueKind != JsonValueKind.Object) continue;
            foreach (var cell in parts.RootElement.EnumerateObject())
                if (cell.Value.ValueKind == JsonValueKind.Object && cell.Value.TryGetProperty("parts", out var entries) && entries.ValueKind == JsonValueKind.Array)
                    foreach (var part in entries.EnumerateArray())
                        if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("cdf", out var path) && path.ValueKind == JsonValueKind.String && path.GetString() is { } cdf)
                            result.families.TryAdd(Normalize(cdf), "family:" + reader.GetString(0));
        }
        return result;
    }

    internal EquipmentComment? Piece(string cdf, string gender) => subjects.Count == 0 ? null
        : subjects.GetValueOrDefault("asset:" + EquipmentAssetPlanning.GenderId(cdf, gender))
          ?? subjects.GetValueOrDefault("asset:" + EquipmentAssetPlanning.Id(cdf));

    internal EquipmentComment[] Family(string id, IEnumerable<string> paths) => subjects.Count == 0 ? [] : paths
        .Select(path => families.GetValueOrDefault(Normalize(path))).OfType<string>().Append("family:" + id)
        .Distinct(StringComparer.OrdinalIgnoreCase).Select(key => subjects.GetValueOrDefault(key)).OfType<EquipmentComment>().Distinct().ToArray();

    private static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');
}
