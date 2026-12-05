// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using MistModules.Contracts;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed partial class EquipmentCraftingView : UserControl, IDataWindowSessionContent
{
    public sealed record Draft(EquipmentCraftRow Product, CraftDetail Original, List<CraftRecord> Records);
    public sealed record Workspace(string ItemState, string Query, List<Draft> Drafts, long[] Set, long? Current, int Basis, int Unit, int Scaling, long? SetId = null, int Navigation = 0, string? Slot = null, CraftCategoryFilter? Categories = null, long? EquipmentSlot = null, List<EquipmentSetEditor.SavedBoard>? Boards = null, long? ActiveBoard = null, bool NavigatorCollapsed = false, double SearchWidth = 300);
    public sealed class Material : INotifyPropertyChanged
    {
        public required CraftRecord Record { get; init; }
        public required string Name { get; init; }
        public BitmapSource? Icon { get; init; }
        public decimal? UnitPrice { get; init; }
        public string PriceNote { get; init; } = "";
        private long _amount;
        public long Amount { get => _amount; set { if (value < 1) throw new ArgumentOutOfRangeException(nameof(value), UiText.Get("Crafts.EquipmentQuantityMustBePositive")); _amount = value; PropertyChanged?.Invoke(this, new(nameof(Amount))); PropertyChanged?.Invoke(this, new(nameof(Total))); } }
        public string PriceStatus => UnitPrice is not null ? UiText.Get("Crafts.AuctionBotPriceSource") : UiText.Get("Crafts.CheckMaterialPrice");
        public decimal? Total => UnitPrice * Amount;
        public CraftRecord Capture() => Record with { Values = new(Record.Values) { ["amount"] = Amount } };
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    private readonly EquipmentCraftSetStore _sets;
    private readonly ComboBox _setPicker = new() { DisplayMemberPath = "Name", MinWidth = 200 };
    private readonly TextBox _setName = new() { MinWidth = 180, ToolTip = UiText.Get("Crafts.NewArmourSetNameHint") };
    private readonly TextBlock _setInfo = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4) };
    private readonly CraftService _service;
    private readonly IItemContextContent _items;
    private readonly Func<string?, BitmapSource?> _icons;
    private readonly Dictionary<long, Draft> _drafts = [];
    private readonly ObservableCollection<RecipeSearchResult> _results = [];
    private readonly ObservableCollection<EquipmentCraftRow> _set = [];
    private readonly ObservableCollection<Material> _materials = [];
    private readonly TextBox _query = new() { MinWidth = 180 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
    private readonly TextBlock _budget = new() { FontSize = 18, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8) };
    private readonly TextBlock _heading = new() { FontSize = 20, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8) };
    private readonly ComboBox _basis = new() { ItemsSource = new[] { UiText.Get("Crafts.MaterialPriceFloorBasis"), UiText.Get("Crafts.MaterialPriceMidpointBasis"), UiText.Get("Crafts.MaterialPriceCeilingBasis") }, Width = 110, ToolTip = UiText.Get("Crafts.MaterialPriceBasisHint") };
    private readonly DataGrid _rows = new() { AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Single };
    private EquipmentCraftRow? _current;
    private bool _busy, _more, _building;
    private string _appliedQuery = "";
    private long _temporary = -1;
    public bool IsBusy => _busy || _items.IsBusy;
    public EquipmentCraftingView(CraftService service, FrameworkElement itemContext, Func<string?, BitmapSource?> icons, EquipmentCraftSetStore sets)
    {
        _sets = sets; _service = service; _items = (IItemContextContent)itemContext; _icons = icons;
        BuildLayout(itemContext);
        _basis.SelectionChanged += (_, _) => Run(ChangePriceBasis);
        _setPicker.ItemsSource = _sets.List();
        _setPicker.SelectionChanged += (_, _) => Run(ChangeSetSelection);
        _basis.SelectedIndex = 2;
        _items.SelectedItemChanged += _ => UpdateActions();
        UpdateActions();
    }
    private void Run(Action action) { try { if (!_busy) action(); } catch (Exception ex) { _status.Text = ex.Message; } finally { UpdateActions(); } }
    private async Task Search(bool reset)
    {
        if (_busy) return; _busy = true; UpdateActions();
        try { await LoadEquipmentFilters(); if (reset) { _appliedQuery = _query.Text; _appliedEquipmentCategories = _equipmentCategories; _appliedSlotId = (_equipmentSlotFilter.SelectedItem as EquipmentSlotFilter)?.Id; _results.Clear(); } var rows = await Task.Run(() => _service.SearchEquipment(_appliedQuery, reset ? 0 : _results.LastOrDefault()?.ProductRowId ?? 0, _appliedEquipmentCategories.B is null && _appliedEquipmentCategories.C is null && _appliedEquipmentCategories.D is null ? null : _appliedEquipmentCategories, _appliedSlotId).Select(p => new RecipeSearchResult(p, _icons(p.IconFilename))).ToList()); foreach (var row in rows) _results.Add(row); _more = rows.Count == 500; _status.Text = UiText.Format("Crafts.LoadedEquipmentRecipeCount", _results.Count); }
        catch (Exception ex) { _status.Text = ex.Message; } finally { _busy = false; UpdateActions(); }
    }
    private void Commit()
    {
        foreach (var input in QuantityInputs(_rows))
        {
            input.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            if (Validation.GetHasError(input)) throw new InvalidOperationException(UiText.Get("Crafts.EquipmentQuantityWholeNumberRequired"));
        }
        if (!_rows.CommitEdit(DataGridEditingUnit.Cell, true) || !_rows.CommitEdit(DataGridEditingUnit.Row, true))
            throw new InvalidOperationException(UiText.Get("Crafts.CorrectInvalidEquipmentQuantity"));
    }
    private static IEnumerable<TextBox> QuantityInputs(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is TextBox text && text.DataContext is Material) yield return text;
            foreach (var descendant in QuantityInputs(child)) yield return descendant;
        }
    }
    private void Stash()
    {
        if (_current is null || !_drafts.TryGetValue(_current.CraftId, out var draft)) return;
        _drafts[_current.CraftId] = draft with { Records = draft.Records.Where(r => r.Table != "craft_materials").Concat(_materials.Select(m => m.Capture())).ToList() };
    }
    private void Open(EquipmentCraftRow product)
    {
        Commit(); Stash(); _current = product;
        if (!_drafts.ContainsKey(product.CraftId)) { var detail = _service.Load(product.CraftId); _drafts[product.CraftId] = new(product, detail, detail.Records); }
        _heading.Text = product.Name;
        _recipeMeta.Text = UiText.Format("Crafts.EquipmentRecipeMetadata", Title(product.Slot), product.Level, product.Grade, product.CraftId);
        _productIcon.Source = _icons(product.IconFilename);
        _editor.Visibility = Visibility.Visible; _empty.Visibility = Visibility.Collapsed;
        ShowMaterials(false); UpdateActions();
    }
    private void ShowMaterials(bool stash = true)
    {
        if (_current is null) return;
        var selectedKey = (_rows.SelectedItem as Material)?.Record.Key;
        if (stash) { Commit(); Stash(); } _building = true; _materials.Clear();
        try
        {
            foreach (var record in _drafts[_current.CraftId].Records.Where(r => r.Table == "craft_materials"))
            {
                var id = long.Parse(CraftField.Format(record.Values["item_id"]));
                var grade = int.TryParse(CraftField.Format(record.Values.GetValueOrDefault("require_grade")), out var g) ? Math.Max(g, 0) : 0;
                var item = _service.GetOverviewItem(id); decimal? price = null; var note = UiText.Get("Crafts.ChooseMaterialPriceBasis");
                if (_basis.SelectedIndex >= 0)
                {
                    try { var prices = _service.GetAhBotPrices(id, grade); if (prices.Count == 1) { price = EquipmentCraftBudget.Select(prices[0], (CraftPriceBasis)_basis.SelectedIndex); note = prices[0].Csv; } else note = prices.Count == 0 ? UiText.Get("Crafts.MissingAuctionBotPrice") : UiText.Get("Crafts.ConflictingAuctionBotPrices"); }
                    catch (Exception ex) { note = ex.Message; }
                }
                var row = new Material { Record = record, Name = item.Name, Icon = _icons(item.IconFilename), Amount = long.TryParse(CraftField.Format(record.Values["amount"]), out var count) ? count : 1, UnitPrice = price, PriceNote = note };
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Material.Amount)) Changed(); }; _materials.Add(row);
            }
        }
        finally { _building = false; _rows.SelectedItem = _materials.FirstOrDefault(m => m.Record.Key == selectedKey); UpdateBudget(); UpdateActions(); }
    }
    private void Changed() { if (_building) return; Stash(); UpdateBudget(); UpdateActions(); RefreshSlotBadges(); }
    private void UpdateBudget()
    {
        if (_current is null) return;
        if (_current.IsEquipment && (_current.Level < 0 || _current.SlotCost <= 0 || _current.Grade is < 0 or > 12))
        {
            _budgetTarget.Text = UiText.Get("Crafts.RecipeValueUnavailable"); _budgetCurrent.Text = UiText.Get("Crafts.RecipeValueUnavailable"); _budgetDelta.Text = UiText.Get("Crafts.CheckEquipmentItemData");
            _budget.Text = UiText.Get("Crafts.BudgetNeedsValidEquipmentAttributes"); return;
        }
        var target = _current.IsEquipment ? (decimal)(EquipmentCraftBudget.Calculate(_current.Level, _current.SlotCost, _current.Grade) / 10000) : 0m;
        var known = _materials.Sum(m => m.Total ?? 0); var missing = _materials.Count(m => m.UnitPrice is null);
        var feeRecord = _drafts[_current.CraftId].Records.First(r => r.Table == "crafts");
        var fee = decimal.TryParse(CraftField.Format(feeRecord.Values.GetValueOrDefault("cost")), out var copper) ? copper / 10000 : 0;
        var total = known + fee;
        // Budget is per equipment unit; recipe material totals and the fixed copper fee are per craft.
        if (_current.OutputAmount <= 0) throw new InvalidOperationException(UiText.Get("Crafts.RecipeOutputQuantityMustBePositive"));
        var unit = total / _current.OutputAmount; var delta = unit - target;
        _budgetTarget.Text = _current.IsEquipment ? $"{target:N4}g" : UiText.Get("Crafts.EquipmentBudgetNotApplicable");
        _budgetCurrent.Text = missing > 0 ? UiText.Get("Crafts.EquipmentBudgetIncomplete") : $"{unit:N4}g";
        _budgetDelta.Text = !_current.IsEquipment ? UiText.Get("Crafts.EquipmentBudgetNotAvailable") : missing > 0 ? UiText.Format("Crafts.MaterialsWithoutPriceCount", missing) : $"{delta:+0.0000;-0.0000;0}g  ({delta / target * 100:+0.00;-0.00;0}%)";
        _budgetDelta.SetResourceReference(TextBlock.ForegroundProperty, !_current.IsEquipment ? "Theme.TextDim" : missing > 0 ? "Theme.Warning" : delta > 0 ? "Theme.Warning" : "Theme.Success");
        _budget.Text = missing > 0 ? UiText.Format("Crafts.EquipmentKnownCostSubtotal", total) : UiText.Format("Crafts.EquipmentRecipeCostSummary", total, _current.OutputAmount, fee);
        _costDetails.Text = !_current.IsEquipment ? UiText.Get("Crafts.NonEquipmentBudgetExplanation") : UiText.Get("Crafts.EquipmentBudgetFormulaExplanation");
        if (_drafts[_current.CraftId].Records.Count(r => r.Table == "craft_products") != 1)
        {
            _budgetDelta.Text = UiText.Get("Crafts.EquipmentBudgetMultipleOutputs");
            _budgetDelta.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Warning");
            _budget.Text += UiText.Get("Crafts.MultipleOutputCostAllocationProvisional");
        }
    }
    private void AddMaterial(long id)
    {
        if (_current is null || id <= 0) return;
        Commit(); Stash(); var draft = _drafts[_current.CraftId]; var row = _service.NewComponent("craft_materials", _current.CraftId, id, _temporary--);
        row.Values["amount"] = 1L; _drafts[_current.CraftId] = draft with { Records = draft.Records.Append(row).ToList() };
        ShowMaterials(false);
    }
    private void ChangeAmount(int change) { Commit(); if (_rows.SelectedItem is Material row && (change > 0 || row.Amount > 1)) row.Amount = checked(row.Amount + change); }
    private void Apply()
    {
        Commit(); Stash(); if (_current is null) return; var draft = _drafts[_current.CraftId]; _service.Apply(draft.Original, draft.Records);
        var detail = _service.Load(_current.CraftId); _drafts[_current.CraftId] = new(_current, detail, detail.Records); ShowMaterials(false); RefreshSlotBadges(); _status.Text = UiText.Get("Crafts.EquipmentRecipeAppliedWithOtherDrafts");
    }
    private void RoughIn()
    {
        Commit(); Stash(); if (_current is null || _current.Slot != "chest" || _current.ArmorType is null) throw new InvalidOperationException(UiText.Get("Crafts.OpenChestRecipeForSetTemplate"));
        if (_setPicker.SelectedItem is not EquipmentSet selectedSet || !GetSetMembers(selectedSet.Id).Any(p => p.ItemId == _current.ItemId && p.CraftId == _current.CraftId && p.Slot == "chest")) throw new InvalidOperationException(UiText.Get("Crafts.AssignChestRecipeToSelectedSetFirst"));
        if (GetSetMembers(selectedSet.Id).Count != _set.Count) throw new InvalidOperationException(UiText.Get("Crafts.AssignRecipesToAllFilledSlotsBeforeRoughIn"));
        var source = _drafts[_current.CraftId]; var staged = new Dictionary<long, Draft>();
        foreach (var piece in _set.Where(p => p.CraftId != _current.CraftId))
        {
            if (piece.ArmorType != _current.ArmorType) throw new InvalidOperationException(UiText.Get("Crafts.AllArmourSetPiecesMustShareType"));
            var target = _drafts.GetValueOrDefault(piece.CraftId); if (target is null) { var d = _service.Load(piece.CraftId); target = new(piece, d, d.Records); }
            var records = target.Records.Where(r => r.Table != "craft_materials").ToList();
            foreach (var material in source.Records.Where(r => r.Table == "craft_materials"))
            {
                var row = _service.NewComponent("craft_materials", piece.CraftId, long.Parse(CraftField.Format(material.Values["item_id"])), _temporary--);
                foreach (var key in new[] { "amount", "require_grade", "main_grade", "upper_grade" }) if (material.Values.TryGetValue(key, out var value)) row.Values[key] = value;
                row.Values["amount"] = EquipmentCraftBudget.Scale(long.Parse(CraftField.Format(row.Values["amount"])), EquipmentCraftBudget.Calculate(_current.Level, _current.SlotCost, _current.Grade) * _current.OutputAmount, EquipmentCraftBudget.Calculate(piece.Level, piece.SlotCost, piece.Grade) * piece.OutputAmount);
                records.Add(row);
            }
            staged[piece.CraftId] = target with { Records = records };
        }
        if (staged.Count == 0) throw new InvalidOperationException(UiText.Get("Crafts.AssignOtherArmourRecipesFirst"));
        if (MessageBox.Show(UiText.Get("Crafts.ReplaceArmourMaterialDraftsPrompt") + string.Join("\n", staged.Values.Select(d => $"{Title(d.Product.Slot)}: {d.Product.Name}")) + UiText.Get("Crafts.ArmourSetRoughInEffectExplanation"), UiText.Get("Crafts.RoughInArmourSetDialogTitle"), MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        foreach (var (id, draft) in staged) _drafts[id] = draft;
        RefreshSlotBadges();
        _status.Text = UiText.Format("Crafts.RoughInArmourSetCompletedStatus", staged.Count);
    }
    private void AssignSelectedItem()
    {
        if (_setPicker.SelectedItem is not EquipmentSet set || _items.SelectedItemId is not { } item || SelectedSlot?.Slot is not string slot) throw new InvalidOperationException(UiText.Get("Crafts.ChooseSetSlotAndItemHint"));
        var actual = _service.GetArmorSlot(item);
        if (actual != slot) throw new InvalidOperationException(UiText.Get("Crafts.SelectedItemDoesNotMatchArmourSlot"));
        var recipes = _service.SearchEquipment(item.ToString()).Where(p => p.ItemId == item).ToList();
        _sets.AddItem(set.Id, item); LoadSet();
    }
    private List<EquipmentSetSlot> GetSetMembers(long setId) => _sets.LoadItems(setId).Select(id => new EquipmentSetSlot(_service.GetSetItemInfo(id).Slot,id,_service.GetItemRecipes(id).FirstOrDefault()?.CraftId)).ToList();
    private void LoadSet()
    {
        _set.Clear(); _slotRows.Clear(); if (_setPicker.SelectedItem is not EquipmentSet set) { _setInfo.Text = UiText.Get("Crafts.ChooseOrCreateArmourSet"); UpdateActions(); return; }
        var descriptions = new List<string>();
        var members = GetSetMembers(set.Id);
        _slotRows.Clear();
        foreach (var member in members)
        {
            var product = _service.SearchEquipment(member.ItemId.ToString()).FirstOrDefault(p => p.ItemId == member.ItemId && p.CraftId == member.CraftId);
            if (product is not null) _set.Add(product);
            descriptions.Add($"{member.Slot}: {_service.GetOverviewItem(member.ItemId).Name}" + (product is null ? UiText.Get("Crafts.ArmourPieceNeedsRecipeBeforeRoughIn") : ""));
        }
        foreach (var slot in ArmorSlots)
        {
            var member = members.FirstOrDefault(m => m.Slot == slot);
            var recipe = member is null ? null : _set.FirstOrDefault(p => p.ItemId == member.ItemId && p.CraftId == member.CraftId);
            var item = member is null ? null : _service.GetOverviewItem(member.ItemId);
            _slotRows.Add(new SlotRow(slot, item?.Name ?? UiText.Get("Crafts.ArmourSetSlotEmpty"), item is null ? null : _icons(item.IconFilename), recipe, member?.ItemId));
        }
        _slotList.SelectedIndex = -1;
        _setInfo.Text = UiText.Format("Crafts.ArmourSetSlotAssignmentsCount", members.Count);
        RefreshSlotBadges(); UpdateActions();
    }
    public bool CanClose()
    {
        try { Commit(); foreach (var board in _setEditors.Values) board.Commit(); Stash(); return _items.CanClose() && (_drafts.Values.All(d => CraftService.SameSnapshot(d.Original, d.Original with { Records = d.Records })) || MessageBox.Show(UiText.Get("Crafts.CloseEquipmentWorkspaceWithDraftsPrompt"), UiText.Get("Crafts.EquipmentCraftingDialogTitle"), MessageBoxButton.OKCancel) == MessageBoxResult.OK); }
        catch (Exception ex) { _status.Text = ex.Message; return false; }
    }
    public string CaptureState() { Commit(); Stash(); return JsonSerializer.Serialize(new Workspace(_items.CaptureState(), _query.Text, _drafts.Values.ToList(), _set.Select(p => p.CraftId).ToArray(), _current?.CraftId, _basis.SelectedIndex, 0, 0, (_setPicker.SelectedItem as EquipmentSet)?.Id, _navigation.SelectedIndex, SelectedSlot?.Slot, _equipmentCategories, _equipmentCatalog is null ? _pendingSlotId : (_equipmentSlotFilter.SelectedItem as EquipmentSlotFilter)?.Id, _setEditors.Values.Select(b => b.Capture()).ToList(), (_workTabs.SelectedItem as TabItem)?.Tag as long?, _navigatorCollapsed, _lastSearchWidth)); }
    public void RestoreState(string state)
    {
        var saved = JsonSerializer.Deserialize<Workspace>(state); if (saved is null) return;
        _items.RestoreState(saved.ItemState); _pendingSlotId = saved.EquipmentSlot; if (_equipmentSlotFilter.ItemsSource is IEnumerable<EquipmentSlotFilter> slots) _equipmentSlotFilter.SelectedItem = slots.FirstOrDefault(s => s.Id == saved.EquipmentSlot); _equipmentCategories = (saved.Categories ?? new CraftCategoryFilter()) with { A = 1 }; if (_equipmentCatalog is not null) SetEquipmentCategories(_equipmentCategories); _query.Text = saved.Query; _basis.SelectedIndex = saved.Basis;
        foreach (var draft in saved.Drafts) { _drafts[draft.Product.CraftId] = draft; foreach (var r in draft.Records) if (long.TryParse(CraftField.Format(r.Values.GetValueOrDefault("id")), out var id)) _temporary = Math.Min(_temporary, id - 1); }
        if (saved.SetId is { } setId) _setPicker.SelectedItem = ((IEnumerable<EquipmentSet>)_setPicker.ItemsSource).FirstOrDefault(x => x.Id == setId);
        _navigation.SelectedIndex = saved.Navigation is 0 or 1 or 2 ? saved.Navigation : 0;
        if (saved.Slot is not null) _slotList.SelectedItem = _slotRows.FirstOrDefault(s => s.Slot == saved.Slot);
        foreach (var board in saved.Boards ?? []) if (_sets.List().Any(s => s.Id == board.Set.Id)) OpenSetWorkspace(board.Set, board);
        if (saved.ActiveBoard is { } active && _setEditors.ContainsKey(active)) _workTabs.SelectedItem = _workTabs.Items.Cast<TabItem>().First(t => t.Tag is long id && id == active);
        else _workTabs.SelectedItem = _recipeTab;
        _lastSearchWidth = double.IsFinite(saved.SearchWidth) && saved.SearchWidth >= 260 ? Math.Min(saved.SearchWidth, 900) : 300; _navigatorCollapsed = saved.NavigatorCollapsed; SetNavigatorVisible(!_navigatorCollapsed);
        if (saved.Current is { } current && _drafts.TryGetValue(current, out var selected)) Open(selected.Product);
    }
}
