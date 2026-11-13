// Author: AAmistAI
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using MistCore.Data.Assets;
using MistModules.Items.Services;

namespace MistModules.Items.Layout;

public partial class AssetRelationsWindow : Window
{
    private string[] _paths = [];
    private List<RelationRow> _all = [];
    private readonly ObservableCollection<RelationRow> _visible = [];
    private int _version;
    private int _wheelDelta;
    public AssetRelationsWindow()
    {
        InitializeComponent();
        RowsList.ItemsSource = _visible;
        AssetRelations.Default.Changed += IndexChanged;
        Closed += (_, _) => { _version++; AssetRelations.Default.Changed -= IndexChanged; };
    }
    private void IndexChanged() => Dispatcher.InvokeAsync(async () => await RefreshAsync());
    public void SetItem(string? name, string[] paths, string query)
    {
        ContextLabel.Text = name is null ? "Find assets sharing a CHR mesh" : "Related to: " + name;
        _paths = paths;
        Query.Text = query;
        _ = RefreshAsync();
    }
    private async Task RefreshAsync(bool searchOnly = false)
    {
        var version = ++_version;
        var paths = searchOnly ? Array.Empty<string>() : _paths;
        var query = Query.Text;
        Summary.Text = "Finding shared meshes...";
        try
        {
            var rows = await Task.Run(() => AssetRelations.Default.Related(paths, query)
                .GroupBy(r => r.Asset, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new RelationRow(g.ToList())).ToList());
            if (version != _version) return;
            _all = rows;
            _visible.Clear();
            LoadMore();
            if (rows.Count == 0) Summary.Text = System.IO.File.Exists(AssetRelations.Default.CsvPath)
                ? "No shared CHR matches. Search an asset name or select another item."
                : "Asset relations CSV is missing. Use Assets > Update asset relations.";
            RowsList.ScrollIntoView(_visible.FirstOrDefault());
        }
        catch (Exception ex) { if (version == _version) { _all = []; _visible.Clear(); Summary.Text = ex.Message; } }
    }
    private void LoadMore()
    {
        foreach (var row in _all.Skip(_visible.Count).Take(500)) _visible.Add(row);
        Summary.Text = $"{_visible.Count:N0} of {_all.Count:N0} assets. Empty images mean no render is available. Gender variants with different names appear under their own asset names.";
    }
    private void Rows_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var viewer = FindRowsScrollViewer(RowsList);
        if (viewer is null) return;
        e.Handled = true;
        // WPF normally scrolls SystemParameters.WheelScrollLines entries per
        // notch. Large image rows need exactly one, including high-res wheels.
        _wheelDelta += e.Delta;
        var notches = _wheelDelta / Mouse.MouseWheelDeltaForOneLine;
        _wheelDelta %= Mouse.MouseWheelDeltaForOneLine;
        for (var i = 0; i < Math.Abs(notches); i++)
        {
            if (notches > 0) viewer.LineUp();
            else viewer.LineDown();
        }
    }
    private static ScrollViewer? FindRowsScrollViewer(DependencyObject parent)
    {
        if (parent is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindRowsScrollViewer(VisualTreeHelper.GetChild(parent, i)) is { } child) return child;
        return null;
    }
    private void Rows_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_visible.Count < _all.Count && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 5) LoadMore();
    }
    private async void Search_Click(object sender, RoutedEventArgs e) => await RefreshAsync(searchOnly: true);
    private async void Query_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await RefreshAsync(searchOnly: true); }
    }
    public sealed class RelationRow(List<AssetRelation> links)
    {
        public string Label => links[0].Asset;
        public string Races => "Races: " + string.Join(", ", links.Select(r => r.Race).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase));
        public string Meshes => string.Join("\n", links.Select(r => r.Gender + ": " + r.Chr).Distinct());
        public string MaleLabel => links.Any(r => r.Gender == "male") ? links[0].Asset : "No matching male CDF";
        public string FemaleLabel => links.Any(r => r.Gender == "female") ? links[0].Asset : "No matching female CDF";
        private BitmapSource? Image(bool female, bool back) => links.Any(r => r.Gender == (female ? "female" : "male"))
            ? EquipmentImages.Default.Load(links[0].Asset, female, back) : null;
        public BitmapSource? MaleFront => Image(false, false);
        public BitmapSource? MaleBack => Image(false, true);
        public BitmapSource? FemaleFront => Image(true, false);
        public BitmapSource? FemaleBack => Image(true, true);
    }
}
