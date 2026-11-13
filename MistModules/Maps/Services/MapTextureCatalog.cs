// Author: AAmistAI
using System.IO;
using MistCore.Data.Imaging;

namespace MistModules.Maps.Services;

public sealed record MapTextureEntry(string Name, string FilePath);

/// <summary>Finds original map DDS assets without creating converted files or reading the database.</summary>
public sealed class MapTextureCatalog
{
    private readonly string[] _roots;

    public MapTextureCatalog(params string[] gameRoots)
        => _roots = gameRoots.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public IReadOnlyList<MapTextureEntry> FindMaps()
    {
        var maps = new Dictionary<string, MapTextureEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in _roots)
        {
            var resources = Path.Combine(root, "ui", "map", "map_resources");
            if (Directory.Exists(resources))
                foreach (var folder in Directory.EnumerateDirectories(resources))
                {
                    var name = Path.GetFileName(folder);
                    var path = FirstFile(Path.Combine(folder, "en_us", "world.dds"), Path.Combine(folder, "world.dds"));
                    if (path is not null) maps.TryAdd(name, new(name, path));
                }
            // Earlier clients store map images in a flat world directory.
            var world = Path.Combine(root, "ui", "map", "world");
            foreach (var directory in new[] { Path.Combine(world, "en_us"), world })
                if (Directory.Exists(directory))
                    foreach (var file in Directory.EnumerateFiles(directory, "*.dds"))
                    {
                        var name = Path.GetFileNameWithoutExtension(file);
                        maps.TryAdd(name, new(name, file));
                    }
        }
        return maps.Values.OrderBy(m => m.Name != "main_world")
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public DdsImage Load(string filePath) => DdsLoader.Load(filePath);

    private static string? FirstFile(params string[] paths) => paths.FirstOrDefault(File.Exists);
}
