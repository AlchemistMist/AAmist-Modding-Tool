// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed partial class EquipmentSetEditor : UserControl
{
    public sealed record SavedEntry(EquipmentSetSlot Slot, EquipmentCraftRow Product, CraftDetail Original, List<CraftRecord> Records, long? PendingLink = null, long RecipeKey = 0, List<long>? PendingPacks = null);
    public sealed record SavedBoard(EquipmentSet Set, List<SavedEntry> Entries, int PriceBasis = 2, Dictionary<string, long>? SelectedVariants = null, long? SelectedTarget = null, Dictionary<long,long>? ActiveRecipes = null, Dictionary<long,double>? InfoWidths = null);
    private sealed class Entry(EquipmentSetSlot slot, EquipmentCraftRow product, CraftDetail original)
    {
        public long Key;
        public long? PendingLink;
        public HashSet<long> PendingPacks = [];
        public EquipmentSetSlot Slot = slot;
        public EquipmentCraftRow Product = product;
        public CraftDetail Original = original;
        public List<CraftRecord> Other = original.Records.Where(r => r.Table != "craft_materials").ToList();
        public ObservableCollection<EquipmentCraftingView.Material> Materials = [];
        public List<CraftRecord> Records => Other.Concat(Materials.Select(m => m.Capture())).ToList();
        public bool Dirty => PendingPacks.Count > 0 || !CraftService.SameSnapshot(Original, Original with { Records = Records });
    }
    private readonly EquipmentSet _set;
    private readonly EquipmentCraftSetStore _store;
    private readonly CraftService _service;
    private readonly Func<string?, BitmapSource?> _icons;
    private readonly Action<string, Action<long>> _pick;
    private readonly Dictionary<long, Entry> _entries = [];
    private readonly UniformGrid _grid = new() { Columns = 1 };
    private readonly ScrollViewer _cardsScroll=new() { VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
    private readonly ComboBox _prices = new() { ItemsSource = new[] { UiText.Get("Crafts.MaterialPriceFloorBasis"), UiText.Get("Crafts.MaterialPriceMidpointBasis"), UiText.Get("Crafts.MaterialPriceCeilingBasis") }, SelectedIndex = 2, Width = 110 };
    private readonly List<Action> _unsubscribe = [];
    private readonly List<TextBox> _quantityInputs = [];
    private readonly List<TextBox> _feeInputs = [];
    private readonly Dictionary<TextBox,Entry> _inputOwners=[];
    private readonly Dictionary<string, long> _selectedVariants = [];
    private readonly Dictionary<long, Border> _cardBorders = [];
    private readonly Dictionary<long,long> _activeRecipes = [];
    private readonly Dictionary<long,double> _infoWidths = [];
    private long _recipeSequence;
    private long? _selectedTarget;
    private Entry? ActiveEntry(long itemId) => _entries.Values.FirstOrDefault(e => e.Slot.ItemId == itemId && e.Key == _activeRecipes.GetValueOrDefault(itemId)) ?? _entries.Values.FirstOrDefault(e => e.Slot.ItemId == itemId);
    public event Action? SelectedTargetChanged;
    public string? SelectedTargetName => _selectedTarget is { } id && ActiveEntry(id) is { } entry ? entry.Product.Name : null;
    public void SelectItem(long itemId)
    {
        Commit(); if (!_entries.Values.Any(e => e.Slot.ItemId == itemId)) throw new ArgumentException(UiText.Get("Crafts.ChooseArmourSetItem"));
        _selectedTarget = itemId; UpdateSelection(); SelectedTargetChanged?.Invoke();
    }
    public void AddMaterialToSelected(long itemId)
    {
        Commit();
        if (_selectedTarget is not { } selected || ActiveEntry(selected) is not { } entry) throw new InvalidOperationException(UiText.Get("Crafts.SelectArmourPieceCardBeforeAddingMaterial"));
        if (entry.Materials.Count >= 10) throw new InvalidOperationException(UiText.Get("Crafts.ArmourRecipeMaterialLimit"));
        var row = _service.NewComponent("craft_materials", entry.Original.Id, itemId, _temporary--); row.Values["amount"] = 1L;
        SetRecords(entry, entry.Records.Append(row).ToList()); Render();
    }
    private void UpdateSelection()
    {
        foreach (var pair in _cardBorders) pair.Value.SetResourceReference(Border.BorderBrushProperty, pair.Key == _selectedTarget ? "Theme.Accent" : "Theme.BorderSubtle");
    }
    private long _temporary = -100;
    public bool HasChanges => _entries.Values.Any(e => e.Dirty || e.PendingLink is not null);
    public EquipmentSetEditor(EquipmentSet set, EquipmentCraftSetStore store, CraftService service, Func<string?, BitmapSource?> icons, Action<string, Action<long>> pick, SavedBoard? saved = null)
    {
        _selectedTarget = saved?.SelectedTarget;
        foreach(var pair in saved?.InfoWidths ?? []) if(double.IsFinite(pair.Value)) _infoWidths[pair.Key]=Math.Clamp(pair.Value,150,600);
        foreach (var pair in saved?.ActiveRecipes ?? []) _activeRecipes[pair.Key] = pair.Value;
        _recipeSequence = saved?.Entries.Select(e => e.RecipeKey).DefaultIfEmpty(0).Max() ?? 0;
        _prices.SelectedIndex = saved?.PriceBasis is >= 0 and <= 2 ? saved.PriceBasis : 2;
        foreach (var pair in saved?.SelectedVariants ?? []) _selectedVariants[pair.Key] = pair.Value;
        _set = set; _store = store; _service = service; _icons = icons; _pick = pick;
        var root = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(6) }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        bar.Children.Add(new TextBlock { Text = UiText.Get("Crafts.EquipmentMaterialPricesHeading"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }); bar.Children.Add(_prices);
        bar.Children.Add(new TextBlock { Text = UiText.Get("Crafts.ArmourBoardRecipeAndSetMembershipHelp"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        DockPanel.SetDock(_status, Dock.Bottom); root.Children.Add(_status);
        _cardsScroll.Content=_grid;root.Children.Add(_cardsScroll); Content = root;
        foreach (var itemId in _store.LoadItems(set.Id))
        {
            var info = _service.GetSetItemInfo(itemId);
            var restored = saved?.Entries.Where(e => e.Slot.ItemId == itemId).ToList() ?? [];
            var recipes = _service.GetItemRecipes(itemId);
            foreach (var product in recipes)
            {
                var draft = restored.FirstOrDefault(e => e.PendingLink == product.CraftId || !e.Original.IsNew && e.Original.Id == product.CraftId);
                AddEntry(new(info.Slot,itemId,product.CraftId), product, draft?.Original ?? _service.Load(product.CraftId), draft);
            }
            foreach (var draft in restored.Where(e => recipes.All(p => p.CraftId != (e.PendingLink ?? (e.Original.IsNew ? long.MinValue : e.Original.Id)))))
                AddEntry(new(info.Slot,itemId,draft.Slot.CraftId), draft.Product with { Slot = info.Slot }, draft.Original, draft);
            if (!_entries.Values.Any(e => e.Slot.ItemId == itemId)) NewEntry(itemId);
        }
        bar.Children.Add(Button(UiText.Get("Crafts.AddArmourBoardItem"), () => _pick(UiText.Get("Crafts.AddItemToArmourSetPickerTitle"), id=>Run(()=> { Commit(); if(_entries.Values.Any(e=>e.Slot.ItemId==id)) throw new InvalidOperationException(UiText.Get("Crafts.ItemAlreadyInArmourSet")); _service.GetSetItemInfo(id); _store.AddItem(_set.Id,id); var recipes=_service.GetItemRecipes(id); if(recipes.Count==0) NewEntry(id); else foreach(var product in recipes) AddEntry(new(product.Slot,id,product.CraftId),product,_service.Load(product.CraftId)); _selectedTarget=id; Render(); SelectedTargetChanged?.Invoke(); }))));
        _prices.SelectionChanged += (_, _) => Run(() => { Commit(); foreach (var entry in _entries.Values) SetRecords(entry, entry.Records); Render(); });

        Render();
    }
    private Entry AddEntry(EquipmentSetSlot item, EquipmentCraftRow product, CraftDetail detail, SavedEntry? saved = null)
    {
        var entry = new Entry(item,product,detail) { Key = saved?.RecipeKey > 0 ? saved.RecipeKey : ++_recipeSequence, PendingLink = saved?.PendingLink, PendingPacks = saved?.PendingPacks?.ToHashSet() ?? [] };
        SetRecords(entry,saved?.Records ?? detail.Records); _entries[entry.Key] = entry; return entry;
    }
    private Entry NewEntry(long itemId)
    {
        var (product, detail) = _service.NewEquipmentRecipe(itemId);
        return AddEntry(new(product.Slot,itemId,null),product,detail);
    }
    public void AddCraft(long itemId)
    {
        Commit(); if (!_entries.Values.Any(e => e.Slot.ItemId == itemId)) throw new ArgumentException(UiText.Get("Crafts.SelectItemInArmourSet"));
        var entry = NewEntry(itemId); _activeRecipes[itemId] = entry.Key; _selectedTarget = itemId; Render(); SelectedTargetChanged?.Invoke();
    }
    private void SetRecords(Entry entry, List<CraftRecord> records)
    {
        records = records.Select(r => r with { Values = new(r.Values) }).ToList();
        entry.Other = records.Where(r => r.Table != "craft_materials").ToList(); entry.Materials.Clear();
        foreach (var record in records.Where(r => r.Table == "craft_materials"))
        {
            if (long.TryParse(CraftField.Format(record.Values.GetValueOrDefault("id")), out var temporary)) _temporary = Math.Min(_temporary, temporary - 1);
            var itemId = long.Parse(CraftField.Format(record.Values["item_id"])); var item = _service.GetOverviewItem(itemId);
            var grade = int.TryParse(CraftField.Format(record.Values.GetValueOrDefault("require_grade")), out var g) ? Math.Max(0, g) : 0;
            decimal? price = null; string note;
            try { var prices = _service.GetAhBotPrices(itemId, grade); note = prices.Count == 1 ? prices[0].Csv : UiText.Get("Crafts.MaterialPriceMissingOrConflicting"); if (prices.Count == 1) price = EquipmentCraftBudget.Select(prices[0], (CraftPriceBasis)_prices.SelectedIndex); }
            catch (Exception ex) { note = ex.Message; }
            entry.Materials.Add(new EquipmentCraftingView.Material { Record = record, Name = item.Name, Icon = _icons(item.IconFilename), UnitPrice = price, PriceNote = note, Amount = long.Parse(CraftField.Format(record.Values["amount"])) });
        }
    }
    private void Run(Action action) { try { action(); } catch (Exception ex) { _status.Text = ex.Message; } }
    private Button Button(string text, Action action)
    {
        var button = new Button { Content = text, MinHeight = 28, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(3) }; button.Click += (_, _) => Run(action); return button;
    }
    private void DeleteRecipe(Entry entry)
    {
        CommitInputs(entry);
        var savedId=entry.PendingLink??(entry.Original.IsNew?(long?)null:entry.Original.Id);
        var identity=savedId is { } id?UiText.Format("Crafts.RecipeNumberForDeletePrompt", id):UiText.Get("Crafts.UnsavedRecipeForDeletePrompt");
        var text=UiText.Format("Crafts.ConfirmRecipeDeletionForItemPrompt", identity, entry.Product.Name)+
            (savedId is null?UiText.Get("Crafts.DeleteRecipeDiscardsOnlyUnsavedDraft"):UiText.Get("Crafts.DeleteSavedRecipeConsequences"));
        if(MessageBox.Show(text,UiText.Get("Crafts.DeleteRecipeButton"),MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(savedId is { } craftId)_service.DeleteRecipe(entry.Original.IsNew?_service.Load(craftId):entry.Original);
        var removed=_entries.Values.Where(e=>e==entry||savedId is { } deleted&&(e.PendingLink==deleted||!e.Original.IsNew&&e.Original.Id==deleted)).ToList();
        var affected=removed.Select(e=>e.Slot.ItemId).Distinct().ToList();foreach(var e in removed)_entries.Remove(e.Key);
        foreach(var item in affected){_activeRecipes.Remove(item);if(!_entries.Values.Any(e=>e.Slot.ItemId==item))NewEntry(item);}
        Render();SelectedTargetChanged?.Invoke();_status.Text=savedId is { } deletedId?UiText.Format("Crafts.SavedRecipeDeletedStatus", deletedId):UiText.Get("Crafts.UnsavedRecipeDeletedStatus");
    }
    public void Commit()=>CommitInputs(null);
    private void CommitInputs(Entry? discard)
    {
        if (_feeInputs.Any(input => _inputOwners.GetValueOrDefault(input)!=discard && input.Tag is true)) throw new InvalidOperationException(UiText.Get("Crafts.NonNegativeCraftFeeRequired"));
        foreach (var input in _quantityInputs)
        {
            if(discard is not null&&_inputOwners.GetValueOrDefault(input)==discard)continue;
            input.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            if (Validation.GetHasError(input)) throw new InvalidOperationException(UiText.Get("Crafts.CorrectMaterialQuantityBeforeContinuing"));
        }
    }
    public SavedBoard Capture() { Commit(); return new(_set, _entries.Values.Select(e => new SavedEntry(e.Slot, e.Product, e.Original, e.Records, e.PendingLink, e.Key, e.PendingPacks.ToList())).ToList(), _prices.SelectedIndex, new(_selectedVariants), _selectedTarget, new(_activeRecipes), new(_infoWidths)); }
}
