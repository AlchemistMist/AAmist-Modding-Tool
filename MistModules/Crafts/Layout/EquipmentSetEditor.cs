// Author: AAmistAI
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed class EquipmentSetEditor : UserControl
{
    public sealed record SavedEntry(EquipmentSetSlot Slot, EquipmentCraftRow Product, CraftDetail Original, List<CraftRecord> Records, long? PendingLink = null, long RecipeKey = 0);
    public sealed record SavedBoard(EquipmentSet Set, List<SavedEntry> Entries, int PriceBasis = 2, Dictionary<string, long>? SelectedVariants = null, long? SelectedTarget = null, Dictionary<long,long>? ActiveRecipes = null);
    private sealed class Entry(EquipmentSetSlot slot, EquipmentCraftRow product, CraftDetail original)
    {
        public long Key;
        public long? PendingLink;
        public EquipmentSetSlot Slot = slot;
        public EquipmentCraftRow Product = product;
        public CraftDetail Original = original;
        public List<CraftRecord> Other = original.Records.Where(r => r.Table != "craft_materials").ToList();
        public ObservableCollection<EquipmentCraftingView.Material> Materials = [];
        public List<CraftRecord> Records => Other.Concat(Materials.Select(m => m.Capture())).ToList();
        public bool Dirty => Original.IsNew ? Materials.Count > 0 : !CraftService.SameSnapshot(Original, Original with { Records = Records });
    }
    private readonly EquipmentSet _set;
    private readonly EquipmentCraftSetStore _store;
    private readonly CraftService _service;
    private readonly Func<string?, BitmapSource?> _icons;
    private readonly Action<string, Action<long>> _pick;
    private readonly Dictionary<long, Entry> _entries = [];
    private readonly UniformGrid _grid = new() { Columns = 2 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
    private readonly ComboBox _prices = new() { ItemsSource = new[] { "Floor", "Midpoint", "Ceiling" }, SelectedIndex = 2, Width = 110 };
    private readonly List<Action> _unsubscribe = [];
    private readonly List<TextBox> _quantityInputs = [];
    private readonly Dictionary<string, long> _selectedVariants = [];
    private readonly Dictionary<long, Border> _cardBorders = [];
    private readonly Dictionary<long,long> _activeRecipes = [];
    private long _recipeSequence;
    private long? _selectedTarget;
    private Entry? ActiveEntry(long itemId) => _entries.Values.FirstOrDefault(e => e.Slot.ItemId == itemId && e.Key == _activeRecipes.GetValueOrDefault(itemId)) ?? _entries.Values.FirstOrDefault(e => e.Slot.ItemId == itemId);
    public event Action? SelectedTargetChanged;
    public string? SelectedTargetName => _selectedTarget is { } id && ActiveEntry(id) is { } entry ? entry.Product.Name : null;
    public void SelectItem(long itemId)
    {
        Commit(); if (!_entries.Values.Any(e => e.Slot.ItemId == itemId)) throw new ArgumentException("Choose an item in this set.");
        _selectedTarget = itemId; UpdateSelection(); SelectedTargetChanged?.Invoke();
    }
    public void AddMaterialToSelected(long itemId)
    {
        Commit();
        if (_selectedTarget is not { } selected || ActiveEntry(selected) is not { } entry) throw new InvalidOperationException("Select a piece card first.");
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
        foreach (var pair in saved?.ActiveRecipes ?? []) _activeRecipes[pair.Key] = pair.Value;
        _recipeSequence = saved?.Entries.Select(e => e.RecipeKey).DefaultIfEmpty(0).Max() ?? 0;
        _prices.SelectedIndex = saved?.PriceBasis is >= 0 and <= 2 ? saved.PriceBasis : 2;
        foreach (var pair in saved?.SelectedVariants ?? []) _selectedVariants[pair.Key] = pair.Value;
        _set = set; _store = store; _service = service; _icons = icons; _pick = pick;
        var root = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(6) }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        bar.Children.Add(new TextBlock { Text = "Material prices", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }); bar.Children.Add(_prices);
        bar.Children.Add(new TextBlock { Text = "  Apply and Revert act on one item recipe. Set membership is a list of item IDs.", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        DockPanel.SetDock(_status, Dock.Bottom); root.Children.Add(_status);
        root.Children.Add(new ScrollViewer { Content = _grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); Content = root;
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
        bar.Children.Add(Button("+ Item", () => _pick("Add an item to this set", id=>Run(()=> { Commit(); if(_entries.Values.Any(e=>e.Slot.ItemId==id)) throw new InvalidOperationException("This item is already in the set."); _service.GetSetItemInfo(id); _store.AddItem(_set.Id,id); var recipes=_service.GetItemRecipes(id); if(recipes.Count==0) NewEntry(id); else foreach(var product in recipes) AddEntry(new(product.Slot,id,product.CraftId),product,_service.Load(product.CraftId)); _selectedTarget=id; Render(); SelectedTargetChanged?.Invoke(); }))));
        _prices.SelectionChanged += (_, _) => Run(() => { Commit(); foreach (var entry in _entries.Values) SetRecords(entry, entry.Records); Render(); });
        SizeChanged += (_, _) => _grid.Columns = ActualWidth < 850 ? 1 : 2;
        Render();
    }
    private Entry AddEntry(EquipmentSetSlot item, EquipmentCraftRow product, CraftDetail detail, SavedEntry? saved = null)
    {
        var entry = new Entry(item,product,detail) { Key = saved?.RecipeKey > 0 ? saved.RecipeKey : ++_recipeSequence, PendingLink = saved?.PendingLink };
        SetRecords(entry,saved?.Records ?? detail.Records); _entries[entry.Key] = entry; return entry;
    }
    private Entry NewEntry(long itemId)
    {
        var (product, detail) = _service.NewEquipmentRecipe(itemId);
        return AddEntry(new(product.Slot,itemId,null),product,detail);
    }
    public void AddCraft(long itemId)
    {
        Commit(); if (!_entries.Values.Any(e => e.Slot.ItemId == itemId)) throw new ArgumentException("Choose an item in the set.");
        var entry = NewEntry(itemId); _activeRecipes[itemId] = entry.Key; _selectedTarget = itemId; Render(); SelectedTargetChanged?.Invoke();
    }
    private void SetRecords(Entry entry, List<CraftRecord> records)
    {
        entry.Other = records.Where(r => r.Table != "craft_materials").ToList(); entry.Materials.Clear();
        foreach (var record in records.Where(r => r.Table == "craft_materials"))
        {
            if (long.TryParse(CraftField.Format(record.Values.GetValueOrDefault("id")), out var temporary)) _temporary = Math.Min(_temporary, temporary - 1);
            var itemId = long.Parse(CraftField.Format(record.Values["item_id"])); var item = _service.GetOverviewItem(itemId);
            var grade = int.TryParse(CraftField.Format(record.Values.GetValueOrDefault("require_grade")), out var g) ? Math.Max(0, g) : 0;
            decimal? price = null; string note;
            try { var prices = _service.GetAhBotPrices(itemId, grade); note = prices.Count == 1 ? prices[0].Csv : "Price missing or conflicting"; if (prices.Count == 1) price = EquipmentCraftBudget.Select(prices[0], (CraftPriceBasis)_prices.SelectedIndex); }
            catch (Exception ex) { note = ex.Message; }
            entry.Materials.Add(new EquipmentCraftingView.Material { Record = record, Name = item.Name, Icon = _icons(item.IconFilename), UnitPrice = price, PriceNote = note, Amount = long.Parse(CraftField.Format(record.Values["amount"])) });
        }
    }
    private void Run(Action action) { try { action(); } catch (Exception ex) { _status.Text = ex.Message; } }
    private Button Button(string text, Action action)
    {
        var button = new Button { Content = text, MinHeight = 28, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(3) }; button.Click += (_, _) => Run(action); return button;
    }
    private void Render()
    {
        foreach (var unsubscribe in _unsubscribe) unsubscribe(); _unsubscribe.Clear(); _quantityInputs.Clear(); _grid.Children.Clear(); _cardBorders.Clear();
        foreach (var group in _entries.Values.GroupBy(e => e.Product.Slot).OrderBy(g => g.Key switch { "head"=>0,"chest"=>1,"legs"=>2,"hands"=>3,"feet"=>4,"waist"=>5,"arms"=>6,_=>7 }).ThenBy(g=>g.Key))
        {
            var section = new StackPanel { Margin = new Thickness(6) };
            section.Children.Add(new TextBlock { Text = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(group.Key), FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 4, 4, 8) });
            foreach (var item in group.GroupBy(e => e.Slot.ItemId))
            {
                var first = item.First(); var body = new DockPanel { Margin = new Thickness(10) };
                var header = new DockPanel { Margin = new Thickness(0,0,0,8) }; DockPanel.SetDock(header,Dock.Top); body.Children.Add(header);
                var add = Button("+ Craft", () => AddCraft(item.Key)); DockPanel.SetDock(add,Dock.Right); header.Children.Add(add);
                var remove = Button("Remove item", () => { Commit(); if(item.Any(e=>e.Dirty || e.PendingLink is not null)) throw new InvalidOperationException("Apply or Revert this item's drafts before removing it."); _store.RemoveItem(_set.Id,item.Key); foreach(var entry in item.ToList()) _entries.Remove(entry.Key); if(_selectedTarget==item.Key) _selectedTarget=null; Render(); SelectedTargetChanged?.Invoke(); });
                DockPanel.SetDock(remove,Dock.Right); header.Children.Add(remove);
                header.Children.Add(new Image { Source=_icons(first.Product.IconFilename),Width=36,Height=36,Margin=new Thickness(0,0,8,0) });
                var identity=new StackPanel(); identity.Children.Add(new TextBlock { Text=first.Product.Name,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap }); identity.Children.Add(new TextBlock { Text=$"Item #{item.Key}",FontSize=11 }); header.Children.Add(identity);
                if(item.Count()==1) body.Children.Add(Card(first));
                else
                {
                    var tabs=new TabControl { BorderThickness=new Thickness(0) }; tabs.SetResourceReference(Control.BackgroundProperty,"Theme.PanelBackground");
                    foreach(var entry in item) tabs.Items.Add(new TabItem { Tag=entry.Key,Header=entry.Original.IsNew ? $"New craft {entry.Key}" : $"Craft #{entry.Original.Id}",Content=Card(entry) });
                    tabs.SelectedItem=tabs.Items.Cast<TabItem>().FirstOrDefault(t=>(long)t.Tag==_activeRecipes.GetValueOrDefault(item.Key)) ?? tabs.Items[0];
                    var previous=tabs.SelectedItem; bool changing=false;
                    tabs.SelectionChanged+=(_,e)=> { if(e.Source!=tabs || changing)return; try { Commit(); previous=tabs.SelectedItem; _activeRecipes[item.Key]=(long)((TabItem)tabs.SelectedItem).Tag; SelectItem(item.Key); } catch(Exception ex) { _status.Text=ex.Message; changing=true; tabs.SelectedItem=previous; changing=false; } };
                    body.Children.Add(tabs);
                }
                var border=new Border { Child=body,BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(4),Margin=new Thickness(0,0,0,10),DataContext=item.Key };
                border.SetResourceReference(Border.BackgroundProperty,"Theme.PanelBackground"); border.SetResourceReference(Border.BorderBrushProperty,item.Key==_selectedTarget?"Theme.Accent":"Theme.BorderSubtle");
                border.PreviewMouseLeftButtonDown+=(_,_)=>Run(()=>SelectItem(item.Key)); _cardBorders[item.Key]=border; section.Children.Add(border);
            }
            _grid.Children.Add(section);
        }
        if(_entries.Count==0) _grid.Children.Add(new TextBlock { Text="This set is empty. Use + Item to add an item.",Margin=new Thickness(12) });
    }
    private UIElement Card(Entry entry)
    {
        var root = new DockPanel { Margin = new Thickness(6), DataContext = entry.Slot.ItemId };
        var craftTitle = new TextBlock { Text = entry.Original.IsNew ? "New craft - not applied" : $"Craft #{entry.Original.Id}", FontSize=11, Margin=new Thickness(0,0,0,6) }; craftTitle.Visibility = _entries.Values.Count(e=>e.Slot.ItemId==entry.Slot.ItemId)>1 ? Visibility.Collapsed : Visibility.Visible; DockPanel.SetDock(craftTitle,Dock.Top); root.Children.Add(craftTitle);
        var footer = new WrapPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
        var apply = Button("Apply", () =>
        {
            Commit(); var id = entry.PendingLink ?? _service.Apply(entry.Original, entry.Records); entry.PendingLink = id;
            // A saved recipe is retained if linking the app record fails; Apply then retries the link instead of creating a duplicate.
            entry.Original = _service.Load(id); entry.Product = entry.Product with { CraftId = id }; SetRecords(entry, entry.Original.Records);
            entry.Slot = entry.Slot with { CraftId = id }; entry.PendingLink = null; Render(); _status.Text = $"Applied recipe #{id} for {entry.Product.Name}.";
        });
        var revert = Button("Revert", () => { var detail = entry.Original.IsNew ? _service.NewEquipmentRecipe(entry.Slot.ItemId).Detail : _service.Load(entry.Original.Id);
            entry.Original=detail; entry.Other=detail.Records.Where(r=>r.Table!="craft_materials").ToList(); SetRecords(entry,detail.Records); Render(); _status.Text = "Recipe draft reverted. No game data was changed."; });
        footer.Children.Add(Button("+ Material", () => { SelectItem(entry.Slot.ItemId); _pick($"Add material to {entry.Product.Name}", id => Run(() => AddMaterialToSelected(id))); })); footer.Children.Add(apply); footer.Children.Add(revert);
        footer.Children.Add(state);
        var budget = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 0, 3, 6), FontSize = 12 }; DockPanel.SetDock(budget, Dock.Top); root.Children.Add(budget);
        void Update()
        {
            var invalid = _quantityInputs.Any(input => input.DataContext is EquipmentCraftingView.Material material && entry.Materials.Contains(material) && Validation.GetHasError(input));
            apply.IsEnabled = !invalid && (entry.PendingLink is not null || entry.Dirty || entry.Slot.CraftId != (entry.Original.IsNew ? null : entry.Original.Id)); revert.IsEnabled = (entry.Dirty || invalid) && entry.PendingLink is null;
            state.Text = invalid ? "Correct quantity or Revert" : entry.PendingLink is not null ? "Recipe saved - linking pending" : entry.Dirty ? "Unsaved" : entry.Original.IsNew ? "Add materials to create this recipe" : "Saved";
            var total = entry.Materials.Sum(m => m.Total ?? 0);
            var fee = entry.Other.First(r => r.Table == "crafts").Values.GetValueOrDefault("cost"); if (decimal.TryParse(CraftField.Format(fee), out var copper)) total += copper / 10000m;
            var target = entry.Product.Level >= 0 && entry.Product.SlotCost > 0 && entry.Product.Grade is >= 0 and <= 12 ? EquipmentCraftBudget.Calculate(entry.Product.Level, entry.Product.SlotCost, entry.Product.Grade) / 10000 : 0;
            var perItem = total / Math.Max(1, entry.Product.OutputAmount); var delta = perItem - (decimal)target;
            budget.Text = (target > 0 ? $"Budget {target:N4}g / item | " : "Budget unavailable | ") + (entry.Original.IsNew && entry.Materials.Count == 0 ? "No recipe yet" : entry.Materials.Any(m => m.UnitPrice is null) ? "Current cost incomplete" : target > 0 ? $"Current {perItem:N4}g | {delta:+0.0000;-0.0000;0}g ({delta / (decimal)target * 100:+0.0;-0.0;0}%)" : $"Current {perItem:N4}g");
        }
        var materials = new WrapPanel();
        if (entry.Materials.Count == 0) materials.Children.Add(new TextBlock { Text = "No materials. Use + Material to build this recipe.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 12, 6, 12) });
        foreach (var material in entry.Materials)
        {
            var cell = new StackPanel { Width = 130, Margin = new Thickness(4), ToolTip = $"{material.Name}\nUnit: {material.UnitPrice?.ToString("N4") ?? "Unpriced"}g\n{material.PriceNote}" };
            var line = new DockPanel(); var remove = Button("x", () => { Commit(); entry.Materials.Remove(material); Render(); }); DockPanel.SetDock(remove, Dock.Right); line.Children.Add(remove); line.Children.Add(new Image { Source = material.Icon, Width = 32, Height = 32 }); cell.Children.Add(line);
            cell.Children.Add(new TextBlock { Text = material.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            var quantity = new StackPanel { Orientation = Orientation.Horizontal };
            quantity.Children.Add(Button("-", () => { Commit(); if (material.Amount > 1) material.Amount--; }));
            var input = new TextBox { Width = 42, VerticalContentAlignment = VerticalAlignment.Center, DataContext = material }; input.SetBinding(TextBox.TextProperty, new Binding("Amount") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnExceptions = true, NotifyOnValidationError = true }); input.AddHandler(Validation.ErrorEvent, new EventHandler<ValidationErrorEventArgs>((_, _) => Update())); _quantityInputs.Add(input); quantity.Children.Add(input);
            quantity.Children.Add(Button("+", () => { Commit(); material.Amount++; })); cell.Children.Add(quantity);
            var cost = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap }; void Costs() => cost.Text = $"Unit {material.UnitPrice?.ToString("N4") ?? "?"}g / Total {material.Total?.ToString("N4") ?? "?"}g";
            System.ComponentModel.PropertyChangedEventHandler changed = (_, _) => { Costs(); Update(); }; material.PropertyChanged += changed; _unsubscribe.Add(() => material.PropertyChanged -= changed); Costs(); cell.Children.Add(cost); materials.Children.Add(cell);
        }
        root.Children.Add(materials); Update();
        return root;
    }
    public void Commit()
    {
        foreach (var input in _quantityInputs)
        {
            input.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            if (Validation.GetHasError(input)) throw new InvalidOperationException("Correct the material quantity before continuing.");
        }
    }
    public SavedBoard Capture() { Commit(); return new(_set, _entries.Values.Select(e => new SavedEntry(e.Slot, e.Product, e.Original, e.Records, e.PendingLink, e.Key)).ToList(), _prices.SelectedIndex, new(_selectedVariants), _selectedTarget, new(_activeRecipes)); }
}
