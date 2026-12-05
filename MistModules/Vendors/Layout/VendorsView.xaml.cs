// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;
using MistModules.Vendors.Services;
namespace MistModules.Vendors.Layout;

public partial class VendorsView : UserControl, IDataWindowSessionContent
{
    private readonly VendorsService _service;
    private readonly IItemContextContent _items;
    private readonly Func<string?, BitmapSource?>? _iconFactory;
    private readonly Dictionary<string, BitmapSource?> _icons = [];
    private Dictionary<long, VendorItem> _itemInfo = [];
    private Dictionary<long, string> _npcNames = [];
    private bool IsNew => _detail is { Id: < 0 };
    private readonly ObservableCollection<VendorSearchRow> _results = [];
    private readonly ObservableCollection<RowEditor> _goods = [];
    private readonly List<RowEditor> _other = [];
    private EntityDetail? _detail;
    private bool _busy, _loadingMore, _hasMore, _editing, _setting, _conflicted, _searched;
    private long _total, _temporaryId = -1;
    private string _query = "";
    private int _version;
    private ViewState? _restore;
    private IEnumerable<RowEditor> All => _other.Concat(_goods);
    private bool Dirty => _detail is not null && (IsNew || All.Any(r => r.Fields.Any(f => f.Dirty))
        || !All.Select(r => r.Record.Key).ToHashSet().SetEquals(_detail.Records.Select(r => r.Key)));

