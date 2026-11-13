// Author: AAmistAI
using System.IO;
using System.Windows.Media.Imaging;
using MistCore.Data.Assets;

namespace MistModules.Items.Services;

/// <summary>Shared image resolver for equipment previews and relationship rows.</summary>
public sealed class EquipmentImages
{
    public static EquipmentImages Default { get; } = new(Path.Combine(AppContext.BaseDirectory, "Mist_game_data", "icons-3d", "equipment"));
    private readonly string _root;
    private Dictionary<string, string>? _files;
    public EquipmentImages(string root) => _root = root;
    public BitmapSource? Load(string asset, bool female, bool back)
    {
        _files ??= Directory.Exists(_root) ? Directory.EnumerateFiles(_root, "*.png", SearchOption.AllDirectories)
            .GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key!, g => g.Order(StringComparer.OrdinalIgnoreCase).First(), StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
        var key = AssetRelations.AssetName(asset) + (female ? "_f" : "_m") + (back ? "_b" : "");
        if (!_files.TryGetValue(key, out var path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 360;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or System.IO.FileFormatException) { return null; }
    }
}
