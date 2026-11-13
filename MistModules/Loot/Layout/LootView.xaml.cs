// Author: AAmistAI
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows.Threading;
using MistModules.Contracts;
using MistModules.Loot.Services;

namespace MistModules.Loot.Layout;

public partial class LootView : UserControl, IDataWindowSessionContent, INotifyPropertyChanged
{
    private readonly LootService _service;
    private readonly IItemContextContent _items;
    private readonly bool _select;
    private readonly Func<string?, BitmapSource?> _icons;
    private readonly ObservableCollection<RecordEditor> _editors = [];
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Dictionary<long, LootItemInfo> _itemInfo = [];
    private LootDetail? _detail;
    private bool _busy, _editing, _setting, _conflicted;
    private readonly ObservableCollection<LootSearchRow> _results = [];
    private bool _loadingMore, _hasMore;
    private int _requestVersion;
    private long _total, _temporary = -1;
    private string _query = "";
    private long? _filterItem;
    private bool _openedBy, _searched;
    private ViewState? _restore;
    private bool _restoring;
    public bool IsEditing => _editing && !_busy && !_conflicted;
    public bool HasChanges => _detail is not null && (_detail.IsNew || _editors.Count != _detail.Records.Count || _editors.Any(e => e.Dirty));
    public long? CurrentPackId => _detail is { IsNew: false } ? _detail.Id : null;
    public event Action? PackApplied;
    public bool OpenPack(long id)
    {
        if (!CanLeave()) return false;
        try { var detail = _service.Load(false, id); Show(detail); ShowUsage(_service.Usage(detail)); return true; }
        catch (Exception ex) { Status.Text = ex.Message; return false; }
    }
    public event PropertyChangedEventHandler? PropertyChanged;

