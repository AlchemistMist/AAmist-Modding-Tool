// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MistApp.Equipment;

internal sealed record WeaponThumbnail(string? Path, string[] Warnings);

internal static partial class WeaponThumbnailCache
{
    private const string Manifest = "thumbnail-manifest.json";
    private static readonly HashSet<string> ArmourSlots = new(StringComparer.OrdinalIgnoreCase)
        { "ar", "hm", "gv", "pt", "bo", "bt", "cp", "sh", "ac", "eb" };

    internal static Dictionary<string, WeaponThumbnail> ReadImages(string root)
    {
        var images = new Dictionary<string, WeaponThumbnail>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var path = Path.Combine(root, Manifest);
            if (!File.Exists(path)) return images;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                if (!Hash().IsMatch(entry.Name) || !entry.Value.TryGetProperty("status", out var status)) continue;
                var relative = "images/" + entry.Name + ".png";
                var image = status.GetString() is ("rendered" or "partial") && entry.Value.GetProperty("image").GetString() == relative
                    ? SafeCacheFile(root, relative) : null;
                images[entry.Name] = new(image, entry.Value.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()!).ToArray());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) { }
        return images;
    }

    internal static int PruneUnreferencedEquipmentImages(string root)
    {
        var manifest = Path.Combine(root, Manifest);
        var images = Path.Combine(root, "images");
        if (!File.Exists(manifest) || !Directory.Exists(images) || IsReparse(root) || IsReparse(images) || IsReparse(manifest)) return 0;
        using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
        var keep = doc.RootElement.EnumerateObject().Select(p => p.Value.GetProperty("image").GetString())
            .Where(p => !string.IsNullOrEmpty(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (keep.Count == 0) return 0; // A missing/reset manifest must not authorize a wholesale purge.
        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(images, "*.png"))
        {
            if (!Hash().IsMatch(Path.GetFileNameWithoutExtension(file)) ||
                keep.Contains("images/" + Path.GetFileName(file)) || IsReparse(file)) continue;
            File.Delete(file);
            removed++;
        }
        return removed;
    }

    internal static int Prune(string root, JsonElement catalogue, bool armour)
    {
        var live = catalogue.GetProperty("families").EnumerateArray().SelectMany(f => f.GetProperty("entries").EnumerateArray())
            .SelectMany(e => e.GetProperty("cells").EnumerateObject()).Select(c => c.Value)
            .ToDictionary(c => c.GetProperty("jobKey").GetString()!, c =>
                armour ? c.GetProperty("publishedImage").GetString()! : "images/" + c.GetProperty("jobKey").GetString() + ".png");
        if (live.Count == 0) throw new InvalidOperationException(UiText.Format("Equipment.WeaponBrowser.NoLiveModelsToPruneError", root));
        if (IsReparse(root) || IsReparse(Path.GetDirectoryName(root)!)) throw new IOException(UiText.Format("Equipment.WeaponBrowser.ThumbnailCacheIsLinkError", root));

        var path = Path.Combine(root, Manifest);
        if (IsReparse(path)) throw new IOException(UiText.Format("Equipment.WeaponBrowser.ThumbnailManifestIsLinkError", path));
        var manifest = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : new JsonObject();
        var keep = live.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stale = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, record) in manifest.ToArray())
        {
            var image = record?["image"]?.GetValue<string>();
            if (live.TryGetValue(key, out var active) && (string.IsNullOrEmpty(image) ||
                active.Equals(image, StringComparison.OrdinalIgnoreCase))) continue;
            if (!string.IsNullOrEmpty(image) && !keep.Contains(image)) stale.Add(image);
            manifest.Remove(key);
        }
        // Hash filenames in the private worker output folder can be left behind by a stopped run.
        var imageRoot = Path.Combine(root, "images");
        if (Directory.Exists(imageRoot) && !IsReparse(imageRoot))
        {
            foreach (var file in Directory.EnumerateFiles(imageRoot, "*.png"))
            {
                var name = Path.GetFileName(file);
                var relative = "images/" + name;
                if ((Hash().IsMatch(Path.GetFileNameWithoutExtension(name)) && !keep.Contains(relative)) ||
                    (name.EndsWith(".tmp.png", StringComparison.OrdinalIgnoreCase) && Hash().IsMatch(name[..^8])))
                    stale.Add(relative);
            }
        }
        var removed = 0;
        foreach (var image in stale)
        {
            var parts = image.Split('/');
            if (parts.Length != 2 || !parts[1].EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
            var file = parts[0] == "images" && (Hash().IsMatch(Path.GetFileNameWithoutExtension(parts[1])) ||
                (parts[1].EndsWith(".tmp.png", StringComparison.OrdinalIgnoreCase) && Hash().IsMatch(parts[1][..^8]))) ||
                armour && ArmourSlots.Contains(parts[0]);
            if (!file || SafeCacheFile(root, image) is not { } target || !File.Exists(target)) continue;
            File.Delete(target);
            removed++;
        }
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, manifest.ToJsonString());
        File.Move(temporary, path, overwrite: true);
        return removed;
    }

    private static string? SafeCacheFile(string root, string relative)
    {
        var parts = relative.Split('/');
        if (parts.Length != 2 || parts.Any(p => p.Length == 0 || p is "." or ".." ||
            p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return null;
        var directory = Path.Combine(root, parts[0]);
        var file = Path.Combine(directory, parts[1]);
        return IsReparse(Path.GetDirectoryName(root)!) || IsReparse(root) || IsReparse(directory) || IsReparse(file) ? null : file;
    }

    private static bool IsReparse(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Hash();
}
