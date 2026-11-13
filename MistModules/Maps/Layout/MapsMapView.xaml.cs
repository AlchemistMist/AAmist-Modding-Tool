// Author: AAmistAI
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
                ? "No map DDS files found. Choose an extracted game folder or use Open DDS."
                : "Choose a map. Each instance keeps its own texture and zoom.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TextureStatus.Text = $"Could not scan the game folder: {ex.Message}";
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
        TextureStatus.Text = $"Loading {Path.GetFileName(path)}...";
        try
        {
            var image = await Task.Run(() => _catalog.Load(path));
            if (_disposed || version != _loadVersion) return;
            Viewport.SetTexture(image);
            _loadedPath = path;
            TextureStatus.Text = $"{path} | {image.Width} x {image.Height} | {image.MipLevels.Count + 1} stored mip levels";
            UpdateZoomStatus();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (_disposed || version != _loadVersion) return;
            // Keep the previous successful texture available when a file fails.
            TextureStatus.Text = $"Could not load DDS: {ex.Message}" +
                (_loadedPath is null ? "" : $" | Still showing {Path.GetFileName(_loadedPath)}");
        }
    }

    private async void OpenDds_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Open map DDS", Filter = "DDS textures (*.dds)|*.dds" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            MapSelector.SelectedItem = null;
            await LoadTextureAsync(dialog.FileName);
        }
    }

    private void GameFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose extracted game folder" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        ++_loadVersion;
        _catalog = new MapTextureCatalog(dialog.FolderName);
        RefreshMaps();
    }

    private void Fit_Click(object sender, RoutedEventArgs e) => Viewport.Fit();

    private void UpdateZoomStatus()
        => ZoomStatus.Text = $"Zoom {Viewport.CurrentZoom:P0} | Mip {Viewport.CurrentMipLevel} | Wheel to zoom. Drag to pan.";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ++_loadVersion;
        Viewport.Dispose();
    }
}
