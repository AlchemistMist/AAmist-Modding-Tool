// Author: AAmistAI
using System.IO;
using System.Windows;
using Microsoft.Data.Sqlite;
using MistUi.MapViewport;

namespace MistModules.Maps.Services;

public sealed record MainWorldMapResult(WorldMapScene Scene, string WorldXmlPath, string DatabasePath, IReadOnlyList<string> Warnings)
{
    public MainWorldDefinition? WorldDefinition { get; init; }
}

/// <summary>Builds placements from DB rectangles and masks from main_world XML sector ownership.</summary>
public sealed class MainWorldMapService(string preferredDatabase, params string[] gameRoots)
{
    private readonly string[] _roots = gameRoots.Select(Path.GetFullPath).ToArray();
    public string PreferredDatabase { get; } = preferredDatabase;
    public string GameRoot => _roots.FirstOrDefault() ?? "";

    public MainWorldMapService WithDatabase(string path) => new(path, _roots);
    public MainWorldMapService WithGameRoot(string path) => new(PreferredDatabase,
        new[] { Path.GetFullPath(path) }.Concat(_roots.Where(r => !r.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))).ToArray());

    public MainWorldMapResult Load(CancellationToken cancellationToken = default)
    {
        var xmlPath = _roots.Take(1).Select(r => Path.Combine(r, "worlds", "main_world", "world.xml"))
            .Concat(_roots.Select(r => Path.Combine(r, "world_map_layers", "main_world", "world.xml")))
            .Concat(_roots.Skip(1).Select(r => Path.Combine(r, "worlds", "main_world", "world.xml")))
            .FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("main_world/world.xml was not found. Choose the extracted game folder.");
        using var xml = File.OpenRead(xmlPath);
        var world = MainWorldDefinition.Read(xml);
        cancellationToken.ThrowIfCancellationRequested();
        var database = new[] { PreferredDatabase }.Concat(_roots.Select(r => Path.Combine(r, "db", "compact.sqlite3")))
            .FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("A game database is required for map image positions.");
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ConnectionString);
        connection.Open();
        var warnings = new List<string>();
        var byZone = new Dictionary<int, (long Group, long Continent)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT z.zone_key, z.group_id, g.target_id FROM zones z JOIN zone_groups g ON g.id=z.group_id ORDER BY z.id";
            using var rows = command.ExecuteReader();
            while (rows.Read()) if (!rows.IsDBNull(0) && !rows.IsDBNull(1))
                byZone.TryAdd(rows.GetInt32(0), (rows.GetInt64(1), rows.IsDBNull(2) ? 0 : rows.GetInt64(2)));
        }
        var groupSectors = new Dictionary<long, HashSet<(int X, int Y)>>();
        var continentSectors = new Dictionary<long, HashSet<(int X, int Y)>>();
        foreach (var zone in world.Zones)
        {
            if (!byZone.TryGetValue(zone.ZoneKey, out var mapping))
            {
                warnings.Add($"XML zone {zone.ZoneKey} has no database group mapping.");
                continue;
            }
            Add(groupSectors, mapping.Group, zone.Sectors);
            Add(continentSectors, mapping.Continent, zone.Sectors);
        }
        var worldMaps = new List<WorldMapImage>();
        var continents = new List<WorldMapImage>();
        var zones = new List<WorldMapImage>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT mr.folder_name, wg.name, wg.id, wg.x, wg.y, wg.w, wg.h
                FROM map_resources mr JOIN world_groups wg ON wg.id=mr.map_target_id
                WHERE mr.map_target_type='WorldGroup' AND COALESCE(mr.folder_name,'')<>''
                  AND wg.w>0 AND wg.h>0
                  AND (wg.name='main_world' OR (wg.map_target_type='WorldGroup' AND wg.map_target_id=(SELECT id FROM world_groups WHERE name='main_world')))
                ORDER BY mr.id
                """;
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                var bounds = Bounds(rows, 3);
                if (rows.GetString(1) == "main_world")
                    AddImage(worldMaps, rows.GetString(0), bounds, null, warnings);
                else if (continentSectors.TryGetValue(rows.GetInt64(2), out var sectors) && sectors.Count > 0)
                {
                    var mask = MainWorldDefinition.BuildMask(sectors);
                    AddImage(continents, rows.GetString(0), bounds, mask, warnings);
                }
                else warnings.Add($"Continent {rows.GetString(0)} has no XML ownership mask.");
            }
        }
        using (var command = connection.CreateCommand())
        {
            // enable is a client UI flag; disabled Auroria maps are still useful in a modding tool.
            command.CommandText = """
                SELECT mr.folder_name, g.id, g.x, g.y, g.w, g.h
                FROM map_resources mr JOIN zone_groups g ON g.id=mr.map_target_id
                WHERE mr.map_target_type='ZoneGroup' AND COALESCE(mr.folder_name,'')<>'' AND g.w>0 AND g.h>0
                ORDER BY mr.id
                """;
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (groupSectors.TryGetValue(rows.GetInt64(1), out var sectors) && sectors.Count > 0)
                {
                    var mask = MainWorldDefinition.BuildMask(sectors);
                    AddImage(zones, rows.GetString(0), Bounds(rows, 2), mask, warnings);
                }
            }
        }
        return new(new(world.Bounds, MainWorldDefinition.CellSize,
            [new("World map", worldMaps), new("Continent maps", continents), new("Zone maps", zones),
                .. MainWorldCellLayers.Load(world, _roots, warnings, cancellationToken)]), xmlPath, database, warnings)
            { WorldDefinition = world };
    }

    private void AddImage(List<WorldMapImage> images, string folder, Rect bounds, IReadOnlyList<Rect>? mask, List<string> warnings)
    {
        if (mask is { Count: > 0 })
        {
            var area = mask.Sum(r => r.Width * r.Height);
            var overlap = mask.Select(r => Rect.Intersect(r, bounds)).Where(r => !r.IsEmpty).Sum(r => r.Width * r.Height);
            if (overlap / area < 0.5) warnings.Add($"Map {folder}: database image bounds cover only {overlap / area:P0} of XML ownership. Check the selected map database.");
            if (overlap == 0) return;
        }
        foreach (var root in _roots)
        {
            var basePath = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
            foreach (var relative in new[] { $"ui/map/map_resources/{folder}/en_us/world.dds", $"ui/map/map_resources/{folder}/world.dds",
                $"ui/map/world/en_us/{folder}.dds", $"ui/map/world/{folder}.dds" })
            {
                var path = Path.GetFullPath(Path.Combine(root, relative));
                if (!path.StartsWith(basePath, StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) continue;
                images.Add(new(folder, path, bounds, mask));
                return;
            }
        }
        warnings.Add($"Map DDS missing: {folder}");
    }

    private static Rect Bounds(SqliteDataReader reader, int offset)
    {
        var x = reader.GetDouble(offset); var y = reader.GetDouble(offset + 1);
        var w = reader.GetDouble(offset + 2); var h = reader.GetDouble(offset + 3);
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) || !double.IsFinite(h) || w <= 0 || h <= 0)
            throw new InvalidDataException("A map rectangle has invalid coordinates.");
        return new(x, y, w, h);
    }

    private static void Add(Dictionary<long, HashSet<(int X, int Y)>> masks, long id, IEnumerable<(int X, int Y)> sectors)
    {
        if (!masks.TryGetValue(id, out var owned)) masks[id] = owned = [];
        owned.UnionWith(sectors);
    }
}