    public LootView(LootService service, FrameworkElement itemContext, bool selectItems, Func<string?, BitmapSource?> icons)
    {
        InitializeComponent(); _service = service; _select = selectItems; _icons = icons;
        _items = itemContext as IItemContextContent ?? throw new ArgumentException("Item context required.");
        ItemContext.Content = itemContext; Records.ItemsSource = _editors;
        Results.ItemsSource = _results;
        Results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Results_ScrollChanged));
        SearchTitle.Text = _select ? "Select items" : "Loot packs";
        NewButton.Content = _select ? "New selection" : "New pack";
        AddGroupButton.Visibility = AddActButton.Visibility = _select ? Visibility.Collapsed : Visibility.Visible;
        _items.SelectedItemChanged += _ => Update();
        _items.DetailsVisibilityChanged += ResizeItems;
        ResizeItems(_items.DetailsVisible);
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); RefreshPreview(); };
        Unloaded += (_, _) => _previewTimer.Stop();
        Loaded += OnLoaded;
        Update();
    }
    private void ResizeItems(bool visible)
    {
        ItemColumn.MinWidth = visible ? 640 : 280;
        ItemColumn.Width = new GridLength(visible ? 650 : 300);
    }
    private List<LootRecord> CaptureRecords() => _editors.Select(e => e.Capture()).ToList();
    private void Update()
    {
        SearchButton.IsEnabled = SearchText.IsEnabled = Relation.IsEnabled = SelectedItemFilter.IsEnabled = Results.IsEnabled = !_busy;
        Count.Text = _searched ? $"{_results.Count:N0} of {_total:N0} results" + (_loadingMore ? " - loading..." : "") : "No search yet";
        EditToggle.IsEnabled = !_busy && _detail is not null && !_conflicted;
        EditToggle.IsChecked = _editing; EditToggle.Content = _editing ? "Edit" : "View";
        ApplyButton.IsEnabled = IsEditing && HasChanges;
        DiscardButton.IsEnabled = !_busy && _detail is not null && (_editing || _conflicted);
        NewButton.IsEnabled = !_busy; CloneButton.IsEnabled = !_busy && _detail is { IsNew: false };
        AddControls.Visibility = IsEditing ? Visibility.Visible : Visibility.Collapsed;
        AddItemButton.IsEnabled = IsEditing && _items.SelectedItemId is not null;
        PropertyChanged?.Invoke(this, new(nameof(IsEditing)));
    }
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (!CanLeave()) return;
        if (SelectedItemFilter.IsChecked == true && _items.SelectedItemId is null) { Status.Text = "Select an item on the left first."; return; }
        _query = SearchText.Text; _filterItem = SelectedItemFilter.IsChecked == true ? _items.SelectedItemId : null;
        _openedBy = Relation.SelectedIndex == 1;
        await SearchAsync();
    }
    private void SearchText_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { Search_Click(sender, e); e.Handled = true; } }
    private async void Results_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!_busy && !_loadingMore && _hasMore && e.ViewportHeight > 0 && e.ExtentHeight > 0
            && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 5)
            await LoadMoreAsync();
    }
    private async Task LoadMoreAsync()
    {
        if (_loadingMore || !_hasMore || _results.Count == 0) return;
        var version = _requestVersion;
        var afterId = _results[^1].Id;
        var query = _query; var item = _filterItem; var openedBy = _openedBy;
        _loadingMore = true; Update();
        try
        {
            var found = await Task.Run(() => _service.Search(_select, query, item, openedBy,
                afterId: afterId, includeTotal: false));
            if (version != _requestVersion) return;
            foreach (var row in found.Rows) _results.Add(row);
            _hasMore = found.Rows.Count == 500 && _results.Count < _total;
        }
        catch (Exception ex)
        {
            if (version == _requestVersion) { _hasMore = false; Status.Text = ex.Message; }
        }
        finally { if (version == _requestVersion) { _loadingMore = false; Update(); } }
    }
    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        return null;
    }
    private async Task SearchAsync()
    {
        var version = ++_requestVersion;
        _loadingMore = _hasMore = false;
        _busy = true; Update(); Status.Text = "Searching...";
        try
        {
            var found = await Task.Run(() => _service.Search(_select, _query, _filterItem, _openedBy));
            if (version != _requestVersion) return;
            _setting = true; _results.Clear();
            foreach (var row in found.Rows) _results.Add(row);
            Results.SelectedItem = null; _setting = false;
            _total = found.Total; _searched = true; Show(null);
            _hasMore = found.Rows.Count == 500 && _results.Count < _total;
            FindScrollViewer(Results)?.ScrollToTop();
            Status.Text = "Select a result to view its contents.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _setting = false; _busy = false; Update(); }
    }
    private async void Results_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_setting || _busy || Results.SelectedItem is not LootSearchRow row) return;
        if (!CanLeave())
        {
            _setting = true; Results.SelectedItem = ((IEnumerable<LootSearchRow>?)Results.ItemsSource)?.FirstOrDefault(r => r.Id == _detail?.Id); _setting = false; return;
        }
        _busy = true; Update(); Status.Text = "Loading contents...";
        try
        {
            var detail = await Task.Run(() => _service.Load(_select, row.Id));
            var info = await Task.Run(() => _service.ItemInfo(detail.Records.Where(r => r.Values.ContainsKey("item_id")).Select(r => LootService.Number(r, "item_id"))));
            var usage = await Task.Run(() => _service.Usage(detail));
            _itemInfo = info; Show(detail); ShowUsage(usage);
            Status.Text = _select ? "Choices are triggered by the source item's use skill. Edit the skill ID and choices below." : "Chances reflect group rules. Edit the raw rates and quantities below.";
        }
        catch (Exception ex) { Show(null); Status.Text = ex.Message; }
        finally { _busy = false; Update(); }
    }
    private void AddEditor(LootRecord row, LootRecord? baseline = null)
    {
        var editor = new RecordEditor(row, baseline, id => _itemInfo.GetValueOrDefault(id)?.Name ?? $"Item #{id}");
        foreach (var field in editor.Fields) field.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LootField.Value) or nameof(LootField.IsNull)) { Update(); _previewTimer.Stop(); _previewTimer.Start(); }
        };
        _editors.Add(editor);
    }
    private void Show(LootDetail? detail)
    {
        _previewTimer.Stop(); _detail = detail; _editing = _conflicted = false; _editors.Clear();
        foreach (var row in detail?.Records ?? []) AddEditor(row);
        _temporary = Math.Min(-1, (detail?.Records ?? []).Select(r => LootService.Number(r, "id") - 1).DefaultIfEmpty(-1).Min());
        Title.Text = detail?.Title ?? "Select a pack to see its contents";
        Usage.ItemsSource = null; UsageExpander.Header = "Used by"; Summary.Text = ""; RefreshPreview(); Update();
    }
    private void ShowUsage(List<string> usage)
    {
        Usage.ItemsSource = usage.Count == 0 ? new List<string> { "No consumers assigned." } : usage;
        UsageExpander.Header = $"Used by ({usage.Count}) - edits affect all consumers";
    }
    private void RefreshPreview()
    {
        if (_detail is null) { Preview.ItemsSource = null; return; }
        try
        {
            var rows = CaptureRecords();
            var missing = rows.Where(r => r.Values.ContainsKey("item_id")).Select(r => LootService.Number(r, "item_id")).Where(id => !_itemInfo.ContainsKey(id)).Distinct().ToList();
            if (missing.Count > 0) foreach (var pair in _service.ItemInfo(missing)) _itemInfo[pair.Key] = pair.Value;
            Preview.ItemsSource = LootRates.Preview(_detail, rows, _itemInfo).Select(e => new PreviewRow(e, _icons(e.IconFilename))).ToList();
            foreach (var editor in _editors) editor.RefreshTitle();
            var parent = rows[0]; var count = rows.Count(r => r.Table == (_select ? "selective_item_effect_elems" : "loots"));
            Title.Text = LootField.Format(parent.Values.GetValueOrDefault(_select ? "desc" : "name"));
            Summary.Text = (_detail.IsNew ? "New draft" : $"#{_detail.Id}") + (_select
                ? $" - {count} choices - select {LootService.Number(parent, "select_count")} - skill #{LootService.Number(parent, "skill_id")}" : $" - {count} loot entries") + (HasChanges ? " - unapplied changes" : "");
        }
        catch (Exception ex) { Status.Text = "Preview: " + ex.Message; }
    }
    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (EditToggle.IsChecked == true) { _editing = true; Update(); }
        else if (CanLeave()) Reload(); else Update();
    }
    private void Reload()
    {
        if (_detail is null) return;
        try { var detail = _detail.IsNew ? null : _service.Load(_select, _detail.Id); Show(detail); if (detail is not null) ShowUsage(_service.Usage(detail)); Status.Text = "Draft discarded."; }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
    private void Discard_Click(object sender, RoutedEventArgs e) => Reload();
    private void Apply_Click(object sender, RoutedEventArgs e) => Apply();
    private bool Apply()
    {
        if (_detail is null) return true;
        if (_conflicted) { Status.Text = "Discard and reload this changed pack before applying."; return false; }
        try
        {
            var id = _service.Apply(_detail, CaptureRecords()); Show(_service.Load(_select, id)); ShowUsage(_service.Usage(_detail!));
            Status.Text = "Changes applied to the tool's game database."; PackApplied?.Invoke(); return true;
        }
        catch (Exception ex) { Status.Text = ex.Message; return false; }
    }
    private bool CanLeave()
    {
        if (_busy) return false;
        if (!HasChanges && !_conflicted) return true;
        var choice = MessageBox.Show(Window.GetWindow(this), "Apply this draft before leaving it?", "Unsaved loot changes", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return choice == MessageBoxResult.No || choice == MessageBoxResult.Yes && Apply();
    }
    public bool IsBusy => _busy || _loadingMore || _items.IsBusy;
    public bool CanClose() => CanLeave() && _items.CanClose();
    private void New_Click(object sender, RoutedEventArgs e) => New(false);
    private void Clone_Click(object sender, RoutedEventArgs e) => New(true);
    private void New(bool clone)
    {
        if (!CanLeave()) return;
        try { Show(_service.NewPack(_select, clone ? _detail?.Id : null)); _editing = true; ShowUsage([]); Update(); Status.Text = "New draft. Apply saves it; source item skills are assigned in Items."; }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
    private void AddItem_Click(object sender, RoutedEventArgs e) => Add(_select ? "selective_item_effect_elems" : "loots");
    private void AddGroup_Click(object sender, RoutedEventArgs e) => Add("loot_groups");
    private void AddAct_Click(object sender, RoutedEventArgs e) => Add("loot_actability_groups");
    private void Add(string table)
    {
        if (!IsEditing || _detail is null) return;
        try
        {
            var row = _service.NewRow(_select, table, _detail.Id, _temporary--, _items.SelectedItemId);
            if (table == "loot_groups") row.Values["group_no"] = _editors.Where(r => r.Record.Table == table).Select(r => LootService.Number(r.Capture(), "group_no")).DefaultIfEmpty(0).Max() + 1;
            if (table == "loot_actability_groups") row.Values["loot_group_id"] = _editors.Where(r => r.Record.Table == "loot_groups").Select(r => LootService.Number(r.Capture(), "group_no")).DefaultIfEmpty(1).Max();
            AddEditor(row); Update(); RefreshPreview(); Status.Text = "Row added to draft. Adjust its properties and Apply.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (!IsEditing || sender is not Button { DataContext: RecordEditor editor } || !editor.Removable) return;
        _editors.Remove(editor);
        if (editor.Record.Table == "loot_groups")
        {
            var group = LootService.Number(editor.Capture(), "group_no");
            foreach (var child in _editors.Where(r => r.Record.Table == "loots" && LootService.Number(r.Capture(), "group") == group
                || r.Record.Table == "loot_actability_groups" && LootService.Number(r.Capture(), "loot_group_id") == group).ToList()) _editors.Remove(child);
        }
        Update(); RefreshPreview();
    }
    public string CaptureState() => JsonSerializer.Serialize(_restore ?? new ViewState(_items.CaptureState(), SearchText.Text, Relation.SelectedIndex,
        SelectedItemFilter.IsChecked == true, _query, _filterItem, _openedBy, 1, _searched, _detail, CaptureRecords(), _editing, _results.Count, FindScrollViewer(Results)?.VerticalOffset ?? 0));
    public void RestoreState(string state)
    {
        _restore = JsonSerializer.Deserialize<ViewState>(state);
        if (_restore is { } saved) _items.RestoreState(saved.ItemState);
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_restore is not { } saved || _restoring) { RefreshPreview(); return; }
        _restore = null; _restoring = true;
        try
        {
            SearchText.Text = saved.Search; Relation.SelectedIndex = saved.Relation; SelectedItemFilter.IsChecked = saved.SelectedFilter;
            _query = saved.Query; _filterItem = saved.FilterItem; _openedBy = saved.OpenedBy;
            if (saved.Searched)
            {
                await SearchAsync();
                var loadedCount = saved.LoadedCount ?? Math.Max(1, saved.Page) * 500;
                while (_hasMore && _results.Count < loadedCount) await LoadMoreAsync();
                if (saved.SearchOffset > 0) _ = Dispatcher.BeginInvoke(() => FindScrollViewer(Results)?.ScrollToVerticalOffset(saved.SearchOffset));
            }
            if (saved.Detail is { } original)
            {
                original = Normalize(original);
                _setting = true; Results.SelectedItem = _results.FirstOrDefault(r => r.Id == original.Id); _setting = false;
                var current = original.IsNew ? original : await Task.Run(() => _service.Load(_select, original.Id));
                var hasDraft = saved.Editing && (original.IsNew || !LootService.SameSnapshot(original, original with { Records = saved.Rows }));
                Show(current); _conflicted = hasDraft && !original.IsNew && !LootService.SameSnapshot(original, current);
                if (hasDraft)
                {
                    _detail = original; _editors.Clear(); foreach (var row in Normalize(original with { Records = saved.Rows }).Records) AddEditor(row, original.Records.FirstOrDefault(r => r.Key == row.Key));
                    _editing = true; _temporary = Math.Min(-1, saved.Rows.Select(r => LootService.Number(r, "id") - 1).DefaultIfEmpty(-1).Min());
                }
                ShowUsage(await Task.Run(() => _service.Usage(current))); RefreshPreview(); Update();
                if (_conflicted) Status.Text = "This pack changed since this draft was saved. Discard and reload before applying.";
            }
        }
        catch (Exception ex) { Status.Text = "Restore: " + ex.Message; }
        finally { _restoring = false; }
    }
    private static LootDetail Normalize(LootDetail detail) => detail with { Records = detail.Records.Select(r => r with
    { Values = r.Values.ToDictionary(v => v.Key, v => v.Value is JsonElement j ? j.ValueKind switch
        { JsonValueKind.Null => null, JsonValueKind.Number => (object)j.GetInt64(), _ => j.ToString() } : v.Value) }).ToList() };
    public sealed record ViewState(string ItemState, string Search, int Relation, bool SelectedFilter, string Query, long? FilterItem,
        bool OpenedBy, int Page, bool Searched, LootDetail? Detail, List<LootRecord> Rows, bool Editing, int? LoadedCount = null, double SearchOffset = 0);
    public sealed record PreviewRow(LootPreview Entry, BitmapSource? Icon);
    public sealed class RecordEditor : INotifyPropertyChanged
    {
        public LootRecord Record { get; }
        private readonly Func<long, string>? _name;
        public string Title
        {
            get
            {
                var row = Capture();
                return Record.Table switch
                {
                    "loot_packs" => "Pack properties",
                    "selective_item_effects" => "Selection and source skill",
                    "loot_groups" => $"Group {LootService.Number(row, "group_no")} - gate {LootService.Number(row, "drop_rate") / 100000d:0.######}%",
                    "loot_actability_groups" => $"Group {LootService.Number(row, "loot_group_id")} - proficiency dice",
                    _ => (_name?.Invoke(LootService.Number(row, "item_id")) ?? "Item") + (Record.Table == "loots" ? $" - group {LootService.Number(row, "group")}" : " - choice")
                };
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public void RefreshTitle() => PropertyChanged?.Invoke(this, new(nameof(Title)));
        public bool Removable => Record.Table is not ("loot_packs" or "selective_item_effects");
        public Visibility RemoveVisibility => Removable ? Visibility.Visible : Visibility.Collapsed;
        public List<LootField> Fields { get; }
        public bool Dirty => !Record.Exists || Fields.Any(f => f.IsDirty);
        public RecordEditor(LootRecord record, LootRecord? baseline = null, Func<long, string>? name = null)
        {
            Record = record; _name = name; Fields = record.Columns.Select(c => new LootField { Column = c, Table = record.Table,
                Original = (baseline ?? record).Values[c.Name], Value = LootField.Format(record.Values[c.Name]), IsNull = record.Values[c.Name] is null }).ToList();
        }
        public LootRecord Capture() => Record with { Values = Fields.ToDictionary(f => f.Name, f => f.IsNull ? null : (object?)f.Value) };
    }
}
