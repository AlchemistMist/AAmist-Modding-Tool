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

public sealed partial class EquipmentSetEditor
{
    private void Render()
    {
        foreach (var unsubscribe in _unsubscribe) unsubscribe(); _unsubscribe.Clear(); _quantityInputs.Clear(); _feeInputs.Clear();_inputOwners.Clear(); _grid.Children.Clear(); _cardBorders.Clear();
        foreach (var group in _entries.Values.GroupBy(e => e.Product.Slot).OrderBy(g => g.Key switch { "head"=>0,"chest"=>1,"legs"=>2,"hands"=>3,"feet"=>4,"waist"=>5,"arms"=>6,_=>7 }).ThenBy(g=>g.Key))
        {
            var section = new StackPanel { Margin = new Thickness(6) };
            section.Children.Add(new TextBlock { Text = CraftDisplayText.EquipmentSlot(group.Key), FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 4, 4, 8) });
            foreach (var item in group.GroupBy(e => e.Slot.ItemId))
            {
                var first = item.First(); var body = new Grid { Margin = new Thickness(10) };
                var infoColumn=new ColumnDefinition { Width=new GridLength(_infoWidths.GetValueOrDefault(item.Key,200)),MinWidth=150,MaxWidth=600 };
                body.ColumnDefinitions.Add(infoColumn);body.ColumnDefinitions.Add(new() { Width=new GridLength(7) });body.ColumnDefinitions.Add(new() { MinWidth=470 });
                body.RowDefinitions.Add(new() { Height=new GridLength(48) });body.RowDefinitions.Add(new() { Height=GridLength.Auto });
                var identity=new Grid { Margin=new Thickness(0,0,6,8),ClipToBounds=true,Name="RecipeItemHeader" };
                identity.ColumnDefinitions.Add(new() { Width=new GridLength(44) });identity.ColumnDefinitions.Add(new());
                identity.Children.Add(new Image { Source=_icons(first.Product.IconFilename),Width=36,Height=36,Margin=new Thickness(0,0,8,0) });
                var identityText=new StackPanel { VerticalAlignment=VerticalAlignment.Center };identityText.Children.Add(new TextBlock { Text=first.Product.Name,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=first.Product.Name });identityText.Children.Add(new TextBlock { Text=UiText.Format("Crafts.ArmourSetItemNumberHeading", item.Key),FontSize=11 });
                Grid.SetColumn(identityText,1);identity.Children.Add(identityText);body.Children.Add(identity);
                var header=new DockPanel { Margin=new Thickness(6,0,0,8),ClipToBounds=true,Name="RecipeTabHeader" };Grid.SetColumn(header,2);body.Children.Add(header);
                var remove = Button(UiText.Get("Crafts.RemoveItemFromArmourSet"), () => { Commit(); if(item.Any(e=>e.Dirty || e.PendingLink is not null)) throw new InvalidOperationException(UiText.Get("Crafts.ResolveItemRecipeDraftsBeforeRemoving")); _store.RemoveItem(_set.Id,item.Key); foreach(var entry in item.ToList()) _entries.Remove(entry.Key); if(_selectedTarget==item.Key) _selectedTarget=null; Render(); SelectedTargetChanged?.Invoke(); });
                remove.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(remove,Dock.Right);header.Children.Add(remove);
                var tabs = new TabControl { BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Top };
                var cards = item.ToDictionary(e => e.Key, e => Card(e,infoColumn));
                var content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                foreach (var entry in item) tabs.Items.Add(new TabItem { Tag = entry.Key, Header = entry.Original.IsNew ? UiText.Format("Crafts.UnsavedArmourBoardRecipeTab", entry.Key) : UiText.Format("Crafts.RecipeNumberLabel", entry.Original.Id) });
                var plus = new TabItem { Header = "+", ToolTip = UiText.Get("Crafts.AddArmourBoardRecipe") }; tabs.Items.Add(plus);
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
        if(_entries.Count==0) _grid.Children.Add(new TextBlock { Text=UiText.Get("Crafts.EmptyArmourSetAddItemHint"),Margin=new Thickness(12) });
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
        var apply = Button(UiText.Get("Common.Apply"), () =>
        {
            Commit(); var id = entry.PendingLink ?? _service.Apply(entry.Original, entry.Records); entry.PendingLink = id;
            // A saved recipe is retained if linking the app record fails; Apply then retries the link instead of creating a duplicate.
            entry.Original = _service.Load(id); entry.Product = entry.Product with { CraftId = id }; SetRecords(entry, entry.Original.Records);
            entry.Slot = entry.Slot with { CraftId = id }; entry.PendingLink = null; Render(); _status.Text = UiText.Format("Crafts.AppliedArmourBoardRecipeForItem", id, entry.Product.Name);
        });
        var revert = Button(UiText.Get("Crafts.RevertRecipeEdits"), () => { var detail = entry.Original.IsNew ? _service.NewEquipmentRecipe(entry.Slot.ItemId).Detail : _service.Load(entry.Original.Id);
            entry.Original=detail; entry.Other=detail.Records.Where(r=>r.Table!="craft_materials").ToList(); SetRecords(entry,detail.Records); Render(); _status.Text = UiText.Get("Crafts.ArmourBoardRecipeDraftReverted"); });
        var addMaterial = Button(UiText.Get("Crafts.AddArmourBoardMaterial"), () => { SelectItem(entry.Slot.ItemId); _pick(UiText.Format("Crafts.AddMaterialToArmourBoardItem", entry.Product.Name), id => Run(() => AddMaterialToSelected(id))); }); addMaterial.MinHeight=22;addMaterial.Padding=new Thickness(6,1,6,1);addMaterial.Margin=new Thickness(2);addMaterial.IsEnabled = entry.Materials.Count < 10; addMaterial.HorizontalAlignment = HorizontalAlignment.Left;
        footer.Children.Add(Button(UiText.Get("Crafts.EditArmourBoardRecipeCategory"),()=>PickCategory(entry,()=> { Commit();Render(); })));
        footer.Children.Add(Button(UiText.Get("Crafts.EditRecipeWorkbenches"),()=>PickWorkbenches(entry,()=> { Commit();Render(); })));
        footer.Children.Add(Button(UiText.Get("Crafts.EditRecipeSkill"),()=>PickSkill(id=> { Commit();entry.Other.First(r=>r.Table=="crafts").Values["skill_id"]=id;Render(); })));
        footer.Children.Add(apply);footer.Children.Add(revert);
        var deleteRecipe=Button(UiText.Get("Crafts.DeleteRecipeButton"),()=>DeleteRecipe(entry));deleteRecipe.ToolTip=UiText.Get("Crafts.DeleteRecipeKeepsSharedDefinitionsHint");
        footer.Children.Add(deleteRecipe);footer.Children.Add(state);
        foreach(var action in footer.Children.OfType<Button>()){action.MinHeight=24;action.Height=24;action.FontSize=11;action.Padding=new Thickness(4,2,4,2);action.Margin=new Thickness(2,0,2,0);}
        deleteRecipe.MinHeight=20;deleteRecipe.Height=20;deleteRecipe.FontSize=10;deleteRecipe.Padding=new Thickness(3,1,3,1);deleteRecipe.Margin=new Thickness(6,0,2,0);
        deleteRecipe.SetResourceReference(Control.ForegroundProperty,"Theme.Error");deleteRecipe.SetResourceReference(Control.BackgroundProperty,"Theme.Transparent");deleteRecipe.SetResourceReference(Control.BorderBrushProperty,"Theme.Transparent");
        state.FontSize=11;state.Margin=new Thickness(2);
        var info=RecipeInfo(entry,()=> { Commit();Render(); });Grid.SetRowSpan(info,2);root.Children.Add(info);
        var table = new Grid { Name="RecipeMaterials",ToolTip = UiText.Get("Crafts.EquipmentCostPercentageExplanation"), MinHeight = 300, Margin = new Thickness(8, 0, 0, 4) };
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
        foreach (var (title, column) in new[] { (UiText.Get("Crafts.ArmourSetItemColumn"), 1), (UiText.Get("Crafts.RecipeMaterialColumn"), 2), (UiText.Get("Crafts.RecipeMaterialUnitsColumn"), 3), (UiText.Get("Crafts.RecipeGoldPerUnitColumn"), 4), (UiText.Get("Crafts.RecipeTotalGoldColumn"), 5), ("%", 6) }) Label(title, 0, column);
        var feeRecord = entry.Other.First(r => r.Table == "crafts");
        decimal Fee() => decimal.TryParse(CraftField.Format(feeRecord.Values.GetValueOrDefault("cost")), out var copper) ? copper / 10000m : 0;
        var feeInput = new TextBox { Text = FeeGold(Fee()), TextAlignment = TextAlignment.Right, Margin = new Thickness(4, 2, 4, 2), ToolTip = UiText.Get("Crafts.RecipeCraftFeeCurrencyHint") };
        var totals = new List<(EquipmentCraftingView.Material Material, TextBlock Total, TextBlock Percent)>();
        int addRow = entry.Materials.Count + 1; Cell(addMaterial, addRow, 2);
        int summary = addRow + 1;
        Label(UiText.Get("Crafts.RecipeCraftFeeLabel"), summary, 4); Cell(feeInput, summary, 5); var feePercent = Label("", summary, 6, true);
        Label(UiText.Get("Crafts.RecipeCraftCostLabel"), summary + 1, 4); var craftCost = Label("", summary + 1, 5, true); var craftPercent = Label("", summary + 1, 6, true);
        Label(UiText.Get("Crafts.RecipeTargetCostLabel"), summary + 2, 4); var targetCost = Label("", summary + 2, 5, true); var targetPercent = Label("", summary + 2, 6, true);
        Label(UiText.Get("Crafts.RecipeTargetCostDifferenceLabel"), summary + 3, 4); var difference = Label("", summary + 3, 5, true); var differencePercent = Label("", summary + 3, 6, true);
        void Update()
        {
            var invalid = _quantityInputs.Any(input => input.DataContext is EquipmentCraftingView.Material material && entry.Materials.Contains(material) && Validation.GetHasError(input)) || feeInput.Tag is true;
            apply.IsEnabled = !invalid && (entry.Original.IsNew || entry.PendingLink is not null || entry.Dirty || entry.Slot.CraftId != (entry.Original.IsNew ? null : entry.Original.Id));
            revert.IsEnabled = (entry.Dirty || invalid) && entry.PendingLink is null;
            state.Text = invalid ? UiText.Get("Crafts.CorrectRecipeUnitsOrCraftFee") : entry.Dirty ? UiText.Get("Crafts.UnsavedArmourBoardRecipeState") : entry.Original.IsNew ? UiText.Get("Crafts.UnappliedNewArmourBoardRecipeState") : UiText.Get("Crafts.SavedArmourBoardRecipeState");
            var total = entry.Materials.Sum(m => m.Total ?? 0) + Fee();
            var complete = entry.Materials.All(m => m.UnitPrice is not null);
            var target = entry.Product.Level >= 0 && entry.Product.SlotCost > 0 && entry.Product.Grade is >= 0 and <= 12
                ? (decimal)(EquipmentCraftBudget.Calculate(entry.Product.Level, entry.Product.SlotCost, entry.Product.Grade) / 10000) * Math.Max(1, entry.Product.OutputAmount) : 0;
            foreach (var row in totals) { row.Total.Text = Gold(row.Material.Total); row.Percent.Text = complete ? Percent(row.Material.Total ?? 0, total) : "?"; }
            feePercent.Text = complete ? Percent(Fee(), total) : "?";
            craftCost.Text = complete ? Gold(total) : UiText.Get("Crafts.EquipmentBudgetIncomplete"); craftPercent.Text = complete ? Percent(total, target) : "?";
            targetCost.Text = target > 0 ? Gold(target) : UiText.Get("Crafts.RecipeValueUnavailable"); targetPercent.Text = target > 0 ? "100.0%" : "-";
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
            var up = Button("\u2191", () => Move(-1)); up.ToolTip = UiText.Get("Crafts.MoveRecipeMaterialUp"); up.IsEnabled = position > 0; up.Padding = new Thickness(0);up.Width=22;up.Height=18;up.MinHeight=18;up.Margin=new Thickness(1); arrows.Children.Add(up);
            var down = Button("\u2193", () => Move(1)); down.ToolTip = UiText.Get("Crafts.MoveRecipeMaterialDown"); down.IsEnabled = position < entry.Materials.Count - 1; down.Padding = new Thickness(0);down.Width=22;down.Height=18;down.MinHeight=18;down.Margin=new Thickness(1); arrows.Children.Add(down); Cell(arrows, row, 0);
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
}
