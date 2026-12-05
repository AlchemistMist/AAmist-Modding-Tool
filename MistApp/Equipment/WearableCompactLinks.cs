// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;

namespace MistApp.Equipment;

public sealed record WearableCompactRow(long Id, long? ModelId);
public sealed record WearableCompactLink(string Status, long? PrimaryId, long[] SecondaryIds, WearableCompactRow[] Rows);

internal sealed class WearableCompactLinks(GameDatabase? database)
{
    private static readonly Dictionary<string, long> PrimaryModels = new()
    {
        ["nu_m"] = 10, ["nu_f"] = 11, ["fa_f"] = 13, ["dw_m"] = 14, ["dw_f"] = 15,
        ["el_m"] = 16, ["el_f"] = 17, ["ha_m"] = 18, ["ha_f"] = 19,
        ["fe_m"] = 20, ["fe_f"] = 21, ["wa_m"] = 24, ["wa_f"] = 25
    };
    private static readonly Dictionary<string, long> AlternateModels = new() { ["dw_m"] = 1886, ["nu_f"] = 3193 };
    private Dictionary<string, WearableCompactRow[]>? rows;
    public IReadOnlyDictionary<string, WearableCompactRow[]> Paths => rows ?? Empty;
    private static readonly Dictionary<string, WearableCompactRow[]> Empty = new(StringComparer.OrdinalIgnoreCase);
    public bool Available => rows != null;

    public void Refresh()
    {
        rows = null;
        if (database?.IsOpen != true) return;
        try
        {
            using var connection = database.OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT id, model_id, path FROM item_assets WHERE path LIKE '%.cdf' ORDER BY id";
            using var reader = command.ExecuteReader();
            var paths = new Dictionary<string, List<WearableCompactRow>>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
            {
                var path = reader.GetString(2).Replace('\\', '/');
                if (!path.StartsWith("objects/characters/wearables/", StringComparison.OrdinalIgnoreCase)) continue;
                if (!paths.TryGetValue(path, out var values)) paths.Add(path, values = []);
                values.Add(new(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1)));
            }
            rows = paths.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
        }
        catch (SqliteException) { /* The file inventory does not require Compact. */ }
    }

    public WearableCompactLink Find(string path, string context, long? manualPrimary = null, long[]? manualSecondary = null)
    {
        if (rows == null) return new("unavailable", null, [], []);
        if (!rows.TryGetValue(path, out var matches)) return new("unlinked", null, [], []);
        var known = PrimaryModels.TryGetValue(context, out var expected);
        var secondary = matches.Where(row => manualSecondary?.Contains(row.Id) == true).Select(row => row.Id).ToHashSet();
        if (known && AlternateModels.TryGetValue(context, out var alternate) &&
            matches.Count(row => row.ModelId == alternate) == 1 && matches.Any(row => row.ModelId == expected))
            secondary.Add(matches.Single(row => row.ModelId == alternate).Id);
        var candidate = matches.Where(row => !secondary.Contains(row.Id) && (!known || row.ModelId == expected)).ToArray();
        var primary = matches.Any(row => row.Id == manualPrimary) ? manualPrimary
            : context.Length > 0 && candidate.Length == 1 && secondary.Count == matches.Length - 1 ? candidate[0].Id : (long?)null;
        if (primary.HasValue) secondary.Remove(primary.Value);
        return new(primary.HasValue && secondary.Count == matches.Length - 1 ? "linked" : "needs review",
            primary, secondary.Order().ToArray(), matches);
    }
}
