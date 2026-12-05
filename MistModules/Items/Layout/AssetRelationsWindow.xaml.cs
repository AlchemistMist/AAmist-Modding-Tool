// Author: AAmistAI
using MistCore.Localisation;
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
    private readonly AssetRelations _relations;
    private int _version;
    private int _wheelDelta;
    public AssetRelationsWindow() : this(AssetRelations.Default) { }
    public AssetRelationsWindow(AssetRelations relations)
    {
        _relations = relations;
        InitializeComponent();
        _relations.Changed += IndexChanged;
        Closed += (_, _) => { _version++; _relations.Changed -= IndexChanged; };
    }
    private void IndexChanged() => Dispatcher.InvokeAsync(async () => await RefreshAsync());
    public void SetItem(string? name, string[] paths, string query)
    {
        ContextLabel.Text = name is null ? UiText.Get("Items.FindSharedChrMeshesHeading") : UiText.Format("Items.RelatedAssetContextHeading", name);
        _paths = paths;
        Query.Text = query;
        _ = RefreshAsync();
    }
    private async Task RefreshAsync(bool searchOnly = false)
    {
        var version = ++_version;
        var paths = searchOnly ? Array.Empty<string>() : _paths;
        var query = Query.Text;
        Summary.Text = UiText.Get("Items.FindingSharedMeshesStatus");
        try
        {
            var rows = await Task.Run(() => _relations.Related(paths, query)
                .GroupBy(r => r.Asset, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new RelationRow(g.ToList())).ToList());
            if (version != _version) return;
            // The index already provides all metadata. WPF realizes only nearby rows and images.
            RowsList.ItemsSource = rows;
            if (rows.Count > 0)
            {
                Summary.Text = UiText.Format("Items.SharedMeshMatchesSummary", rows.Count);
                RowsList.ScrollIntoView(rows[0]);
            }
            else Summary.Text = System.IO.File.Exists(_relations.CsvPath)
                ? UiText.Get("Items.NoSharedChrMatchesStatus")
                : UiText.Get("Items.AssetRelationsCsvMissingError");
        }
        catch (Exception ex) { if (version == _version) { RowsList.ItemsSource = null; Summary.Text = UiText.Format("Items.RelatedAssetSearchError", ex.Message); } }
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
    private async void Search_Click(object sender, RoutedEventArgs e) => await RefreshAsync(searchOnly: true);
    private async void Query_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await RefreshAsync(searchOnly: true); }
    }
    public sealed class RelationRow(List<AssetRelation> links)
    {
        public string Label => links[0].Asset;
        public string Races => UiText.Format("Items.RelatedAssetRacesLabel", string.Join(", ", links.Select(r => r.Race).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)));
        public string Meshes => string.Join("\n", links.Select(r => UiText.Format("Items.RelatedAssetGenderMeshLabel", r.Gender switch { "male" => UiText.Get("Items.PreviewMaleOption"), "female" => UiText.Get("Items.PreviewFemaleOption"), _ => r.Gender }, r.Chr)).Distinct());
        public string MaleLabel => links.Any(r => r.Gender == "male") ? links[0].Asset : UiText.Get("Items.NoMatchingMaleCdfStatus");
        public string FemaleLabel => links.Any(r => r.Gender == "female") ? links[0].Asset : UiText.Get("Items.NoMatchingFemaleCdfStatus");
        private BitmapSource? Image(bool female, bool back) => links.Any(r => r.Gender == (female ? "female" : "male"))
            ? EquipmentImages.Default.Load(links[0].Asset, female, back) : null;
        public BitmapSource? MaleFront => Image(false, false);
        public BitmapSource? MaleBack => Image(false, true);
        public BitmapSource? FemaleFront => Image(true, false);
        public BitmapSource? FemaleBack => Image(true, true);
    }
}
