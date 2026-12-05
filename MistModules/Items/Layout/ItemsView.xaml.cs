// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using MistCore.Data.Imaging;
using MistModules.Contracts;
using MistModules.Items.Services;
using System.Collections.ObjectModel;
using MistUi;

namespace MistModules.Items.Layout;

public partial class ItemsView : UserControl, IItemContextContent
{
    private readonly ItemService _service;
    private readonly IconLoader? _icons;
    private ItemDetail? _detail;
    private List<ItemField> _fields = [];
    private bool _editing, _busy, _settingSelection;
    private VirtualSearchResults<SearchRow>? _results;
    private long? _category;
    private bool _filtersReady, _loadedHandlerRunning;
    private long _total;
    private string _query = "";
    private int? _type;
    private bool _hasSearched;
    private readonly bool _assetLookup;
    private ViewState? _pendingRestore;
    private int _requestVersion;
    private List<Draft>? _conflictedDrafts;
    public bool HasChanges => _fields.Any(f => f.IsDirty);
    private readonly bool _selectionOnly;
    private long? _selectedContextItemId;
    public long? SelectedItemId => _selectionOnly ? _selectedContextItemId : _detail?.Id;
    public event Action<long?>? SelectedItemChanged;
    public event Action<long>? ItemActivated;
    public bool DetailsVisible => DetailsToggle.IsChecked == true;
    public event Action<bool>? DetailsVisibilityChanged;
    private GridLength _detailWidth = new(2, GridUnitType.Star);

    private void DetailsToggle_Click(object sender, RoutedEventArgs e) => SetDetailsVisible(DetailsVisible);

    private void SetDetailsVisible(bool visible)
    {
        if (!visible && DetailColumn.Width.Value > 0) _detailWidth = DetailColumn.Width;
        DetailsToggle.IsChecked = visible;
        DetailColumn.MinWidth = visible ? 340 : 0;
        DetailColumn.Width = visible ? _detailWidth : new GridLength(0);
        DetailSplitterColumn.Width = new GridLength(visible ? 8 : 0);
        DetailPanel.Visibility = DetailSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        DetailsVisibilityChanged?.Invoke(visible);
    }

