// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistUi.Blender;
using MistUi.MapViewport;

namespace MistApp.Equipment;

public sealed partial class SetPreviewWindow
{
    private BlenderSessionLease? textureLease;
    private Task<WearableTextureMap[]>? currentMaps;
    private string? currentMapCdf;
    private int latestUvTicket;

    private async Task HandleTextureAsync(string kind, JsonElement message)
    {
        var request = message.GetProperty("requestId").GetInt32();
        try
        {
            var cdf = message.GetProperty("cdf").GetString() ?? "";
            if (kind == "textureMaps")
            {
                currentMapCdf = cdf;
                latestUvTicket++;
                var maps = currentMaps = Task.Run(() => live.HasPreviewableCdf(cdf)
                    ? WearableDependencyIndex.TextureMaps(live.GameRoot, cdf) : []);
                Post(new { kind, requestId = request, maps = await maps });
                return;
            }
            if (currentMaps == null || !string.Equals(currentMapCdf, cdf, StringComparison.OrdinalIgnoreCase)) return;
            var path = message.GetProperty("path").GetString();
            var map = (await currentMaps).FirstOrDefault(option => string.Equals(option.Path, path, StringComparison.OrdinalIgnoreCase));
            if (closed || !string.Equals(currentMapCdf, cdf, StringComparison.OrdinalIgnoreCase)) return;
            if (map == null) throw new InvalidOperationException(UiText.Get("Equipment.TextureReview.SelectCurrentCdfMapError"));
            if (kind == "textureImage")
            {
                var image = await Task.Run(() => ReadTexture(map.Path));
                Post(new { kind, requestId = request, image });
                return;
            }
            var uvTicket = ++latestUvTicket;
            var exe = blenderExecutable ?? BlenderExecutablePicker.SelectExecutable();
            if (exe == null) throw new InvalidOperationException(UiText.Get("Equipment.AssetBrowser.NoBlenderExecutableSelected"));
            textureLease ??= blenderSessions.Acquire();
            var result = await textureLease.Session.ReadUvsAsync(exe, live.GameRoot, cdf, map.Path, excludeSkin: false, excludeCut: false);
            if (uvTicket == latestUvTicket)
                Post(new { kind, requestId = request, edges = result.GetProperty("edges") });
        }
        catch (Exception error)
        { Post(new { kind, requestId = request, error = error.Message }); }
    }

    private string ReadTexture(string relative)
    {
        var absolute = Path.GetFullPath(Path.Combine(live.GameRoot, relative));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(live.GameRoot));
        if (!absolute.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException(UiText.Get("Equipment.AssetBrowser.TextureOutsideGameFolderError"));
        const int max = 1024;
        BitmapSource image;
        if (Path.GetExtension(absolute).Equals(".dds", StringComparison.OrdinalIgnoreCase))
            image = DdsBitmap.Create(DdsLoader.Load(absolute, max));
        else
        {
            using var input = File.OpenRead(absolute);
            var decoded = new BitmapImage();
            decoded.BeginInit();
            decoded.CacheOption = BitmapCacheOption.OnLoad;
            decoded.DecodePixelWidth = max;
            decoded.StreamSource = input;
            decoded.EndInit();
            image = decoded;
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var png = new MemoryStream();
        encoder.Save(png);
        return "data:image/png;base64," + Convert.ToBase64String(png.ToArray());
    }
}