    public VendorsView(VendorsService service, FrameworkElement itemContext, Func<string?, BitmapSource?>? iconFactory = null)
    {
        InitializeComponent(); _service = service; _iconFactory = iconFactory;
        _items = itemContext as IItemContextContent ?? throw new ArgumentException(UiText.Get("Vendors.ItemContextRequired"), nameof(itemContext));
        ItemContext.Content = itemContext; Results.ItemsSource = _results; Goods.ItemsSource = _goods;
        NpcResults.ItemsSource = _npcResults;
        NpcResults.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(NpcResults_ScrollChanged));
        Results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Results_ScrollChanged));
        _items.SelectedItemChanged += _ => Update();
        _items.DetailsVisibilityChanged += ItemDetailsChanged;
        ItemDetailsChanged(_items.DetailsVisible);
        Loaded += OnLoaded; Update();
    }
    private void ItemDetailsChanged(bool visible)
    {
        visible = visible && FindNpcToggle.IsChecked != true;
        ItemColumn.MinWidth = visible ? 640 : 280;
        ItemColumn.Width = new GridLength(visible ? 640 : 300);
        LayoutRoot.MinWidth = visible ? 1350 : 1000;
    }
    private void Update()
    {
        if (_detail is not null) Title.Text = UiText.Format("Vendors.PackTitleWithCurrency", IsNew ? UiText.Get("Vendors.NewPackHeading") : "#" + _detail.Id, _detail.Name, PackCurrency());
        SearchButton.IsEnabled = SearchText.IsEnabled = Results.IsEnabled = !_busy;
        Count.Text = _searched ? UiText.Format(_loadingMore ? "Vendors.SearchResultLoadingCount" : "Vendors.SearchResultCount", _results.Count, _total) : UiText.Get("Vendors.NoSearchYet");
        ModeToggle.IsEnabled = !_busy && !_conflicted && _detail is not null;
        ModeToggle.IsChecked = _editing; ModeToggle.Content = _editing ? UiText.Get("Common.Edit") : UiText.Get("Common.View");
        ApplyButton.IsEnabled = !_busy && !_conflicted && _editing && Dirty;
        DiscardButton.IsEnabled = !_busy && _detail is not null;
        NewPackButton.IsEnabled = !_busy && !_conflicted;
        ClonePackButton.IsEnabled = !_busy && !_conflicted && _detail is not null && !IsNew;
        NpcResults.IsEnabled = NpcSearchButton.IsEnabled = NpcSearchText.IsEnabled = !_npcBusy;
        AddNpcButton.IsEnabled = !_busy && !_conflicted && _editing && _detail is not null
            && NpcResults.SelectedItem is EntitySearchRow npc && !_other.Any(r => r.Record.Table == "merchants" && r.Number("npc_id") == npc.Id);
        AddButton.IsEnabled = !_busy && !_conflicted && _editing && _detail is not null && _items.SelectedItemId.HasValue;
        RemoveButton.IsEnabled = !_busy && !_conflicted && _editing && Goods.SelectedItem is RowEditor;
        if (Goods.SelectedItem is RowEditor selected) PriceDescription.Text = UiText.Format("Vendors.InventoryPriceDescription", selected.Cost, selected.Currency, selected.PriceSource);
        else PriceDescription.Text = "";
        foreach (var f in All.SelectMany(r => r.Fields)) f.SetEditing(_editing && !_busy && !_conflicted);
    }
    private async void Search_Click(object sender, RoutedEventArgs e)
    { if (_busy || !CanLeave()) return; _query = SearchText.Text; await SearchAsync(); }
    private void SearchText_KeyDown(object sender, KeyEventArgs e)
    { if (e.Key == Key.Enter) { Search_Click(sender, e); e.Handled = true; } }
    private async Task SearchAsync()
    {
        ++_version; _busy = true; _hasMore = _loadingMore = false; Update(); Status.Text = UiText.Get("Vendors.SearchingVendorsStatus");
        try
        {
            var page = await Task.Run(() => _service.SearchVendors(_query));
            _setting = true; _results.Clear(); foreach (var row in page.Rows) _results.Add(row); Results.SelectedItem = null; _setting = false;
            _total = page.Total; _searched = true; _hasMore = page.Rows.Count == VendorsService.SearchBatchSize && _results.Count < _total;
            Show(null, [], []); if (_results.Count > 0) Results.ScrollIntoView(_results[0]);
            Status.Text = UiText.Format("Vendors.MatchingVendorPackCount", _total);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _setting = false; _busy = false; Update(); }
    }
    private async Task LoadMoreAsync()
    {
        if (_loadingMore || !_hasMore || _results.Count == 0) return;
        var version = _version; var query = _query; var after = _results[^1].Id; _loadingMore = true; Update();
        try
        {
            var page = await Task.Run(() => _service.SearchVendors(query, after, false));
            if (version != _version) return;
            foreach (var row in page.Rows) _results.Add(row);
            _hasMore = page.Rows.Count == VendorsService.SearchBatchSize && _results.Count < _total;
        }
        catch (Exception ex) { if (version == _version) { Status.Text = ex.Message; _hasMore = false; } }
        finally { if (version == _version) { _loadingMore = false; Update(); } }
    }
    private async void Results_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!_busy && e.ViewportHeight > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 5) await LoadMoreAsync();
    }
    private async void Results_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_setting || _busy || Results.SelectedItem is not VendorSearchRow row) return;
        if (!CanLeave()) { _setting = true; Results.SelectedItem = _results.FirstOrDefault(r => r.Id == _detail?.Id); _setting = false; return; }
        await LoadAsync(row.Id);
    }
    private async Task LoadAsync(long id)
    {
        _busy = true; Update();
        try
        {
            var loaded = await Task.Run(() => { var d = _service.Load(id); return (Detail: d, Info: _service.ItemInfo(d), Npcs: _service.LinkedNpcs(d)); });
            Show(loaded.Detail, loaded.Info, loaded.Npcs); Status.Text = UiText.Get("Vendors.VendorLoadedEditHint");
        }
        catch (Exception ex) { Show(null, [], []); Status.Text = ex.Message; }
        finally { _busy = false; Update(); }
    }
    private long PackNumber(string name) => _other.FirstOrDefault(r => r.Record.Table == "merchant_packs")?.Number(name) ?? 0;
    private string PackCurrency() => VendorPrice.CurrencyName(PackNumber("kind_id"), PackNumber("item_point_id"), _itemInfo.GetValueOrDefault(PackNumber("item_point_id"))?.Name);
    private BitmapSource? Icon(string? filename)
    {
        if (string.IsNullOrEmpty(filename) || _iconFactory is null) return null;
        if (!_icons.TryGetValue(filename, out var image)) _icons[filename] = image = _iconFactory(filename);
        return image;
    }
    private RowEditor CreateEditor(EntityRecord row, Dictionary<long, VendorItem> info)
    {
        var fields = row.Columns.Select(col => new FieldEditor(col, row.Values[col.Name], _service.IsDraftFieldReadOnly(row, col) || (row.Table == "merchant_goods" && col.Name == "item_id"))).ToList();
        var item = info.GetValueOrDefault(EntityValue.Number(row, "item_id")) ?? new(UiText.Format("Vendors.ItemIdFallback", EntityValue.Number(row, "item_id")), null, []);
        var editor = new RowEditor(row, fields, item.Name, Icon(item.IconFilename), () => VendorPrice.Resolve(PackNumber("kind_id"), PackNumber("item_point_id"),
            long.TryParse(fields.FirstOrDefault(f => f.Name == "cost")?.Value, out var cost) ? cost : 0, item, _itemInfo.GetValueOrDefault(PackNumber("item_point_id"))?.Name));
        foreach (var f in fields) f.PropertyChanged += (_, e) =>
        {
            if (!_setting && e.PropertyName is nameof(FieldEditor.Value) or nameof(FieldEditor.IsNull))
            {
                editor.Refresh();
                if (row.Table == "merchant_packs") { foreach (var good in _goods) good.Refresh(); RefreshLinkedNpcs(); }
                Update();
            }
        };
        return editor;
    }
    private void Show(EntityDetail? detail, Dictionary<long, VendorItem> info, List<EntitySearchRow> npcs)
    {
        _detail = detail; _itemInfo = info; _npcNames = npcs.ToDictionary(n => n.Id, n => n.Name);
        _editing = _conflicted = false; _goods.Clear(); _other.Clear(); GoodFields.ItemsSource = null;
        Properties.ItemsSource = null; Title.Text = detail is null ? UiText.Get("Vendors.SelectVendorForInventory") : UiText.Format("Vendors.PackTitle", detail.Id < 0 ? UiText.Get("Vendors.NewPackHeading") : "#" + detail.Id, detail.Name);
        Usage.Text = detail is null ? "" : UiText.Get("Vendors.InventoryChangesAffectLinkedNpcs");
        foreach (var row in detail?.Records ?? [])
        {
            var editor = CreateEditor(row, info);
            if (row.Table == "merchant_goods") _goods.Add(editor); else _other.Add(editor);
        }
        foreach (var good in _goods) good.Refresh();
        ShowProperties(); RefreshLinkedNpcs();
        _temporaryId = Math.Min(-2, All.Select(r => r.Record.Id).DefaultIfEmpty(0).Min() - 1);
        GoodDetails.Header = UiText.Get("Vendors.SelectInventoryRow"); Update();
    }
    private void RefreshLinkedNpcs()
    {
        var ids = _other.Where(r => r.Record.Table == "merchants").Select(r => r.Number("npc_id"))
            .Append(PackNumber("owner_npc_id")).Where(id => id > 0).Distinct().Order().ToArray();
        LinkedNpcs.ItemsSource = ids.Select(id => new EntitySearchRow(id, _npcNames.GetValueOrDefault(id) ?? UiText.Format("Vendors.NpcIdFallback", id))).ToList();
        LinkedNpcsExpander.Header = UiText.Format("Vendors.LinkedNpcCountHeading", ids.Length);
    }
    private void ShowProperties()
    {
        Properties.ItemsSource = (_other.FirstOrDefault(r => r.Record.Table == "merchant_packs")?.Fields ?? [])
            .Concat(_other.Where(r => r.Record.Table == "localized_texts" && EntityValue.Format(r.Record.Values.GetValueOrDefault("tbl_column_name")) == "name")
                .SelectMany(r => r.Fields.Where(f => f.Name == "en_us"))).ToList();
    }
    private void Goods_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = Goods.SelectedItem as RowEditor; GoodFields.ItemsSource = row?.Fields;
        GoodDetails.Header = row is null ? UiText.Get("Vendors.SelectInventoryRow") : UiText.Format("Vendors.InventoryRowHeading", row.Name, row.Record.Id); Update();
    }
    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!AddButton.IsEnabled || _detail is null || _items.SelectedItemId is not { } item) return;
        try
        {
            var record = _service.NewGood(_detail with { Records = All.Select(r => r.Capture()).ToList() }, item, _temporaryId--);
            var info = _service.ItemInfo(_detail with { Records = new[] { record }.Concat(_detail.Records.Where(r => r.Table == "merchant_packs")).ToList() });
            foreach(var pair in info) _itemInfo[pair.Key] = pair.Value;
            var editor = CreateEditor(record, info); _goods.Add(editor); InventoryExpander.IsExpanded = true; Goods.SelectedItem = editor; Update();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
    private void Remove_Click(object sender, RoutedEventArgs e)
    { if (RemoveButton.IsEnabled && Goods.SelectedItem is RowEditor row) { _goods.Remove(row); Update(); } }
    private async void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (ModeToggle.IsChecked == true) { _editing = true; Update(); }
        else if (CanLeave() && _detail is not null) { if (IsNew) Show(null, [], []); else await LoadAsync(_detail.Id); } else Update();
    }
    private async void Discard_Click(object sender, RoutedEventArgs e)
    { if (_detail is not null && !_busy && CanLeave()) { if (IsNew) Show(null, [], []); else await LoadAsync(_detail.Id); } }
    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!ApplyButton.IsEnabled || _detail is null) return;
        var original = _detail; List<EntityRecord> draft;
        try { draft = All.Select(r => r.Capture()).ToList(); } catch (Exception ex) { Status.Text = ex.Message; return; }
        _busy = true; Update();
        try
        {
            var saved = await Task.Run(() => { var d = _service.Save(original, draft); return (Detail: d, Info: _service.ItemInfo(d), Npcs: _service.LinkedNpcs(d)); });
            Show(saved.Detail, saved.Info, saved.Npcs); Status.Text = UiText.Get("Vendors.VendorChangesSavedStatus");
            var row = _results.FirstOrDefault(r => r.Id == saved.Detail.Id);
            if (row is not null) { _setting = true; _results[_results.IndexOf(row)] = new(saved.Detail.Id, saved.Detail.Name, PackCurrency(), _goods.Count); _setting = false; }
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _busy = false; Update(); }
    }
    private bool CanLeave() => !Dirty || MessageBox.Show(Window.GetWindow(this), UiText.Get("Vendors.DiscardUnappliedPrompt"), UiText.Get("Vendors.VendorDialogTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    public bool IsBusy => _busy || _npcBusy || _loadingMore || _items.IsBusy;
    public bool CanClose() => !_busy && !_npcBusy && CanLeave() && _items.CanClose();
    public string CaptureState() => JsonSerializer.Serialize(_restore ?? new ViewState(_query, _searched, _results.Count, _detail,
        All.Select(r => r.Record with { Values = r.Fields.ToDictionary(f => f.Name, f => (object?)(f.IsNull ? null : f.Value)) }).ToList(),
        _editing, _conflicted, (Goods.SelectedItem as RowEditor)?.Record.Key, _items.CaptureState(), FindNpcToggle.IsChecked == true, _npcQuery, _npcSearched, _npcResults.Count, (NpcResults.SelectedItem as EntitySearchRow)?.Id, LinkedNpcsExpander.IsExpanded, InventoryExpander.IsExpanded));
    public void RestoreState(string state) { _restore = JsonSerializer.Deserialize<ViewState>(state); if (IsLoaded) OnLoaded(this, new RoutedEventArgs()); }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_restore is not { } state) return; _restore = null;
        _items.RestoreState(state.Items); SetContext(state.NpcContext); LinkedNpcsExpander.IsExpanded = state.NpcsExpanded; InventoryExpander.IsExpanded = state.InventoryExpanded;
        _npcQuery = state.NpcQuery; NpcSearchText.Text = _npcQuery;
        if (state.NpcSearched) { await SearchNpcsAsync(); while (_npcHasMore && _npcResults.Count < state.NpcResultsCount) await LoadMoreNpcsAsync(); NpcResults.SelectedItem = _npcResults.FirstOrDefault(n => n.Id == state.SelectedNpc); }
        _query = state.Query; SearchText.Text = _query;
        if (state.Searched) await SearchAsync();
        _busy = true; Update();
        while (_hasMore && _results.Count < state.ResultsCount) await LoadMoreAsync();
        if (state.Original is not { } original) { _busy = false; Update(); return; }
        try
        {
            var loaded = await Task.Run(() => { var d = original.Id < 0 ? original : _service.Load(original.Id); return (Detail: d, Info: _service.ItemInfo(d), Npcs: _service.LinkedNpcs(original with { Records = state.Draft })); });
            if (!state.Conflicted && original.Id > 0 && EntityService.SameSnapshot(original, original with { Records = state.Draft }))
            {
                Show(loaded.Detail, loaded.Info, loaded.Npcs);
                _setting = true; Results.SelectedItem = _results.FirstOrDefault(r => r.Id == original.Id); _setting = false;
                Status.Text = UiText.Get("Vendors.WorkspaceRefreshedStatus"); return;
            }
            var conflicted = state.Conflicted || !EntityService.SameSnapshot(original, loaded.Detail);
            var draftInfo = await Task.Run(() => _service.ItemInfo(original with { Records = state.Draft }));
            Show(original, draftInfo, loaded.Npcs);
            _setting = true;
            // Keep the original baseline, including deleted and newly added draft rows.
            _goods.Clear(); _other.Clear();
            foreach (var record in state.Draft)
            {
                var baseline = original.Records.FirstOrDefault(r => r.Key == record.Key) ?? record;
                var editor = CreateEditor(baseline, draftInfo);
                foreach (var f in editor.Fields) { var value = record.Values[f.Name]; f.Value = EntityValue.Format(value); f.IsNull = value is null; }
                if (record.Table == "merchant_goods") _goods.Add(editor); else _other.Add(editor);
            }
            _setting = false; ShowProperties(); RefreshLinkedNpcs();
            _temporaryId = Math.Min(-1, All.Select(r => r.Record.Id).DefaultIfEmpty(0).Min() - 1);
            _setting = true; Results.SelectedItem = _results.FirstOrDefault(r => r.Id == original.Id); _setting = false;
            Goods.SelectedItem = _goods.FirstOrDefault(r => r.Record.Key == state.SelectedGood);
            _editing = state.Editing; _conflicted = conflicted;
            Status.Text = conflicted ? UiText.Get("Vendors.WorkspaceConflict") : UiText.Get("Vendors.WorkspaceRestoredStatus");
        }
        catch (Exception ex) { _conflicted = true; Status.Text = ex.Message; }
        finally { _setting = false; _busy = false; Update(); }
    }
    public sealed record ViewState(string Query, bool Searched, int ResultsCount, EntityDetail? Original, List<EntityRecord> Draft, bool Editing, bool Conflicted, string? SelectedGood, string Items, bool NpcContext = false, string NpcQuery = "", bool NpcSearched = false, int NpcResultsCount = 500, long? SelectedNpc = null, bool NpcsExpanded = false, bool InventoryExpanded = true);
    public sealed class RowEditor(EntityRecord record, List<FieldEditor> fields, string name, BitmapSource? icon, Func<VendorPrice> price) : INotifyPropertyChanged
    {
        public EntityRecord Record => record;
        public List<FieldEditor> Fields => fields;
        public string Name => name;
        private string Value(string column) => Fields.FirstOrDefault(f => f.Name == column)?.Value ?? "";
        public string ItemId => Value("item_id");
        public BitmapSource? Icon => icon;
        public long Number(string name) => long.TryParse(Value(name), out var number) ? number : 0;
        public string Cost => price().Amount;
        public string Currency => price().Currency;
        public string PriceSource => price().Source;
        public string Enabled => Value("enable");
        public string Order => Value("view_order");
        public EntityRecord Capture() => record with { Values = Fields.ToDictionary(f => f.Name, f => f.Capture()) };
        public void Refresh() { foreach (var p in new[] { nameof(ItemId), nameof(Cost), nameof(Currency), nameof(PriceSource), nameof(Enabled), nameof(Order) }) PropertyChanged?.Invoke(this, new(p)); }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    public sealed class FieldEditor(EntityColumn column, object? original, bool locked) : INotifyPropertyChanged
    {
        private string _value = EntityValue.Format(original);
        private bool _null = original is null, _editing;
        public string Name => column.Name;
        public string DisplayName => Name switch
        {
            "cost" => UiText.Get("Vendors.CostOverrideField"),
            "en_us" => UiText.Get("Vendors.EnglishNameField"),
            "id" => UiText.Get("Common.Id"),
            "name" => UiText.Get("Common.Name"),
            "item_id" => UiText.Get("Vendors.ItemIdHeading"),
            "kind_id" => UiText.Get("Vendors.FieldShopKindId"),
            "owner_npc_id" => UiText.Get("Vendors.FieldOwnerNpcId"),
            "item_point_id" => UiText.Get("Vendors.FieldCurrencyItemId"),
            "merchant_pack_id" => UiText.Get("Vendors.FieldPackId"),
            "purchase_type_id" => UiText.Get("Vendors.FieldPurchaseTypeId"),
            "purchase_limit" => UiText.Get("Vendors.FieldPurchaseLimit"),
            "grade_id" => UiText.Get("Vendors.FieldGradeId"),
            "npc_id" => UiText.Get("Vendors.FieldNpcId"),
            "view_order" => UiText.Get("Vendors.FieldDisplayOrder"),
            "enable" => UiText.Get("Vendors.EnabledHeading"),
            _ => Name
        };
        public string Hint => Name == "cost" ? UiText.Get("Vendors.CostOverrideHint") : column.Type;
        public bool IsEditing => _editing;
        public string Value { get => _value; set { if (_value == value) return; _value = value; Changed(nameof(Value)); } }
        public bool IsNull { get => _null; set { if (_null == value) return; _null = value; Changed(nameof(IsNull)); Changed(nameof(HasValue)); } }
        public bool Dirty => IsNull != (original is null) || (!IsNull && Value != EntityValue.Format(original));
        public bool IsReadOnly => locked || !_editing;
        public bool CanSetNull => !IsReadOnly && !column.NotNull;
        public bool HasValue => !IsNull;
        public object? Capture() => !Dirty ? original : EntityValue.Parse(column, Value, IsNull, original);
        public void SetEditing(bool editing) { if (_editing == editing) return; _editing = editing; Changed(nameof(IsReadOnly)); Changed(nameof(CanSetNull)); Changed(nameof(IsEditing)); }
        private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