    public ItemsView(ItemService service, IconLoader? icons = null, ITextClipboard? clipboard = null,
        IReadOnlyList<string>? listColumns = null, bool detailsVisible = true, bool assetLookup = false, bool selectionOnly = false)
    {
        InitializeComponent();
        InstallPromptContext();
        _assetLookup = assetLookup; _selectionOnly = selectionOnly;
        if (selectionOnly) DetailsToggle.Visibility = Visibility.Collapsed;
        if (assetLookup)
        {
            SearchHeading.Text = UiText.Get("Items.FindByAssetHeading");
            SearchText.ToolTip = UiText.Get("Items.AssetFilenameSearchTooltip");
        }
        SetListColumns(listColumns ?? ["Icon", "Id", "Name", "Level"]);
        SetDetailsVisible(detailsVisible && !selectionOnly);
        _service = service;
        _icons = icons;
        _clipboard = clipboard ?? new WindowsTextClipboard();
        Results.MouseDoubleClick += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(Results, e.OriginalSource as DependencyObject) is DataGridRow && Results.SelectedItem is VirtualSearchResults<SearchRow>.Slot { Row: { } row }) ItemActivated?.Invoke(row.Id);
        };
        PinnedResults.MouseDoubleClick += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(PinnedResults, e.OriginalSource as DependencyObject) is DataGridRow && PinnedResults.SelectedItem is SearchRow row) ItemActivated?.Invoke(row.Id);
        };
        PinnedResults.ItemsSource = _pins;
        Results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Results_ScrollChanged));
        CategoryFilter.ItemsSource = new List<ItemCategory> { new(-1, UiText.Get("Items.AllItemCategoriesFilter")) };
        CategoryFilter.SelectedIndex = 0;
        TypeFilter.ItemsSource = new[] { new ItemType(-1, UiText.Get("Items.AllItemTypesFilter"), null, null) }
            .Concat(service.Types).ToList();
        TypeFilter.SelectedIndex = 0;
        Loaded += async (_, _) =>
        {
            if (_loadedHandlerRunning) return;
            _loadedHandlerRunning = true;
            try
            {
            if (!_filtersReady)
            {
                SetBusy(true);
                _filterCatalog = await Task.Run(() => _service.GetFilterCatalog(assetLookup: _assetLookup));
                UpdateItemFilters();
                _filtersReady = true;
                SetBusy(false);
            }
            if (_pendingRestore is not { } state) return;
            _pendingRestore = null;
            SearchText.Text = state.Search;
            SetDetailsVisible(state.DetailsVisible && !_selectionOnly);
            _filterCatalog = await Task.Run(() => _service.GetFilterCatalog(state.Query, _assetLookup));
            _settingFilters = true;
            TypeFilter.ItemsSource = _filterCatalog.GetTypes(null);
            CategoryFilter.ItemsSource = _filterCatalog.GetCategories(null);
            TypeFilter.SelectedItem = ((IEnumerable<ItemType>)TypeFilter.ItemsSource)
                .FirstOrDefault(t => t.Id == (state.Type ?? -1));
            _query = state.Query;
            _type = state.AppliedType;
            _category = state.AppliedCategory;
            CategoryFilter.SelectedItem = ((IEnumerable<ItemCategory>)CategoryFilter.ItemsSource)
                .FirstOrDefault(c => c.Id == (state.Category ?? -1));
            _settingFilters = false;
            UpdateItemFilters();
            await RestorePinsAsync(state.PinnedIds ?? []);
            if (state.HasSearched)
            {
                await SearchAsync();
                if (_results is { } restored)
                {
                    await restored.LoadRangeAsync(state.SearchOffset);
                    if (state.SelectedResultIndex is { } index) await restored.LoadRangeAsync(index);
                }
            }
            _selectedFromPins = state.SelectedFromPins;
            _settingSelection = true;
            Results.SelectedItem = _selectedFromPins ? null : _results?.Find(r => r.Id == state.ItemId);
            PinnedResults.SelectedItem = _selectedFromPins ? _pins.FirstOrDefault(r => r.Id == state.ItemId) : null;
            _settingSelection = false;
            if (state.ItemId is { } id && _detail?.Id != id) await LoadItemAsync(id);
            if (_detail is not null && state.Editing)
            {
                foreach (var draft in state.Drafts)
                {
                    var field = _fields.FirstOrDefault(f => f.RecordKey == draft.RecordKey && f.Name == draft.Column);
                    if (field is null || field.IsReadOnly)
                    {
                        _conflictedDrafts = state.Drafts;
                        continue;
                    }
                    if (ItemField.Format(field.Original) != draft.Original
                        || (field.Original is null) != draft.OriginalIsNull)
                        _conflictedDrafts = state.Drafts;
                    field.Value = draft.Value;
                    field.IsNull = draft.IsNull;
                }
                _editing = true;
                UpdateControls();
                if (_conflictedDrafts is not null)
                    Status.Text = UiText.Get("Items.RestoredDraftEditConflictStatus");
            }
            if (state.SearchOffset > 0) _ = Dispatcher.BeginInvoke(() => FindScrollViewer(Results)?.ScrollToVerticalOffset(state.SearchOffset));
            }
            catch (Exception ex) { Status.Text = UiText.Format("Items.LoadItemsWorkspaceError", ex.Message); SetBusy(false); }
            finally { _loadedHandlerRunning = false; }
        };
        UpdateControls();
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !_filtersReady || !CanLeaveItem()) return;
        _query = SearchText.Text;
        SetBusy(true);
        try
        {
            _filterCatalog = await Task.Run(() => _service.GetFilterCatalog(_query, _assetLookup));
            UpdateItemFilters();
        }
        catch (Exception ex) { Status.Text = UiText.Format("Items.LoadItemFiltersError", ex.Message); return; }
        finally { SetBusy(false); }
        _type = TypeFilter.SelectedItem is ItemType { Id: >= 0 } t ? t.Id : null;
        _category = CategoryFilter.SelectedItem is ItemCategory { Id: >= 0 } category ? category.Id : null;
        await SearchAsync();
    }

    private void SearchText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_busy) { Search_Click(sender, e); e.Handled = true; }
    }

    private async void Results_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_results is { } rows && ReferenceEquals(e.OriginalSource, FindScrollViewer(Results)))
            await rows.LoadViewportAsync(e);
    }

    private async Task SearchAsync(long? selectId = null)
    {
        var version = ++_requestVersion;
        SetBusy(true);
        Status.Text = UiText.Get("Items.SearchingItemsStatus");
        try
        {
            var query = _query; var type = _type; var category = _category; var assetLookup = _assetLookup;
            var (result, rows) = await Task.Run(() =>
            {
                var found = _service.Search(query, type, 1, VirtualSearchResults<SearchRow>.PageSize, categoryId: category, assetLookup: assetLookup);
                return (found, found.Rows.Select(r => new SearchRow(r, LoadIcon(r.IconFilename))).ToList());
            });
            if (version != _requestVersion) return;
            _total = result.Total;
            _hasSearched = true;
            _settingSelection = true;
            _results = new(result.Total, rows, async page => await Task.Run(() =>
                _service.Search(query, type, page, VirtualSearchResults<SearchRow>.PageSize, categoryId: category, includeTotal: false, assetLookup: assetLookup)
                    .Rows.Select(r => new SearchRow(r, LoadIcon(r.IconFilename))).ToList()),
                ex => { if (version == _requestVersion) Status.Text = UiText.Format("Items.LoadItemSearchPageError", ex.Message); });
            Results.ItemsSource = _results;
            Results.SelectedItem = _results.Find(r => r.Id == selectId);
            PinnedResults.SelectedItem = null;
            _selectedFromPins = false;
            _settingSelection = false;
            FindScrollViewer(Results)?.ScrollToTop();
            ShowDetail(null);
            Status.Text = UiText.Format("Items.MatchingItemsStatus", result.Total);
            if (selectId is { } id) await LoadItemAsync(id);
        }
        catch (Exception ex) { Status.Text = UiText.Format("Items.SearchItemsError", ex.Message); }
        finally { if (version == _requestVersion) SetBusy(false); }
    }

    private async void NewItem_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !CanLeaveItem()) return;
        try
        {
            SetBusy(true);
            var categories = await Task.Run(() => _service.GetCategories());
            var window = new ItemCreateWindow(categories, _service.CanEditSource, _service.EditLanguage) { Owner = Window.GetWindow(this) };
            if (window.ShowDialog() != true) return;
            var name = window.ItemName;
            var description = window.Description;
            var category = window.CategoryId;
            var id = await Task.Run(() => _service.CreateItem(name, description, category));
            _selectedFromPins = false;
            await LoadItemAsync(id);
            if (_detail?.Id == id) Status.Text = UiText.Format("Items.ItemCreatedStatus", id);
        }
        catch (Exception ex) { Status.Text = UiText.Format("Items.CreateItemError", ex.Message); }
        finally { SetBusy(false); }
    }

    private async void Results_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingSelection || _results is not { } results
            || Results.SelectedItem is not VirtualSearchResults<SearchRow>.Slot slot) return;
        if (slot.Row is null) await results.LoadRangeAsync(slot.Index);
        if (!ReferenceEquals(Results.SelectedItem, slot) || slot.Row is not { } row || _busy) return;
        await SelectItemAsync(row, fromPins: false);
    }

    private async Task LoadItemAsync(long id)
    {
        if (_selectionOnly)
        {
            _selectedContextItemId = id; SelectedItemChanged?.Invoke(id); Status.Text = UiText.Format("Items.ItemSelectedForMaterialStatus", id); UpdateControls(); return;
        }
        SetBusy(true);
        try
        {
            var (detail, icon) = await Task.Run(() =>
            {
                var loaded = _service.Load(id);
                var baseRow = loaded.Records[0].Values;
                var iconId = baseRow.GetValueOrDefault("icon_id");
                return (loaded, LoadIcon(_service.GetIconFilename(iconId)));
            });
            ShowDetail(detail);
            DetailIcon.Source = icon;
            Status.Text = UiText.Get("Items.ItemLoadedStatus");
        }
        catch (Exception ex) { ShowDetail(null); Status.Text = UiText.Format("Items.LoadItemDetailsError", ex.Message); }
        finally { SetBusy(false); }
    }

    private void ShowDetail(ItemDetail? detail)
    {
        var previousId = SelectedItemId;
        if (_selectionOnly) _selectedContextItemId = detail?.Id;
        _detail = detail;
        _editing = false;
        _conflictedDrafts = null;
        _fields = detail?.Records.OrderBy(r => r.Key.StartsWith("localized:") ? 0 : 1)
            .SelectMany(r => r.Columns.Where(c => r.Table != "localized_texts"
                || c.Name is not ("id" or "tbl_name" or "tbl_column_name" or "idx")).Select(c => new ItemField
        {
            Table = r.Table, RecordKey = r.Key, Column = c, Original = r.Values[c.Name],
            Value = ItemField.Format(r.Values[c.Name]), IsNull = r.Values[c.Name] is null
        })).ToList() ?? [];
        foreach (var field in _fields) field.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ItemField.Value) or nameof(ItemField.IsNull)) UpdateControls();
        };
        NameEditor.DataContext = _fields.FirstOrDefault(f => f.RecordKey == "localized:name" && f.Name == _service.EditLanguage);
        DescriptionEditor.DataContext = _fields.FirstOrDefault(f => f.RecordKey == "localized:description" && f.Name == _service.EditLanguage);
        var view = new ListCollectionView(_fields.Where(f => f.Table != "localized_texts"
            && !(f.Table == "items" && f.Name is "name" or "description")).ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ItemField.Group)));
        Fields.ItemsSource = view;
        References.ItemsSource = detail?.References;
        AssetResults.ItemsSource = detail?.Assets?.Assets;
        var armorIds = detail?.Assets?.ArmorAssetIds;
        ArmorAssetIdsText.Text = armorIds is { Count: > 0 } ? UiText.Format("Items.ArmorAssetIdsLabel", string.Join(", ", armorIds)) : "";
        ArmorAssetIdsText.Visibility = armorIds is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        AssetSection.Visibility = detail?.Assets is { } assets && (assets.ArmorAssetIds.Count > 0 || assets.Assets.Count > 0)
            ? Visibility.Visible : Visibility.Collapsed;
        ItemTitle.Text = detail?.Name ?? UiText.Get("Items.SelectItemForDetailsHint");
        ItemIdText.Text = detail is null ? "" : UiText.Format("Items.ItemIdDetailLabel", detail.Id);
        var description = detail is null ? null : _service.DisplayText(detail.Records.First(r => r.Key == "localized:description").Values);
        DescriptionText.Text = ItemField.Format(description);
        if (string.IsNullOrEmpty(DescriptionText.Text))
            DescriptionText.Text = ItemField.Format(detail?.Records[0].Values.GetValueOrDefault("description"));
        if (detail is null) DetailIcon.Source = null;
        SetPreview(detail);
        UpdateControls();
        if (previousId != detail?.Id) SelectedItemChanged?.Invoke(detail?.Id);
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (ModeToggle.IsChecked == true) { _editing = true; UpdateControls(); return; }
        if (!CanLeaveItem()) { ModeToggle.IsChecked = true; return; }
        if (_detail is not null)
        {
            try { ShowDetail(_service.Load(_detail.Id)); }
            catch (Exception ex) { Status.Text = UiText.Format("Items.ReturnToItemViewModeError", ex.Message); ModeToggle.IsChecked = true; }
        }
    }
    private void Apply_Click(object sender, RoutedEventArgs e) => ApplyChanges();
    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_detail is null) return;
        try { ShowDetail(_service.Load(_detail.Id)); Status.Text = UiText.Get("Items.DiscardedItemChangesStatus"); }
        catch (Exception ex) { Status.Text = UiText.Format("Items.DiscardItemChangesError", ex.Message); }
    }

    private bool ApplyChanges()
    {
        CommitFields();
        if (_detail is null) return true;
        if (_conflictedDrafts is not null)
        {
            Status.Text = UiText.Get("Items.RestoredDraftApplyConflictStatus");
            return false;
        }
        try
        {
            var changes = _fields.Where(f => f.IsDirty).Select(f =>
                new ItemChange(f.RecordKey, f.Name, f.IsNull ? null : f.Value)).ToList();
            _service.Apply(_detail, changes);
            ShowDetail(_service.Load(_detail.Id));
            // Update the visible result immediately after a localized name edit.
            RefreshItemRows();
            Status.Text = UiText.Get("Items.AppliedItemChangesStatus");
            return true;
        }
        catch (Exception ex) { Status.Text = UiText.Format("Items.ApplyItemChangesError", ex.Message); return false; }
    }

    private void SetNull_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: ItemField field } && field.CanSetNull) field.IsNull = true;
    }

    private void SetEmpty_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: ItemField field } && field.CanSetNull)
        {
            field.Value = "";
            field.IsNull = false;
        }
    }

    private void CommitFields()
    {
        if (Keyboard.FocusedElement is TextBox text) text.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private bool CanLeaveItem()
    {
        CommitFields();
        if (!HasChanges && _conflictedDrafts is null) return true;
        var result = MessageBox.Show(Window.GetWindow(this), UiText.Get("Items.ConfirmApplyItemChanges"),
            UiText.Get("Items.UnsavedItemChangesDialogTitle"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return result == MessageBoxResult.No || (result == MessageBoxResult.Yes && ApplyChanges());
    }

    public bool IsBusy => _busy;
    public bool CanClose() => CanLeaveItem();

    private void SetBusy(bool busy) { _busy = busy; UpdateControls(); }

    private void UpdateItemCommand()
    {
        var values = _detail?.Records.FirstOrDefault(r => r.Key == "items")?.Values;
        var stackSize = ItemField.Format(values?.GetValueOrDefault("max_stack_size"));
        if (long.TryParse(stackSize, out var maxStackSize) && maxStackSize > 1000) stackSize = "1000";
        var grade = ItemField.Format(values?.GetValueOrDefault("fixed_grade"));
        ItemCommandRun.Text = _detail is null || string.IsNullOrEmpty(stackSize)
            ? ""
            : $"/item add self {ItemField.Format(_detail.Id)} {stackSize}"
                + (string.IsNullOrEmpty(grade) || grade is "-1" or "0" ? "" : $" {grade}");
        ItemCommandText.Visibility = string.IsNullOrEmpty(ItemCommandRun.Text) ? Visibility.Collapsed : Visibility.Visible;
        ItemCommandLink.IsEnabled = !_busy;
    }

    private void CopyItemCommand_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || string.IsNullOrEmpty(ItemCommandRun.Text)) return;
        try
        {
            _clipboard.SetText(ItemCommandRun.Text);
            Status.Text = UiText.Get("Items.CopiedItemCommandStatus");
        }
        catch (Exception ex) { Status.Text = UiText.Format("Items.CopyItemCommandError", ex.Message); }
    }

    private void UpdateControls()
    {
        SearchButton.IsEnabled = !_busy && _filtersReady;
        NewItemButton.Visibility = _assetLookup || _selectionOnly ? Visibility.Collapsed : Visibility.Visible;
        NewItemButton.IsEnabled = !_busy && _filtersReady;
        // Keep text selection and its context menu available during a search.
        // The in-flight request uses _query, not edits to the visible text box.
        TypeFilter.IsEnabled = CategoryFilter.IsEnabled = Results.IsEnabled = PinnedResults.IsEnabled = !_busy;
        SearchCount.Text = !_hasSearched ? UiText.Get("Items.NoSearchYetStatus") : _total == 1 ? UiText.Get("Items.SingleItemResultCount") : UiText.Format("Items.MultipleItemResultCount", _total);
        UpdateItemCommand();
        ModeToggle.IsEnabled = !_busy && _detail is not null;
        ModeToggle.IsChecked = _editing;
        ModeToggle.Content = _editing ? UiText.Get("Common.Edit") : UiText.Get("Common.View");
        ApplyButton.IsEnabled = !_busy && _editing && HasChanges;
        DiscardButton.IsEnabled = !_busy && _editing;
        foreach (var field in _fields)
              field.IsEditing = _editing && !_busy && (_service.CanEditSource || field.Table == "localized_texts");
        ModeText.Text = HasChanges ? UiText.Get("Items.UnsavedItemChangesStatus") : _service.CanEditSource ? UiText.Get("Items.ItemDetailsHeading") : UiText.Get("Items.ItemTranslationsAndDraftsModeNote");
        ItemTitle.Visibility = _editing ? Visibility.Collapsed : Visibility.Visible;
        DescriptionText.Visibility = _editing ? Visibility.Collapsed : Visibility.Visible;
        UpdatePinControls();
    }

    private int? ResultIndex => Results.SelectedItem is VirtualSearchResults<SearchRow>.Slot { Row: not null } slot
        ? slot.Index : null;

    public string CaptureState()
    {
        if (_pendingRestore is not null) return JsonSerializer.Serialize(_pendingRestore);
        CommitFields();
        return JsonSerializer.Serialize(new ViewState(SearchText.Text,
            TypeFilter.SelectedItem is ItemType { Id: >= 0 } t ? t.Id : null,
            _query, _type, 1, _hasSearched, SelectedItemId, _editing,
            _conflictedDrafts ?? _fields.Where(f => f.IsDirty).Select(f => new Draft(f.RecordKey, f.Name,
                f.Value, f.IsNull, ItemField.Format(f.Original), f.Original is null)).ToList(),
            CategoryFilter.SelectedItem is ItemCategory { Id: >= 0 } category ? category.Id : null,
            _category, _pins.Select(p => p.Id).ToList(), _selectedFromPins, 0,
            FindScrollViewer(Results)?.VerticalOffset ?? 0, DetailsVisible,
            ResultIndex));
    }

    public void RestoreState(string state) => _pendingRestore = JsonSerializer.Deserialize<ViewState>(state);
    public sealed record Draft(string RecordKey, string Column, string Value, bool IsNull,
        string Original, bool OriginalIsNull);
    public sealed record ViewState(string Search, int? Type, string Query, int? AppliedType,
        int Page, bool HasSearched, long? ItemId, bool Editing, List<Draft> Drafts,
        long? Category = null, long? AppliedCategory = null, List<long>? PinnedIds = null,
        bool SelectedFromPins = false, int LoadedCount = 500, double SearchOffset = 0, bool DetailsVisible = true, int? SelectedResultIndex = null);

    private BitmapSource? LoadIcon(string? filename)
    {
        try { return _icons?.Load(filename) is { } image ? DdsBitmap.Create(image) : null; }
        catch (NotSupportedException) { return null; }
    }

    public sealed record SearchRow(ItemRow Row, BitmapSource? Icon)
    {
        public long Id => Row.Id;
        public string Name => Row.Name;
        public long Level => Row.Level;
    }
}
