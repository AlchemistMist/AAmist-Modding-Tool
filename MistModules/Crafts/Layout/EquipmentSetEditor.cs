// Author: AAmistAI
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
    private readonly ComboBox _prices = new() { ItemsSource = new[] { "Floor", "Midpoint", "Ceiling" }, SelectedIndex = 2, Width = 110 };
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
        Commit(); if (!_entries.Values.Any(e => e.Slot.ItemId == itemId)) throw new ArgumentException("Choose an item in this set.");
        _selectedTarget = itemId; UpdateSelection(); SelectedTargetChanged?.Invoke();
    }
    public void AddMaterialToSelected(long itemId)
    {
        Commit();
        if (_selectedTarget is not { } selected || ActiveEntry(selected) is not { } entry) throw new InvalidOperationException("Select a piece card first.");
        if (entry.Materials.Count >= 10) throw new InvalidOperationException("A recipe can have up to 10 materials.");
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
        bar.Children.Add(new TextBlock { Text = "Material prices", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }); bar.Children.Add(_prices);
        bar.Children.Add(new TextBlock { Text = "  Apply and Revert act on one item recipe. Set membership is a list of item IDs.", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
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
        bar.Children.Add(Button("+ Item", () => _pick("Add an item to this set", id=>Run(()=> { Commit(); if(_entries.Values.Any(e=>e.Slot.ItemId==id)) throw new InvalidOperationException("This item is already in the set."); _service.GetSetItemInfo(id); _store.AddItem(_set.Id,id); var recipes=_service.GetItemRecipes(id); if(recipes.Count==0) NewEntry(id); else foreach(var product in recipes) AddEntry(new(product.Slot,id,product.CraftId),product,_service.Load(product.CraftId)); _selectedTarget=id; Render(); SelectedTargetChanged?.Invoke(); }))));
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
        Commit(); if (!_entries.Values.Any(e => e.Slot.ItemId == itemId)) throw new ArgumentException("Choose an item in the set.");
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
        foreach (var unsubscribe in _unsubscribe) unsubscribe(); _unsubscribe.Clear(); _quantityInputs.Clear(); _feeInputs.Clear();_inputOwners.Clear(); _grid.Children.Clear(); _cardBorders.Clear();
        foreach (var group in _entries.Values.GroupBy(e => e.Product.Slot).OrderBy(g => g.Key switch { "head"=>0,"chest"=>1,"legs"=>2,"hands"=>3,"feet"=>4,"waist"=>5,"arms"=>6,_=>7 }).ThenBy(g=>g.Key))
        {
            var section = new StackPanel { Margin = new Thickness(6) };
            section.Children.Add(new TextBlock { Text = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(group.Key), FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 4, 4, 8) });
            foreach (var item in group.GroupBy(e => e.Slot.ItemId))
            {
                var first = item.First(); var body = new Grid { Margin = new Thickness(10) };
                var infoColumn=new ColumnDefinition { Width=new GridLength(_infoWidths.GetValueOrDefault(item.Key,200)),MinWidth=150,MaxWidth=600 };
                body.ColumnDefinitions.Add(infoColumn);body.ColumnDefinitions.Add(new() { Width=new GridLength(7) });body.ColumnDefinitions.Add(new() { MinWidth=470 });
                body.RowDefinitions.Add(new() { Height=new GridLength(48) });body.RowDefinitions.Add(new() { Height=GridLength.Auto });
                var identity=new Grid { Margin=new Thickness(0,0,6,8),ClipToBounds=true,Name="RecipeItemHeader" };
                identity.ColumnDefinitions.Add(new() { Width=new GridLength(44) });identity.ColumnDefinitions.Add(new());
                identity.Children.Add(new Image { Source=_icons(first.Product.IconFilename),Width=36,Height=36,Margin=new Thickness(0,0,8,0) });
                var identityText=new StackPanel { VerticalAlignment=VerticalAlignment.Center };identityText.Children.Add(new TextBlock { Text=first.Product.Name,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=first.Product.Name });identityText.Children.Add(new TextBlock { Text=$"Item #{item.Key}",FontSize=11 });
                Grid.SetColumn(identityText,1);identity.Children.Add(identityText);body.Children.Add(identity);
                var header=new DockPanel { Margin=new Thickness(6,0,0,8),ClipToBounds=true,Name="RecipeTabHeader" };Grid.SetColumn(header,2);body.Children.Add(header);
                var remove = Button("Remove from set", () => { Commit(); if(item.Any(e=>e.Dirty || e.PendingLink is not null)) throw new InvalidOperationException("Apply or Revert this item's drafts before removing it."); _store.RemoveItem(_set.Id,item.Key); foreach(var entry in item.ToList()) _entries.Remove(entry.Key); if(_selectedTarget==item.Key) _selectedTarget=null; Render(); SelectedTargetChanged?.Invoke(); });
                remove.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(remove,Dock.Right);header.Children.Add(remove);
                var tabs = new TabControl { BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Top };
                var cards = item.ToDictionary(e => e.Key, e => Card(e,infoColumn));
                var content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                foreach (var entry in item) tabs.Items.Add(new TabItem { Tag = entry.Key, Header = entry.Original.IsNew ? $"New craft {entry.Key}" : $"Craft #{entry.Original.Id}" });
                var plus = new TabItem { Header = "+", ToolTip = "Add craft" }; tabs.Items.Add(plus);
                tabs.SelectedItem = tabs.Items.Cast<TabItem>().FirstOrDefault(t => t.Tag is long key && key == _activeRecipes.GetValueOrDefault(item.Key)) ?? tabs.Items[0];
                var previous = (TabItem)tabs.SelectedItem;
                content.Content = cards[(long)previous.Tag];
                bool changing = false;
                tabs.SelectionChanged += (_, e) =>
                {
                    if (e.Source != tabs || changing) return;
                    Run(() =>
                    {
                        try
                        {
                            Commit();
                            if (tabs.SelectedItem == plus) { AddCraft(item.Key); return; }
                            previous = (TabItem)tabs.SelectedItem; _activeRecipes[item.Key] = (long)previous.Tag;
                            content.Content = cards[(long)previous.Tag]; SelectItem(item.Key);
                        }
                        catch { changing = true; tabs.SelectedItem = previous; changing = false; throw; }
                    });
                };
                header.Children.Add(new ScrollViewer { Content=tabs,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled });
                Grid.SetRow(content,1);Grid.SetColumnSpan(content,3);body.Children.Add(content);
                var infoSplitter=new GridSplitter { Name="RecipeInfoSplitter",Width=5,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Stretch,ResizeDirection=GridResizeDirection.Columns,ResizeBehavior=GridResizeBehavior.PreviousAndNext };
                infoSplitter.SetResourceReference(BackgroundProperty,"Theme.BorderSubtle");Grid.SetColumn(infoSplitter,1);Grid.SetRowSpan(infoSplitter,2);body.Children.Add(infoSplitter);
                infoSplitter.DragCompleted+=(_,_)=>_infoWidths[item.Key]=infoColumn.Width.IsAbsolute?infoColumn.Width.Value:infoColumn.ActualWidth;
                var border=new Border { Child=body,BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(4),Margin=new Thickness(0,0,0,10),DataContext=item.Key };
                border.SetResourceReference(Border.BackgroundProperty,"Theme.PanelBackground"); border.SetResourceReference(Border.BorderBrushProperty,item.Key==_selectedTarget?"Theme.Accent":"Theme.BorderSubtle");
                border.PreviewMouseWheel+=(_,e)=>ScrollCardWheel(border,e);
                border.PreviewMouseLeftButtonDown+=(_,_)=> { if (_selectedTarget != item.Key) Run(()=>SelectItem(item.Key)); }; _cardBorders[item.Key]=border; section.Children.Add(border);
            }
            _grid.Children.Add(section);
        }
        if(_entries.Count==0) _grid.Children.Add(new TextBlock { Text="This set is empty. Use + Item to add an item.",Margin=new Thickness(12) });
    }
    private UIElement Card(Entry entry,ColumnDefinition infoColumn)
    {
        var root = new Grid { DataContext = entry.Slot.ItemId };
        var infoWidth=new ColumnDefinition();infoWidth.SetBinding(ColumnDefinition.WidthProperty,new Binding("Width") { Source=infoColumn });
        root.ColumnDefinitions.Add(infoWidth);root.ColumnDefinitions.Add(new() { Width=new GridLength(7) });root.ColumnDefinitions.Add(new());
        root.RowDefinitions.Add(new());root.RowDefinitions.Add(new() { Height=GridLength.Auto });
        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left,Margin=new Thickness(0,6,0,0),Height=28,ClipToBounds=true,Name="RecipeActionBar" };
        Grid.SetColumn(footer,2);Grid.SetRow(footer,1);root.Children.Add(footer);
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
        var addMaterial = Button("+ Material", () => { SelectItem(entry.Slot.ItemId); _pick($"Add material to {entry.Product.Name}", id => Run(() => AddMaterialToSelected(id))); }); addMaterial.MinHeight=22;addMaterial.Padding=new Thickness(6,1,6,1);addMaterial.Margin=new Thickness(2);addMaterial.IsEnabled = entry.Materials.Count < 10; addMaterial.HorizontalAlignment = HorizontalAlignment.Left;
        footer.Children.Add(Button("Edit category",()=>PickCategory(entry,()=> { Commit();Render(); })));
        footer.Children.Add(Button("Edit workbenches",()=>PickWorkbenches(entry,()=> { Commit();Render(); })));
        footer.Children.Add(Button("Edit skill",()=>PickSkill(id=> { Commit();entry.Other.First(r=>r.Table=="crafts").Values["skill_id"]=id;Render(); })));
        footer.Children.Add(apply);footer.Children.Add(revert);
        var deleteRecipe=Button("Delete recipe",()=>DeleteRecipe(entry));deleteRecipe.ToolTip="Delete this recipe, not its item or shared definitions";
        footer.Children.Add(deleteRecipe);footer.Children.Add(state);
        foreach(var action in footer.Children.OfType<Button>()){action.MinHeight=24;action.Height=24;action.FontSize=11;action.Padding=new Thickness(4,2,4,2);action.Margin=new Thickness(2,0,2,0);}
        deleteRecipe.MinHeight=20;deleteRecipe.Height=20;deleteRecipe.FontSize=10;deleteRecipe.Padding=new Thickness(3,1,3,1);deleteRecipe.Margin=new Thickness(6,0,2,0);
        deleteRecipe.SetResourceReference(Control.ForegroundProperty,"Theme.Error");deleteRecipe.SetResourceReference(Control.BackgroundProperty,"Theme.Transparent");deleteRecipe.SetResourceReference(Control.BorderBrushProperty,"Theme.Transparent");
        state.FontSize=11;state.Margin=new Thickness(2);
        var info=RecipeInfo(entry,()=> { Commit();Render(); });Grid.SetRowSpan(info,2);root.Children.Add(info);
        var table = new Grid { Name="RecipeMaterials",ToolTip = "Material and fee percentages are shares of craft cost. Craft cost and Diff percentages use target cost. Target includes all output units.", MinHeight = 300, Margin = new Thickness(8, 0, 0, 4) };
        Grid.SetColumn(table,2);root.Children.Add(table);
        foreach(var spec in new[] { (48d,48d,48d),(32d,32d,32d),(2.5,75d,double.PositiveInfinity),(1.1,96d,122d),(.8,62d,90d),(.8,64d,95d),(.65,52d,72d),(24d,24d,24d) })
            table.ColumnDefinitions.Add(new ColumnDefinition { Width=spec.Item2==spec.Item3?new GridLength(spec.Item1):new GridLength(spec.Item1,GridUnitType.Star),MinWidth=spec.Item2,MaxWidth=spec.Item3 });
        void Cell(UIElement element, int row, int column)
        {
            while (table.RowDefinitions.Count <= row) table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(element, row); Grid.SetColumn(element, column); table.Children.Add(element);
        }
        TextBlock Label(string text, int row, int column, bool number = false)
        {
            var label = new TextBlock { Text = text, Margin = new Thickness(3, 1, 3, 1), VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = number ? TextAlignment.Right : TextAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis };
            Cell(label, row, column); return label;
        }
        string Gold(decimal? value) => value is { } gold ? gold.ToString("N2") : "?";
        string FeeGold(decimal gold) => gold.ToString(gold * 100m == decimal.Truncate(gold * 100m) ? "N2" : "#,##0.00##");
        string Percent(decimal value, decimal denominator) => denominator > 0 ? (value / denominator).ToString("P1") : "-";
        foreach (var (title, column) in new[] { ("Item", 1), ("Material", 2), ("Units", 3), ("Gold / unit", 4), ("Total gold", 5), ("%", 6) }) Label(title, 0, column);
        var feeRecord = entry.Other.First(r => r.Table == "crafts");
        decimal Fee() => decimal.TryParse(CraftField.Format(feeRecord.Values.GetValueOrDefault("cost")), out var copper) ? copper / 10000m : 0;
        var feeInput = new TextBox { Text = FeeGold(Fee()), TextAlignment = TextAlignment.Right, Margin = new Thickness(4, 2, 4, 2), ToolTip = "Craft fee in gold. Saved in the database as copper." };
        var totals = new List<(EquipmentCraftingView.Material Material, TextBlock Total, TextBlock Percent)>();
        int addRow = entry.Materials.Count + 1; Cell(addMaterial, addRow, 2);
        int summary = addRow + 1;
        Label("Craft fee", summary, 4); Cell(feeInput, summary, 5); var feePercent = Label("", summary, 6, true);
        Label("Craft cost", summary + 1, 4); var craftCost = Label("", summary + 1, 5, true); var craftPercent = Label("", summary + 1, 6, true);
        Label("Target cost", summary + 2, 4); var targetCost = Label("", summary + 2, 5, true); var targetPercent = Label("", summary + 2, 6, true);
        Label("Diff", summary + 3, 4); var difference = Label("", summary + 3, 5, true); var differencePercent = Label("", summary + 3, 6, true);
        void Update()
        {
            var invalid = _quantityInputs.Any(input => input.DataContext is EquipmentCraftingView.Material material && entry.Materials.Contains(material) && Validation.GetHasError(input)) || feeInput.Tag is true;
            apply.IsEnabled = !invalid && (entry.Original.IsNew || entry.PendingLink is not null || entry.Dirty || entry.Slot.CraftId != (entry.Original.IsNew ? null : entry.Original.Id));
            revert.IsEnabled = (entry.Dirty || invalid) && entry.PendingLink is null;
            state.Text = invalid ? "Correct units or craft fee" : entry.Dirty ? "Unsaved" : entry.Original.IsNew ? "New craft - not applied" : "Saved";
            var total = entry.Materials.Sum(m => m.Total ?? 0) + Fee();
            var complete = entry.Materials.All(m => m.UnitPrice is not null);
            var target = entry.Product.Level >= 0 && entry.Product.SlotCost > 0 && entry.Product.Grade is >= 0 and <= 12
                ? (decimal)(EquipmentCraftBudget.Calculate(entry.Product.Level, entry.Product.SlotCost, entry.Product.Grade) / 10000) * Math.Max(1, entry.Product.OutputAmount) : 0;
            foreach (var row in totals) { row.Total.Text = Gold(row.Material.Total); row.Percent.Text = complete ? Percent(row.Material.Total ?? 0, total) : "?"; }
            feePercent.Text = complete ? Percent(Fee(), total) : "?";
            craftCost.Text = complete ? Gold(total) : "Incomplete"; craftPercent.Text = complete ? Percent(total, target) : "?";
            targetCost.Text = target > 0 ? Gold(target) : "Unavailable"; targetPercent.Text = target > 0 ? "100.0%" : "-";
            difference.Text = complete && target > 0 ? (total - target).ToString("+#,##0.00;-#,##0.00;0.00") : "-";
            differencePercent.Text = complete && target > 0 ? ((total / target - 1) * 100).ToString("+0.0;-0.0;0.0") + "%" : "-";
        }
        feeInput.TextChanged += (_, _) =>
        {
            bool valid = decimal.TryParse(feeInput.Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out var gold) && gold >= 0 && gold <= long.MaxValue / 10000m && gold * 10000m == decimal.Truncate(gold * 10000m);
            feeInput.Tag = !valid;
            if (valid) feeRecord.Values["cost"] = checked((long)decimal.Round(gold * 10000m, 0));
            Update();
        };
        feeInput.LostFocus += (_, _) => { if (feeInput.Tag is not true) feeInput.Text = FeeGold(Fee()); };
        _feeInputs.Add(feeInput);_inputOwners[feeInput]=entry;
        for (int index = 0; index < entry.Materials.Count; index++)
        {
            var material = entry.Materials[index]; int position = index; int row = index + 1;
            void Move(int direction)
            {
                Commit(); var records = entry.Materials.Select(m => m.Capture()).ToList();
                var left = records[position]; var right = records[position + direction];
                foreach (var key in left.Values.Keys.Where(k => k != "id" && k != "craft_id").ToList())
                    (left.Values[key], right.Values[key]) = (right.Values[key], left.Values[key]);
                SetRecords(entry, entry.Other.Concat(records).ToList()); Render();
            }
            var arrows = new StackPanel { Orientation = Orientation.Horizontal };
            var up = Button("\u2191", () => Move(-1)); up.ToolTip = "Move material up"; up.IsEnabled = position > 0; up.Padding = new Thickness(0);up.Width=22;up.Height=18;up.MinHeight=18;up.Margin=new Thickness(1); arrows.Children.Add(up);
            var down = Button("\u2193", () => Move(1)); down.ToolTip = "Move material down"; down.IsEnabled = position < entry.Materials.Count - 1; down.Padding = new Thickness(0);down.Width=22;down.Height=18;down.MinHeight=18;down.Margin=new Thickness(1); arrows.Children.Add(down); Cell(arrows, row, 0);
            var crop = new Border { Height = 22, Width = 32, ClipToBounds = true, Child = new Image { Source = material.Icon, Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Center } }; Cell(crop, row, 1);
            var name = Label(material.Name, row, 2); name.ToolTip = material.Name + "\n" + material.PriceNote;
            var quantity = new DockPanel();
            foreach (var change in new[] { -1, 1 }) { var step = Button(change < 0 ? "-" : "+", () => { Commit(); if (change > 0 || material.Amount > 1) material.Amount = checked(material.Amount + change); }); step.Padding = new Thickness(0);step.Width=18;step.Height=20;step.MinHeight=20;step.Margin=new Thickness(1); DockPanel.SetDock(step, Dock.Left); quantity.Children.Add(step); }
            var input = new TextBox { MinWidth = 32,Height=20, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, DataContext = material };
            input.SetBinding(TextBox.TextProperty, new Binding("Amount") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnExceptions = true, NotifyOnValidationError = true, StringFormat = "N0" });
            input.AddHandler(Validation.ErrorEvent, new EventHandler<ValidationErrorEventArgs>((_, _) => Update())); _quantityInputs.Add(input);_inputOwners[input]=entry; quantity.Children.Add(input); Cell(quantity, row, 3);
            Label(Gold(material.UnitPrice), row, 4, true); totals.Add((material, Label("", row, 5, true), Label("", row, 6, true)));
            var remove = Button("x", () => { Commit(); entry.Materials.Remove(material); Render(); }); remove.Padding = new Thickness(0);remove.MinHeight=20;remove.Height=20;remove.Width=22;remove.Margin=new Thickness(1); Cell(remove, row, 7);
            System.ComponentModel.PropertyChangedEventHandler changed = (_, _) => Update(); material.PropertyChanged += changed; _unsubscribe.Add(() => material.PropertyChanged -= changed);
        }
        Update();
        return root;
    }
    private void ScrollCardWheel(Border card,System.Windows.Input.MouseWheelEventArgs e)
    {
        // Inner lists keep their wheel while they can scroll. At their boundary, or over the card itself,
        // send the wheel to the card container before an empty/disabled child ScrollViewer consumes it.
        var node=e.OriginalSource as DependencyObject;
        while(node is not null&&node!=card)
        {
            if(node is ScrollViewer inner&&inner.ScrollableHeight>0&&
                (e.Delta>0&&inner.VerticalOffset>0||e.Delta<0&&inner.VerticalOffset<inner.ScrollableHeight))return;
            node=node is System.Windows.Media.Visual?System.Windows.Media.VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
        }
        e.Handled=true;
        _cardsScroll.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta)
            { RoutedEvent=System.Windows.Input.Mouse.MouseWheelEvent,Source=_cardsScroll });
    }
    private void DeleteRecipe(Entry entry)
    {
        CommitInputs(entry);
        var savedId=entry.PendingLink??(entry.Original.IsNew?(long?)null:entry.Original.Id);
        var identity=savedId is { } id?$"recipe #{id}":"this unsaved recipe";
        var text=$"Delete {identity} for {entry.Product.Name}?\n\n"+
            (savedId is null?"This discards only the unsaved recipe draft.":"Removes the craft, product and material rows, recipe text and membership links.\nKeeps items, skills, categories and craft packs.\n\nThis cannot be undone.");
        if(MessageBox.Show(text,"Delete recipe",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(savedId is { } craftId)_service.DeleteRecipe(entry.Original.IsNew?_service.Load(craftId):entry.Original);
        var removed=_entries.Values.Where(e=>e==entry||savedId is { } deleted&&(e.PendingLink==deleted||!e.Original.IsNew&&e.Original.Id==deleted)).ToList();
        var affected=removed.Select(e=>e.Slot.ItemId).Distinct().ToList();foreach(var e in removed)_entries.Remove(e.Key);
        foreach(var item in affected){_activeRecipes.Remove(item);if(!_entries.Values.Any(e=>e.Slot.ItemId==item))NewEntry(item);}
        Render();SelectedTargetChanged?.Invoke();_status.Text=savedId is { } deletedId?$"Deleted recipe #{deletedId}. Items and shared definitions were kept. Blank recipe tabs are unsaved.":"Unsaved recipe discarded. No game data was deleted.";
    }
    public void Commit()=>CommitInputs(null);
    private void CommitInputs(Entry? discard)
    {
        if (_feeInputs.Any(input => _inputOwners.GetValueOrDefault(input)!=discard && input.Tag is true)) throw new InvalidOperationException("Enter a valid non-negative craft fee in gold.");
        foreach (var input in _quantityInputs)
        {
            if(discard is not null&&_inputOwners.GetValueOrDefault(input)==discard)continue;
            input.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            if (Validation.GetHasError(input)) throw new InvalidOperationException("Correct the material quantity before continuing.");
        }
    }
    public SavedBoard Capture() { Commit(); return new(_set, _entries.Values.Select(e => new SavedEntry(e.Slot, e.Product, e.Original, e.Records, e.PendingLink, e.Key, e.PendingPacks.ToList())).ToList(), _prices.SelectedIndex, new(_selectedVariants), _selectedTarget, new(_activeRecipes), new(_infoWidths)); }
}
