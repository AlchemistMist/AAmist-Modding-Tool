// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;
using MistModules.Crafts.Services;
using MistModules.Crafts.Layout;

namespace MistApp.Shell;

public partial class CraftingSkillsView : UserControl, IDataWindowSessionContent
{
    private readonly CraftingSkillsService _skills;
    private readonly CraftService _crafts;
    private readonly EntityEditorView _editor;
    private readonly ObservableCollection<CraftRow> _rows = [];
    private bool _filtersReady;
    public CraftingSkillFilters Filters { get; } = new();
    private WorkspaceState? _restore;
    private bool _busy, _loadingMore, _loadingDetail, _hasMore;
    private long? _skillId;
    private long _total;
    private int _version, _detailVersion;
    public bool IsBusy => _busy || _loadingMore || _loadingDetail || _editor.IsBusy;

    public CraftingSkillsView(CraftingSkillsService skills, CraftService crafts)
    {
        InitializeComponent(); _skills = skills; _crafts = crafts;
        _editor = new EntityEditorView(skills, compactColumns: true); EditorHost.Content = _editor;
        _editor.SetSearchFilters(Filters);
        _editor.SearchStarting += () => _skills.Filter = Filters.Selected;
        _editor.DetailLoaded += SkillLoaded;
        Crafts.ItemsSource = _rows;
        Crafts.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(CraftsScrolled));
        Loaded += OnLoaded;
        EditorHost.IsEnabled = Filters.IsEnabled = false;
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (!_filtersReady)
            {
                var data = await Task.Run(() => (_crafts.GetCategories(), _skills.GetActabilities()));
                Filters.Initialize(data.Item1, data.Item2); _filtersReady = true;
            }
            if (_restore is { } saved)
            {
                _restore = null;
                Filters.Selected = saved.Selected;
                _skills.Filter = Filters.Reconcile(saved.Applied);
                DetailsToggle.IsChecked = saved.DetailsVisible;
                DetailsPanel.Visibility = saved.DetailsVisible ? Visibility.Visible : Visibility.Collapsed;
                _editor.RestoreState(saved.Editor);
            }
            EditorHost.IsEnabled = Filters.IsEnabled = true;
            Status.Text = UiText.Get("Crafts.FindSkillsReferencedByRecipesHint");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _busy = false; }
    }
    private async void SkillLoaded(EntityDetail? detail)
    {
        var version = ++_version; ++_detailVersion;
        _skillId = detail?.Id; _rows.Clear(); CraftRecords.ItemsSource = null;
        _hasMore = false; _loadingMore = false;
        CraftUsage.Text = detail is null ? UiText.Get("Crafts.SelectSkillForRecipeList") : UiText.Format("Crafts.LoadingRecipesForSkillStatus", detail.Id);
        CraftDetailTitle.Text = UiText.Get("Crafts.SelectRecipe");
        if (detail is null) return;
        await LoadCraftPage(version, false);
    }
    private async Task LoadCraftPage(int version, bool more)
    {
        if (_skillId is not { } skillId) return;
        var after = more && _rows.Count > 0 ? _rows[^1].Id : (long?)null;
        _loadingMore = true;
        try
        {
            var page = await Task.Run(() => _crafts.Search("", afterId: after, includeTotal: !more, skillId: skillId));
            if (version != _version) return;
            if (!more) _total = page.Total;
            foreach (var row in page.Rows) _rows.Add(row);
            _hasMore = page.Rows.Count == 500 && _rows.Count < _total;
            CraftUsage.Text = UiText.Format("Crafts.RecipesLinkedToSkillCount", skillId, _rows.Count, _total);
            if (!more && _rows.Count > 0) Crafts.SelectedIndex = 0;
        }
        catch (Exception ex) { if (version == _version) { Status.Text = ex.Message; _hasMore = false; } }
        finally { if (version == _version) _loadingMore = false; }
    }
    private async void CraftsScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (!_loadingMore && _hasMore && e.ViewportHeight > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 5)
            await LoadCraftPage(_version, true);
    }
    private async void CraftSelected(object sender, SelectionChangedEventArgs e)
        => await LoadCraftDetailAsync();

    private async void Details_Click(object sender, RoutedEventArgs e)
    {
        DetailsPanel.Visibility = DetailsToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        await LoadCraftDetailAsync();
    }

    private async Task LoadCraftDetailAsync()
    {
        var version = ++_detailVersion;
        CraftRecords.ItemsSource = null;
        if (DetailsToggle.IsChecked != true || Crafts.SelectedItem is not CraftRow row)
        { _loadingDetail = false; CraftDetailTitle.Text = UiText.Get("Crafts.SelectRecipe"); return; }
        _loadingDetail = true;
        try
        {
            var detail = await Task.Run(() => _crafts.Load(row.Id));
            if (version != _detailVersion) return;
            CraftDetailTitle.Text = UiText.Format("Crafts.CraftingSkillDetailRecipeHeading", detail.Id, detail.Title);
            CraftRecords.ItemsSource = detail.Records.Where(r => !r.IsSkillInfo)
                .Select(r => new CraftRecordEditor(r)).OrderBy(r => r.DisplayOrder).ToList();
        }
        catch (Exception ex) { if (version == _detailVersion) Status.Text = ex.Message; }
        finally { if (version == _detailVersion) _loadingDetail = false; }
    }
    public bool CanClose() => !IsBusy && _editor.CanClose();
    public string CaptureState() => JsonSerializer.Serialize(_restore ?? new WorkspaceState(Filters.Selected, _skills.Filter, _editor.CaptureState(), DetailsToggle.IsChecked == true));
    public void RestoreState(string state)
    {
        _restore = JsonSerializer.Deserialize<WorkspaceState>(state);
        if (IsLoaded) OnLoaded(this, new RoutedEventArgs());
    }
    public sealed record WorkspaceState(CraftingSkillFilter Selected, CraftingSkillFilter Applied, string Editor, bool DetailsVisible = false);
}
