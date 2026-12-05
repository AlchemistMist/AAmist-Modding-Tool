// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Windows;
using MistUi.MapViewport;

namespace MistModules.Maps.Services;

public static partial class MainWorldCellLayers
{
    public static IReadOnlyList<WorldMapLayer> Load(MainWorldDefinition world, IEnumerable<string> roots,
        List<string> warnings, CancellationToken token = default)
    {
        var layers = new List<WorldMapLayer>();
        var rootList = roots.ToArray();
        var preferCtc = rootList.Any(r => HasGeneratedCtc(Path.Combine(r, "world_map_layers", "main_world", "generation_manifest.json")));
        foreach (var (folder, name, suffix, visible) in new[]
        {
            ("tiled_ready", "Tiled terrain", "", true),
            ("ctc_cells", "Terrain colour", "", false),
            ("heightmap", "Heightmap", "_hmap", false),
            ("height_shadow", "Height shadow", "_hslope", false),
            ("material_cells", "Materials", "_mat_colour", false),
            ("contour_cells", "Contours", "_contour", false)
        })
        {
            var images = new List<WorldMapImage>();
            var seen = new HashSet<(int, int)>();
            foreach (var root in rootList)
            {
                var directory = Path.Combine(root, "world_map_layers", "main_world", folder);
                if (!Directory.Exists(directory)) continue;
                foreach (var path in Directory.EnumerateFiles(directory, "*.dds").Order(StringComparer.OrdinalIgnoreCase))
                {
                    token.ThrowIfCancellationRequested();
                    var match = CellName().Match(Path.GetFileNameWithoutExtension(path));
                    if (!match.Success || match.Groups[3].Value != suffix ||
                        (folder == "tiled_ready") != Path.GetFileName(path).StartsWith("main_world_", StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add(UiText.Format("Maps.UnknownCellDdsFormat", path));
                        continue;
                    }
                    var x = int.Parse(match.Groups[1].Value);
                    var y = int.Parse(match.Groups[2].Value);
                    if (x >= world.CellXCount || y >= world.CellYCount)
                    {
                        warnings.Add(UiText.Format("Maps.CellDdsOutsideGridFormat", path));
                        continue;
                    }
                    if (!seen.Add((x, y))) continue;
                    images.Add(new($"{name} {x},{y}", path,
                        new Rect(x * (double)MainWorldDefinition.CellSize, y * (double)MainWorldDefinition.CellSize,
                            MainWorldDefinition.CellSize, MainWorldDefinition.CellSize), null));
                }
            }
            if (images.Count > 0) layers.Add(new(name, images)
                { IsVisible = folder == "ctc_cells" ? preferCtc : folder == "tiled_ready" ? !preferCtc : visible });
        }
        return layers;
    }

    private static bool HasGeneratedCtc(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.GetProperty("completed").GetBoolean() &&
                document.RootElement.GetProperty("counts").TryGetProperty("ctc_cells", out var count) && count.GetInt32() > 0;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    [GeneratedRegex(@"^(?:main_world_)?(\d{3})_(\d{3})(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex CellName();
}
