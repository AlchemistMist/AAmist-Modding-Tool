// Author: AAmistAI
using System.Collections.Concurrent;

namespace MistCore.Data.Imaging;

/// <summary>Loads DDS icons from extracted game assets. Cache stays bounded across searches.</summary>
public sealed class IconLoader
{
    private readonly string[] _roots;
    private readonly ConcurrentDictionary<string, Lazy<DdsImage?>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> _order = new();
    private const int CacheLimit = 512;

    public IconLoader(params string[] gameRoots)
        => _roots = gameRoots.Select(Path.GetFullPath).ToArray();

    public DdsImage? Load(string? filename)
    {
        if (string.IsNullOrWhiteSpace(filename)) return Cached("_bad.dds");
        return LoadExact(filename) ?? Cached("_bad.dds");
    }

    /// <summary>Loads the requested image without substituting the missing-icon placeholder.</summary>
    public DdsImage? LoadExact(string? filename) => string.IsNullOrWhiteSpace(filename) ? null : Cached(filename);

    private DdsImage? Cached(string filename)
    {
        var entry = _cache.GetOrAdd(filename, key =>
        {
            _order.Enqueue(key);
            return new Lazy<DdsImage?>(() => Read(key));
        });
        while (_cache.Count > CacheLimit && _order.TryDequeue(out var key)) _cache.TryRemove(key, out _);
        return entry.Value;
    }

    private DdsImage? Read(string filename)
    {
        try
        {
            if (Path.IsPathRooted(filename)) return null;
            foreach (var root in _roots)
            {
                var directory = Path.GetFullPath(Path.Combine(root, "ui", "icon")) + Path.DirectorySeparatorChar;
                var path = Path.GetFullPath(Path.Combine(directory, filename.Replace('/', Path.DirectorySeparatorChar)));
                if (!path.StartsWith(directory, StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(path)) return DdsLoader.Load(path);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Missing or corrupt assets must not prevent browsing items.
        }
        return null;
    }
}
