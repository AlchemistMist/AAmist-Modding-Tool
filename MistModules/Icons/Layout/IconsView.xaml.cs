// Author: AAmistAI
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MistCore.Localisation;
using MistModules.Contracts;
using MistModules.Icons.Services;
using MistUi;
using MistUi.PromptContext;

namespace MistModules.Icons.Layout;

public partial class IconsView : UserControl, IDataWindowSessionContent
{
    private VirtualSearchResults<IconRecord>? _rows;
    private string _query = "";
    private bool _loaded;
    private int _request, _previewRequest;
    private ViewState? _restore;
    private sealed record ViewState(string Query, double Offset, int SelectedIndex = -1, long? SelectedId = null, string? AppliedQuery = null);

    public IconsView(IconService service)
    {
        IconService = service;
        InitializeComponent();
        PromptContext.SetProvider(Results, (target, fields) =>
        {
            if (target.FindData<IconRecord>() is not { } icon) return;
            fields.Add("Icon ID", icon.Id.ToString()); fields.Add("Filename", icon.Filename);
        });
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            var saved = _restore;
            _restore = null;
            if (saved is not null) Query.Text = saved.Query;
            await SearchAsync(saved?.AppliedQuery ?? Query.Text, saved);
        };
    }

    public IconService IconService { get; }
    public bool IsBusy { get; private set; }
    public bool CanClose() => true;
    public string CaptureState() => JsonSerializer.Serialize(_restore ?? new ViewState(Query.Text,
        FindScroll(Results)?.VerticalOffset ?? 0, Results.SelectedIndex,
        (Results.SelectedItem as VirtualSearchResults<IconRecord>.Slot)?.Row?.Id, _query));
    public void RestoreState(string state) => _restore = JsonSerializer.Deserialize<ViewState>(state);

    private async void FindClick(object sender, RoutedEventArgs e) => await SearchAsync(Query.Text);

    private async Task SearchAsync(string query, ViewState? saved = null)
    {
        const int size = VirtualSearchResults<IconRecord>.PageSize;
        var version = ++_request;
        _query = query.Trim();
        query = _query;
        Status.Text = UiText.Get("Icons.SearchInProgress");
        IsBusy = true;
        try
        {
            var first = await Task.Run(() => IconService.Search(query, 1, size));
            if (version != _request) return;
            var rows = new VirtualSearchResults<IconRecord>(first.Total, first.Rows,
                async page => (await Task.Run(() => IconService.Search(query, page, size, includeTotal: false))).Rows,
                error => { if (version == _request) Status.Text = UiText.Format("Icons.LoadMoreResultsFailed", error.Message); });
            _rows = rows;
            Results.ItemsSource = rows;
            Status.Text = UiText.Format(first.Total == 1 ? "Icons.SearchResultCountOne" : "Icons.SearchResultCountOther", first.Total);
            if (saved is { SelectedIndex: >= 0 } && saved.SelectedIndex < rows.Count)
            {
                await rows.LoadRangeAsync(saved.SelectedIndex);
                if (version != _request) return;
                if (rows[saved.SelectedIndex] is VirtualSearchResults<IconRecord>.Slot { Row: { } selected } && selected.Id == saved.SelectedId)
                    Results.SelectedIndex = saved.SelectedIndex;
            }
            await Dispatcher.InvokeAsync(() =>
            {
                if (version == _request) FindScroll(Results)?.ScrollToVerticalOffset(saved?.Offset ?? 0);
            }, DispatcherPriority.Loaded);
        }
        catch (Exception ex)
        {
            if (version == _request) { _rows = null; Results.ItemsSource = null; Status.Text = UiText.Format("Icons.SearchFailed", ex.Message); }
        }
        finally { if (version == _request) IsBusy = false; }
    }

    private async void ResultsScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (_rows is { } rows && ReferenceEquals(e.OriginalSource, FindScroll(Results))) await rows.LoadViewportAsync(e);
    }

    private async void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var version = ++_previewRequest;
        Preview.Source = null;
        PreviewTitle.Text = UiText.Get("Icons.PreviewSelectionHint");
        PreviewStatus.Text = "";
        if (_rows is not { } rows || Results.SelectedItem is not VirtualSearchResults<IconRecord>.Slot slot) return;
        try
        {
            if (slot.Row is null) await rows.LoadRangeAsync(slot.Index);
            if (version != _previewRequest || slot.Row is not { } icon) return;
            PreviewTitle.Text = $"#{icon.Id}  {icon.Filename}";
            PreviewStatus.Text = UiText.Get("Icons.PreviewImageLoading");
            var image = await Task.Run(() => IconService.LoadExact(icon.Filename));
            if (version != _previewRequest) return;
            Preview.Source = image;
            PreviewStatus.Text = image is null ? UiText.Get("Icons.PreviewImageUnavailable")
                : UiText.Format("Icons.PreviewImageDimensions", image.PixelWidth, image.PixelHeight);
        }
        catch (Exception ex) { if (version == _previewRequest) PreviewStatus.Text = UiText.Format("Icons.PreviewImageFailed", ex.Message); }
    }

    private static ScrollViewer? FindScroll(DependencyObject element)
    {
        if (element is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindScroll(VisualTreeHelper.GetChild(element, i)) is { } child) return child;
        return null;
    }
}
