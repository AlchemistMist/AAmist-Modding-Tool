// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MistModules.Maps.Services;

namespace MistModules.Maps.Layout;

/// <summary>Module-owned controls. The shared viewport owns the camera and DDS mip rendering.</summary>
public partial class MapsMapView : UserControl, IDisposable
{
    private MapTextureCatalog _catalog;
    private int _loadVersion;
    private bool _disposed;
    private string? _loadedPath;

    public MapsMapView(MapTextureCatalog catalog)
    {
        InitializeComponent();
        _catalog = catalog;
        Viewport.ViewportChanged += (_, _) => UpdateZoomStatus();
        RefreshMaps();
    }

    private void RefreshMaps()
    {
        try
        {
            MapSelector.ItemsSource = _catalog.FindMaps();
            TextureStatus.Text = MapSelector.Items.Count == 0
                ? UiText.Get("Maps.NoMapDdsFoundStatus")
                : UiText.Get("Maps.PickMapTextureWithZoomHint");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TextureStatus.Text = UiText.Format("Maps.ScanMapFolderFailedFormat", ex.Message);
        }
    }

    private async void MapSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MapSelector.SelectedItem is MapTextureEntry entry) await LoadTextureAsync(entry.FilePath);
    }

    private async Task LoadTextureAsync(string path)
    {
        if (_disposed) return;
        var version = ++_loadVersion;
        TextureStatus.Text = UiText.Format("Maps.LoadingMapDdsFormat", Path.GetFileName(path));
        try
        {
            var image = await Task.Run(() => _catalog.Load(path));
            if (_disposed || version != _loadVersion) return;
            Viewport.SetTexture(image);
            _loadedPath = path;
            TextureStatus.Text = UiText.Format("Maps.LoadedMapDdsInfoFormat", path, image.Width, image.Height, image.MipLevels.Count + 1);
            UpdateZoomStatus();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (_disposed || version != _loadVersion) return;
            // Keep the previous successful texture available when a file fails.
            TextureStatus.Text = UiText.Format("Maps.LoadMapDdsFailedFormat", ex.Message) +
                (_loadedPath is null ? "" : " | " + UiText.Format("Maps.StillShowingMapDdsFormat", Path.GetFileName(_loadedPath)));
        }
    }

    private async void OpenDds_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = UiText.Get("Maps.OpenMapDdsDialogTitle"), Filter = UiText.Get("Maps.DdsFileFilter") };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            MapSelector.SelectedItem = null;
            await LoadTextureAsync(dialog.FileName);
        }
    }

    private void GameFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = UiText.Get("Maps.ChooseExtractedGameFolderDialogTitle") };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        ++_loadVersion;
        _catalog = new MapTextureCatalog(dialog.FolderName);
        RefreshMaps();
    }

    private void Fit_Click(object sender, RoutedEventArgs e) => Viewport.Fit();

    private void UpdateZoomStatus()
        => ZoomStatus.Text = UiText.Format("Maps.TextureZoomMipStatusFormat", Viewport.CurrentZoom, Viewport.CurrentMipLevel, UiText.Get("Maps.WheelZoomDragPanHint"));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ++_loadVersion;
        Viewport.Dispose();
    }
}
