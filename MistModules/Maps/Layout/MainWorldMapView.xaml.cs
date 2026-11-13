// Author: AAmistAI
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MistModules.Maps.Services;

namespace MistModules.Maps.Layout;

public partial class MainWorldMapView : UserControl, IDisposable
{
    private MainWorldMapService _service;
    private CancellationTokenSource? _load;
    private MainWorldMapResult? _result;
    private bool _started;
    private bool _disposed;
    private readonly MainWorldLayerGenerator _generator;

    public MainWorldMapView(MainWorldMapService service, MainWorldLayerGenerator? generator = null)
    {
        InitializeComponent();
        _service = service;
        _generator = generator ?? new MainWorldLayerGenerator(
            Path.Combine(AppContext.BaseDirectory, "Mist_game_data", "world_map_layers", "main_world"),
            Path.Combine(AppContext.BaseDirectory, "MapGenerator"));
        Loaded += async (_, _) => { if (_started || _disposed) return; _started = true; await ReloadAsync(); };
        Viewport.ViewportChanged += (_, _) => UpdateCameraStatus();
    }

    public async Task ReloadAsync()
    {
        if (_disposed) return;
        _load?.Cancel(); _load?.Dispose();
        var load = _load = new CancellationTokenSource();
        var token = load.Token;
        var settings = LayerList.Items.OfType<MainWorldLayerControl>().ToDictionary(l => l.Name, l => (l.IsVisible, l.LayerOpacity));
        MapStatus.Text = "Loading main-world map placements and ownership...";
        try
        {
            var result = await Task.Run(() => _service.Load(token), token);
            if (_disposed || token.IsCancellationRequested) return;
            _result = result;
            foreach (var layer in result.Scene.Layers)
                if (settings.TryGetValue(layer.Name, out var saved)) { layer.IsVisible = saved.IsVisible; layer.Opacity = saved.LayerOpacity; }
            LayerList.ItemsSource = result.Scene.Layers.Reverse().Select(l => new MainWorldLayerControl(l, Viewport.RefreshLayers)).ToArray();
            Viewport.SetScene(result.Scene);
            var columns = result.Scene.WorldBounds.Width / result.Scene.CellSize;
            var rows = result.Scene.WorldBounds.Height / result.Scene.CellSize;
            GridInfo.Text = $"{columns:0} x {rows:0} cells\n1,024 world units per cell.";
            MapStatus.Text = $"main_world | {columns:0} x {rows:0} cells | {result.Scene.Layers.Sum(l => l.Images.Count)} map images";
            MapStatus.ToolTip = $"World XML: {result.WorldXmlPath}\nMap database: {result.DatabasePath}";
            UpdateCameraStatus();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (_disposed || token.IsCancellationRequested) return;
            MapStatus.Text = $"Could not load main world: {ex.Message}" + (_result is null ? "" : " | Previous map remains visible.");
        }
    }

    private void UpdateCameraStatus()
    {
        var position = Viewport.CursorWorldPosition;
        var zones = position is { } cursor ? _result?.WorldDefinition?.ZonesAt(cursor) ?? [] : [];
        var zoneText = zones.Count > 0
            ? string.Join(", ", zones.Select(z => string.IsNullOrWhiteSpace(z.Name) ? $"{z.ZoneKey}" : $"{z.Name} ({z.ZoneKey})"))
            : "Unassigned";
        CameraStatus.Text = $"Zoom {Viewport.Zoom:0.0000} | {Viewport.LoadedTextureCount} DDS loaded" +
            (Viewport.PendingTextureCount > 0 ? $", {Viewport.PendingTextureCount} loading" : "") + " | " +
            (position is { } p ? $"X {p.X:0}, Y {p.Y:0} | Cell {Math.Floor(p.X / 1024):0}, {Math.Floor(p.Y / 1024):0} | Zone {zoneText} | " : "") +
            "Wheel to zoom. Drag to pan.";
        var warnings = (_result?.Warnings ?? []).Concat(Viewport.TextureErrors).ToArray();
        Warnings.Text = warnings.Length == 0 ? "" : $"{warnings.Length} map warning{(warnings.Length == 1 ? "" : "s")}. Hover for details.";
        Warnings.ToolTip = warnings.Length == 0 ? null : string.Join("\n", warnings);
    }

    private void Fit_Click(object sender, RoutedEventArgs e) => Viewport.Fit();
    private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();
    private async void GameFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose extracted game folder containing worlds/main_world/world.xml" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        _service = _service.WithGameRoot(dialog.FolderName);
        await ReloadAsync();
    }
    private async void MapDatabase_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose map database matching the extracted main_world", Filter = "SQLite databases|*.sqlite3;*.sqlite;*.db|All files|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        _service = _service.WithDatabase(dialog.FileName);
        await ReloadAsync();
    }
    private async void GenerateLayers_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new GenerateMapLayersDialog(_generator, _service.GameRoot) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is not { } result || _disposed) return;
        _service = _service.WithGameRoot(result.SourceRoot);
        await ReloadAsync();
        if (result.Counts.ContainsKey("ctc_cells"))
        {
            foreach (var layer in LayerList.Items.OfType<MainWorldLayerControl>())
            {
                if (layer.Name == "Terrain colour") layer.IsVisible = true;
                if (layer.Name == "Tiled terrain") layer.IsVisible = false;
            }
        }
        MapStatus.Text += $" | Generated {result.Counts.Values.Sum()} DDS cells";
        if (result.Warnings.Count > 0)
        {
            MapStatus.Text += $" | {result.Warnings.Count} source warning(s)";
            MapStatus.ToolTip += "\n" + string.Join("\n", result.Warnings);
        }
    }
    private void GridToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (Viewport is not null) Viewport.ShowGrid = GridToggle.IsChecked == true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _load?.Cancel(); _load?.Dispose(); _load = null;
        LayerList.ItemsSource = null;
        Viewport.Dispose();
    }
}
