// Author: AAmistAI
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using MistModules.Contracts;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public partial class CraftsView : UserControl, IDataWindowSessionContent, INotifyPropertyChanged
{
    private readonly CraftService _service;
    private readonly IItemContextContent _items;
    private readonly ObservableCollection<CraftRecordEditor> _editors = [];
    private readonly Func<string?, BitmapSource?>? _iconFactory;
    private bool _filtersReady;
    private bool _loadedHandlerRunning;
    private GridLength _itemContextWidth = new(1, GridUnitType.Star);
    private CraftDetail? _detail;
    private bool _editing, _busy, _settingSelection, _hasSearched, _conflicted;
    private readonly ObservableCollection<SearchRow> _results = [];
    private bool _loadingMore, _hasMore;
    private int _requestVersion;
    private long _total, _temporaryId = -1;
    private string _query = "";
    private CraftItemRelation _relation;
    private ViewState? _pendingRestore;
    public bool IsEditing => _editing && !_busy;
    public bool IsBusy => _busy || _loadingMore || _items.IsBusy;
    public Visibility EditVisibility => IsEditing ? Visibility.Visible : Visibility.Collapsed;
    public List<CraftField> SkillFields
    {
        get
        {
            var skill = _editors.FirstOrDefault(e => e.Record.Table == "skills");
            if (skill is null) return [];
            var fields = new List<CraftField>();
            foreach (var name in new[] { "id", "name", "desc", "actability_group_id", "consume_lp" })
            {
                var skillField = skill.Fields.FirstOrDefault(f => f.Name == name);
                if (name is "name" or "desc")
                {
                    var translated = _editors.Where(e => e.Record.Key.StartsWith($"skill-localized:{name}:", StringComparison.Ordinal))
                        .SelectMany(e => e.Fields).FirstOrDefault(f => f.Name == "en_us" && !f.IsNull && f.Value.Length > 0);
                    if (translated is not null)
                    {
                        translated.DisplayLabel = name == "name" ? "Name" : "Description";
                        skillField = translated;
                    }
                }
                if (skillField is not null) fields.Add(skillField);
            }
            return fields;
        }
    }
    public Visibility SkillInfoVisibility => SkillFields.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public bool HasChanges => _editors.Any(e => e.IsDirty)
        || (_detail is not null && _detail.Records.Count != _editors.Count);
    public event PropertyChangedEventHandler? PropertyChanged;

    // The host composes the item context. Crafts has no dependency on the Items assembly.
    public CraftsView(CraftService service, FrameworkElement itemContext,
        Func<string?, BitmapSource?>? iconFactory = null, ITextClipboard? clipboard = null)
    {
        InitializeComponent();
        InstallPromptContext();
        _service = service;
        _iconFactory = iconFactory;
        _clipboard = clipboard ?? new WindowsTextClipboard();
        _items = itemContext as IItemContextContent ?? throw new ArgumentException("An item context is required.", nameof(itemContext));
        ItemContext.Content = itemContext;
        DataContext = this;
        var records = new ListCollectionView(_editors) { Filter = o => ((CraftRecordEditor)o).Record.Table != "localized_texts" && !((CraftRecordEditor)o).Record.IsSkillInfo };
        records.SortDescriptions.Add(new SortDescription(nameof(CraftRecordEditor.DisplayOrder), ListSortDirection.Ascending));
        records.SortDescriptions.Add(new SortDescription(nameof(CraftRecordEditor.RowId), ListSortDirection.Ascending));
        Records.ItemsSource = records;
        PinnedResults.ItemsSource = _pins;
        Results.ItemsSource = _results;
        Results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Results_ScrollChanged));
        _items.SelectedItemChanged += ItemChanged;
        _items.DetailsVisibilityChanged += ItemDetailsChanged;
        Loaded += RestoreOnLoaded;
        ItemChanged(_items.SelectedItemId);
        ItemDetailsChanged(_items.DetailsVisible);
        UpdateControls();
    }

    private void ItemDetailsChanged(bool visible)
    {
        if (!visible && ItemContextColumn.Width.Value > 0) _itemContextWidth = ItemContextColumn.Width;
        ItemContextColumn.MinWidth = visible ? 640 : 280;
        ItemContextColumn.Width = visible ? _itemContextWidth : new GridLength(300);
        LayoutRoot.MinWidth = visible ? 1280 : 940;
    }

    private void ItemChanged(long? id)
    {
        UpdateControls();
    }

    private CraftItemRelation ReadRelation() => ProduceToggle.IsChecked == true ? CraftItemRelation.Produces
        : UseToggle.IsChecked == true ? CraftItemRelation.Uses : CraftItemRelation.Any;

    private void SetRelation(CraftItemRelation relation)
    {
        ProduceToggle.IsChecked = relation == CraftItemRelation.Produces;
        UseToggle.IsChecked = relation == CraftItemRelation.Uses;
        BothToggle.IsChecked = relation == CraftItemRelation.Any;
    }

    private void Relation_Click(object sender, RoutedEventArgs e)
        => SetRelation(sender == ProduceToggle ? CraftItemRelation.Produces
            : sender == UseToggle ? CraftItemRelation.Uses : CraftItemRelation.Any);

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !CanLeaveCraft()) return;
        _query = SearchText.Text;
        _relation = ReadRelation();
        _appliedCategories = ReadCategories();
        await SearchAsync();
    }

    private void SearchText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Search_Click(sender, e); e.Handled = true; }
    }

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
        var query = _query; var relation = _relation; var categories = _appliedCategories;
        _loadingMore = true;
        UpdateControls();
        try
        {
            var rows = await Task.Run(() => _service.Search(query, relation: relation, categories: categories,
                searchRelatedItems: true, afterId: afterId, includeTotal: false).Rows.Select(CreateSearchRow).ToList());
            if (version != _requestVersion) return;
            foreach (var row in rows) _results.Add(row);
            _hasMore = rows.Count == 500 && _results.Count < _total;
        }
        catch (Exception ex)
        {
            if (version == _requestVersion) { _hasMore = false; Status.Text = ex.Message; }
        }
        finally { if (version == _requestVersion) { _loadingMore = false; UpdateControls(); } }
    }

    private async Task SearchAsync()
    {
        var version = ++_requestVersion;
        _loadingMore = _hasMore = false;
        SetBusy(true);
        Status.Text = "Searching crafts...";
        try
        {
            var (result, rows) = await Task.Run(() =>
            {
                var found = _service.Search(_query, relation: _relation, categories: _appliedCategories, searchRelatedItems: true);
                return (found, found.Rows.Select(CreateSearchRow).ToList());
            });
            if (version != _requestVersion) return;
            _total = result.Total;
            _hasSearched = true;
            _settingSelection = true;
            _results.Clear();
            foreach (var row in rows) _results.Add(row);
            Results.SelectedItem = null;
            PinnedResults.SelectedItem = null;
            _selectedFromPins = false;
            _settingSelection = false;
            _hasMore = rows.Count == 500 && _results.Count < _total;
            FindScrollViewer(Results)?.ScrollToTop();
            ShowDetail(null);
            Status.Text = $"{_total:N0} matching crafts.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _settingSelection = false; SetBusy(false); }
    }

    private async void Results_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingSelection || _busy || Results.SelectedItem is not SearchRow row) return;
        await SelectCraftAsync(row, fromPins: false);
    }

    private async Task LoadAsync(long id)
    {
        SetBusy(true);
        try
        {
            ShowDetail(await Task.Run(() => _service.Load(id)));
            Status.Text = "Craft loaded. Switch to Edit to change recipe properties, materials and products.";
        }
        catch (Exception ex) { ShowDetail(null); Status.Text = ex.Message; }
        finally { SetBusy(false); }
    }

    private void AddEditor(CraftRecord record)
    {
        var editor = new CraftRecordEditor(record, GetEditorItemName);
        foreach (var field in editor.Fields) field.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CraftField.Value) or nameof(CraftField.IsNull))
            {
                RefreshOverview();
                UpdateControls();
            }
        };
        _editors.Add(editor);
    }

    private void ShowDetail(CraftDetail? detail)
    {
        _detail = detail;
        _editing = _conflicted = false;
        _editors.Clear();
        _overviewItems.Clear();
        _overviewIcons.Clear();
        _overviewProficiencies.Clear();
        _overviewBenchKey = null;
        // Share one set of item lookups between row headers and the overview.
        if (detail is not null)
            foreach (var item in _service.GetOverviewItems(detail.Records
                .Where(r => r.Table is "craft_materials" or "craft_products")
                .Select(r => long.TryParse(CraftField.Format(r.Values.GetValueOrDefault("item_id")), out var id) ? id : 0)))
                _overviewItems[item.Key] = item.Value;
        _temporaryId = Math.Min(-1, (detail?.Records ?? []).Select(r => long.TryParse(CraftField.Format(r.Values.GetValueOrDefault("id")), out var id) ? id - 1 : -1).DefaultIfEmpty(-1).Min());
        foreach (var record in (detail?.Records ?? []).OrderBy(r => r.Table == "localized_texts" ? 0 : r.Table == "crafts" ? 1 : 2)) AddEditor(record);
        CraftTitle.Text = detail?.Title ?? "Select a craft to see its details";
        CraftIdText.Text = detail is null ? "" : detail.IsNew ? "New craft (unapplied)" : $"Craft #{detail.Id}";
        NotifySkillInfo();
        RefreshOverview();
        UpdateControls();
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (ModeToggle.IsChecked == true) { _editing = true; UpdateControls(); return; }
        if (!CanLeaveCraft()) { ModeToggle.IsChecked = true; return; }
        Reload();
    }

    private void Reload()
    {
        if (_detail is null) return;
        try { ShowDetail(_detail.IsNew ? null : _service.Load(_detail.Id)); Status.Text = "Craft draft discarded."; }
        catch (Exception ex) { Status.Text = ex.Message; UpdateControls(); }
    }
    private void Discard_Click(object sender, RoutedEventArgs e) => Reload();
    private void Apply_Click(object sender, RoutedEventArgs e) => ApplyChanges();

    private bool ApplyChanges()
    {
        if (_detail is null) return true;
        if (_conflicted) { Status.Text = "This craft changed since the draft was saved. Discard and reload before applying."; return false; }
        try
        {
            var id = _service.Apply(_detail, _editors.Select(e => e.Capture()).ToList());
            ShowDetail(_service.Load(id));
            RefreshCraftRows();
            Status.Text = "Changes applied to the game database.";
            return true;
        }
        catch (Exception ex) { Status.Text = ex.Message; return false; }
    }

    private void NewCraft_Click(object sender, RoutedEventArgs e) => StartCraftDraft(false);
    private void CloneCraft_Click(object sender, RoutedEventArgs e) => StartCraftDraft(true);
    private void StartCraftDraft(bool clone)
    {
        if (_busy || (clone && (_detail is null || _detail.IsNew)) || !CanLeaveCraft()) return;
        try
        {
            var draft = _service.NewCraft(clone ? _detail!.Id : null);
            ShowDetail(draft);
            _selectedFromPins = false;
            RestoreSelection();
            _editing = true;
            UpdateControls();
            Status.Text = clone ? "Cloned craft draft ready. Apply to save as a new craft." : "New craft draft ready. Apply to save.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void AddMaterial_Click(object sender, RoutedEventArgs e) => AddComponent("craft_materials");
    private void AddProduct_Click(object sender, RoutedEventArgs e) => AddComponent("craft_products");
    private void AddComponent(string table)
    {
        if (!IsEditing || _detail is null || _items.SelectedItemId is not { } itemId) return;
        try
        {
            AddEditor(_service.NewComponent(table, _detail.Id, itemId, _temporaryId--));
            RefreshOverview();
            Status.Text = "Recipe row added to the draft. Adjust its amount and grade fields, then Apply.";
            UpdateControls();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void RemoveRow_Click(object sender, RoutedEventArgs e)
    {
        if (!IsEditing || sender is not Button { DataContext: CraftRecordEditor { CanRemove: true } editor }) return;
        _editors.Remove(editor);
        RefreshOverview();
        UpdateControls();
        Status.Text = "Recipe row removed from the draft. Apply to save.";
    }

    private bool CanLeaveCraft()
    {
        if (_busy) { Status.Text = "Wait for the craft operation to finish."; return false; }
        if (!HasChanges && !_conflicted) return true;
        var choice = MessageBox.Show(Window.GetWindow(this), "Apply changes to this craft before leaving it?", "Unsaved craft changes",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return choice == MessageBoxResult.No || (choice == MessageBoxResult.Yes && ApplyChanges());
    }
    public bool CanClose() => CanLeaveCraft() && _items.CanClose();
    private void SetBusy(bool value) { _busy = value; UpdateControls(); }
    private void UpdateControls()
    {
        SearchButton.IsEnabled = SearchText.IsEnabled = ProduceToggle.IsEnabled = UseToggle.IsEnabled = BothToggle.IsEnabled = Results.IsEnabled = !_busy;
        SearchButton.IsEnabled = !_busy && _filtersReady;
        foreach (var filter in CategoryFilters) filter.IsEnabled = !_busy && _filtersReady;
        Records.IsEnabled = !_busy;
        NewCraftButton.IsEnabled = !_busy;
        CloneCraftButton.IsEnabled = !_busy && _detail is { IsNew: false };
        ModeToggle.IsEnabled = !_busy && _detail is not null;
        ModeToggle.IsChecked = _editing;
        ModeToggle.Content = _editing ? "Edit" : "View";
        ApplyButton.IsEnabled = IsEditing && HasChanges && !_conflicted;
        DiscardButton.IsEnabled = !_busy && _detail is not null && (_editing || _conflicted);
        AddMaterialButton.IsEnabled = AddProductButton.IsEnabled = IsEditing && _items.SelectedItemId is not null && !_conflicted;
        SearchCount.Text = _hasSearched ? $"{_results.Count:N0} of {_total:N0} crafts" + (_loadingMore ? " - loading..." : "") : "No search yet";
        PropertyChanged?.Invoke(this, new(nameof(IsEditing)));
        PropertyChanged?.Invoke(this, new(nameof(EditVisibility)));
        UpdatePinControls();
    }

    private void NotifySkillInfo()
    {
        PropertyChanged?.Invoke(this, new(nameof(SkillFields)));
        PropertyChanged?.Invoke(this, new(nameof(SkillInfoVisibility)));
    }

    public string CaptureState() => JsonSerializer.Serialize(_pendingRestore ?? new ViewState(_items.CaptureState(), SearchText.Text,
        false, (int)ReadRelation(), _query, null, _relation, 1,
        _hasSearched, _detail, _editing, _editors.Select(e => e.Capture()).ToList(),
        null, null,
        _pins.Select(p => p.Id).ToList(), _selectedFromPins, ReadCategories(), _appliedCategories,
        _results.Count, FindScrollViewer(Results)?.VerticalOffset ?? 0));

    public void RestoreState(string state)
    {
        _pendingRestore = JsonSerializer.Deserialize<ViewState>(state);
        if (_pendingRestore is { } saved) _items.RestoreState(saved.ItemState);
    }

    private async void RestoreOnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loadedHandlerRunning) return;
        _loadedHandlerRunning = true;
        try { await LoadFiltersAndRestoreAsync(); }
        finally { _loadedHandlerRunning = false; }
    }

    private async Task LoadFiltersAndRestoreAsync()
    {
        if (!_filtersReady)
        {
            SetBusy(true);
            try
            {
                _categoryCatalog = await Task.Run(_service.GetCategories);
                SetCategories(new());
                _filtersReady = true;
            }
            catch (Exception ex) { Status.Text = ex.Message; return; }
            finally { SetBusy(false); }
        }
        if (_pendingRestore is not { } saved) return;
        _pendingRestore = null;
        SearchText.Text = saved.Search;
        SetRelation((CraftItemRelation)saved.RelationIndex);
        _query = saved.Query;
        _relation = saved.Relation;
        SetCategories(saved.Categories ?? new());
        _appliedCategories = _categoryCatalog!.Reconcile(saved.AppliedCategories ?? new());
        if (saved.HasSearched)
        {
            await SearchAsync();
            var loadedCount = saved.LoadedCount ?? (int)Math.Min(_total, (long)Math.Max(1, saved.Page) * 500);
            while (_hasMore && _results.Count < Math.Max(500, loadedCount)) await LoadMoreAsync();
            if (saved.SearchOffset > 0) _ = Dispatcher.BeginInvoke(() => FindScrollViewer(Results)?.ScrollToVerticalOffset(saved.SearchOffset));
        }
        SetBusy(true);
        try { await RestorePinsAsync(saved.PinnedIds ?? []); }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { SetBusy(false); }
        if (saved.Detail is not { } original) return;
        SetBusy(true);
        try
        {
            var current = original.IsNew ? original : await Task.Run(() => _service.Load(original.Id));
            ShowDetail(current);
            if (saved.Editing && (original.IsNew || !CraftService.SameSnapshot(original, original with { Records = saved.Records })))
            {
                _detail = original;
                _editors.Clear();
                foreach (var draft in saved.Records)
                {
                    var baseline = original.Records.FirstOrDefault(r => r.Key == draft.Key) ?? draft;
                    AddEditor(baseline);
                    foreach (var field in _editors[^1].Fields)
                    {
                        field.Value = CraftField.Format(draft.Values[field.Name]);
                        field.IsNull = draft.Values[field.Name] is null;
                    }
                    if (long.TryParse(CraftField.Format(draft.Values.GetValueOrDefault("id")), out var id))
                        _temporaryId = Math.Min(_temporaryId, id - 1);
                }
                _editing = true;
                _conflicted = !CraftService.SameSnapshot(original, current);
                Status.Text = _conflicted ? "This craft changed since the draft was saved. Discard and reload before applying." : "Unsaved craft draft restored.";
            }
            _selectedFromPins = saved.SelectedFromPins;
            RestoreSelection();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _settingSelection = false; NotifySkillInfo(); RefreshOverview(); SetBusy(false); }
    }

    public sealed record ViewState(string ItemState, string Search, bool UseItem, int RelationIndex,
        string Query, long? ItemId, CraftItemRelation Relation, int Page, bool HasSearched,
        CraftDetail? Detail, bool Editing, List<CraftRecord> Records, long? Actability = null,
        long? AppliedActability = null, List<long>? PinnedIds = null, bool SelectedFromPins = false,
        CraftCategoryFilter? Categories = null, CraftCategoryFilter? AppliedCategories = null,
        int? LoadedCount = null, double SearchOffset = 0);

    private static ScrollViewer? FindScrollViewer(DependencyObject element)
    {
        if (element is ScrollViewer viewer) return viewer;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindScrollViewer(System.Windows.Media.VisualTreeHelper.GetChild(element, i)) is { } found) return found;
        return null;
    }

    private SearchRow CreateSearchRow(CraftRow row)
    {
        BitmapSource? icon = null;
        try
        {
            icon = _iconFactory?.Invoke(row.IconFilename);
            if (icon is { IsFrozen: false, CanFreeze: true }) icon.Freeze();
        }
        catch (NotSupportedException) { }
        return new(row, icon);
    }
    public sealed record SearchRow(CraftRow Row, BitmapSource? Icon)
    {
        public long Id => Row.Id;
        public string Title => Row.Title;
        public string Enabled => Row.Enabled;
    }
}
