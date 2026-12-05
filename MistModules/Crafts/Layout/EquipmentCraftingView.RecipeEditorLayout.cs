// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed partial class EquipmentCraftingView
{
    private void BuildEditor()
    {
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); _editor.Children.Add(top);
        var identity = new DockPanel { Margin = new Thickness(0, 0, 0, 14) }; DockPanel.SetDock(_productIcon, Dock.Left); identity.Children.Add(_productIcon);
        var names = new StackPanel(); _heading.Margin = new Thickness(0); _heading.FontSize = 22; _heading.FontWeight = FontWeights.SemiBold; names.Children.Add(_heading); names.Children.Add(_recipeMeta); identity.Children.Add(names); top.Children.Add(identity);
        var cards = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        var values = new[] { (UiText.Get("Crafts.EquipmentBudgetPerItemHeading"), _budgetTarget), (UiText.Get("Crafts.EquipmentCurrentCostPerItemHeading"), _budgetCurrent), (UiText.Get("Crafts.EquipmentBudgetDifferenceHeading"), _budgetDelta) };
        for (var i = 0; i < values.Length; i++)
        {
            cards.ColumnDefinitions.Add(new()); var stack = new StackPanel(); var caption = Label(values[i].Item1); caption.FontSize = 11; caption.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextDim"); stack.Children.Add(caption);
            var value = values[i].Item2; value.FontSize = i == 2 ? 17 : 22; value.FontWeight = FontWeights.SemiBold; value.TextWrapping = TextWrapping.Wrap; stack.Children.Add(value);
            var card = Panel(stack); card.Margin = new Thickness(0, 0, i == 2 ? 0 : 8, 0); Grid.SetColumn(card, i); cards.Children.Add(card);
        }
        top.Children.Add(cards);
        var priceBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) }; priceBar.Children.Add(new TextBlock { Text = UiText.Get("Crafts.EquipmentMaterialPricesHeading"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) }); _basis.Margin = new Thickness(0, 0, 8, 6); _basis.MinHeight = 30; priceBar.Children.Add(_basis); priceBar.Children.Add(ActionButton(UiText.Get("Common.Refresh"), () => ShowMaterials(), () => _current is not null)); top.Children.Add(priceBar);
        _budget.FontSize = 12; _budget.Margin = new Thickness(0, 0, 0, 10); top.Children.Add(_budget);
        var details = new Expander { Header = UiText.Get("Crafts.EquipmentCostDetailsHeading"), Content = _costDetails, Margin = new Thickness(0, 0, 0, 12) }; top.Children.Add(details);
        var materialBar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; var add = ActionButton(UiText.Get("Crafts.AddMaterialToEquipmentRecipeAction"), () => OpenPicker(false), () => _current is not null); DockPanel.SetDock(add, Dock.Right); materialBar.Children.Add(add); materialBar.Children.Add(new TextBlock { Text = UiText.Get("Crafts.EquipmentRecipeMaterialsHeading"), FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }); top.Children.Add(materialBar);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(footer, Dock.Bottom); _editor.Children.Add(footer);
        var buttons = new WrapPanel(); DockPanel.SetDock(buttons, Dock.Right);
        var apply = ActionButton(UiText.Get("Crafts.ApplyEquipmentRecipe"), Apply, () => CurrentDirty(), UiText.Get("Crafts.ApplyOpenEquipmentRecipeHint")); apply.SetResourceReference(Button.BackgroundProperty, "Theme.SelectionBackground"); buttons.Children.Add(apply);
        buttons.Children.Add(ActionButton(UiText.Get("Crafts.RevertRecipeEdits"), DiscardCurrent, () => CurrentDirty(), UiText.Get("Crafts.RevertOnlyOpenEquipmentRecipeHint"))); footer.Children.Add(buttons); _draftState.VerticalAlignment = VerticalAlignment.Center; footer.Children.Add(_draftState);
        BuildMaterialGrid(); _editor.Children.Add(_rows);
    }
    private void BuildMaterialGrid()
    {
        _rows.Columns.Clear(); _rows.RowHeight = 44; _rows.HeadersVisibility = DataGridHeadersVisibility.Column; _rows.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal; _rows.SelectionUnit = DataGridSelectionUnit.FullRow;
        var image = new FrameworkElementFactory(typeof(Image)); image.SetValue(Image.WidthProperty, 30d); image.SetValue(Image.HeightProperty, 30d); image.SetBinding(Image.SourceProperty, new Binding("Icon"));
        _rows.Columns.Add(new DataGridTemplateColumn { Width = 40, IsReadOnly = true, CellTemplate = new DataTemplate { VisualTree = image } });
        _rows.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Crafts.RecipeMaterialColumn"), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 160, Binding = new Binding("Name"), ElementStyle = MaterialTextStyle() });
        var quantity = new FrameworkElementFactory(typeof(StackPanel)); quantity.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal); quantity.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Center);
        foreach (var sign in new[] { "-", "amount", "+" })
        {
            if (sign == "amount") { var input = new FrameworkElementFactory(typeof(TextBox)); input.SetValue(TextBox.WidthProperty, 52d); input.SetValue(TextBox.MarginProperty, new Thickness(3, 0, 3, 0)); input.SetValue(TextBox.HorizontalContentAlignmentProperty, HorizontalAlignment.Center); input.SetBinding(TextBox.TextProperty, new Binding("Amount") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnExceptions = true }); quantity.AppendChild(input); }
            else { var button = new FrameworkElementFactory(typeof(Button)); button.SetValue(Button.ContentProperty, sign); button.SetValue(Button.WidthProperty, 26d); button.SetValue(Button.PaddingProperty, new Thickness(0)); button.SetValue(Button.HorizontalContentAlignmentProperty, HorizontalAlignment.Center); button.SetValue(Button.VerticalContentAlignmentProperty, VerticalAlignment.Center); button.SetValue(Button.MinHeightProperty, 28d); button.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, _) => Run(() => { Commit(); if (sender is Button { DataContext: Material row } && (sign == "+" || row.Amount > 1)) row.Amount = checked(row.Amount + (sign == "+" ? 1 : -1)); }))); quantity.AppendChild(button); }
        }
        _rows.Columns.Add(new DataGridTemplateColumn { Header = UiText.Get("Crafts.RecipeMaterialQuantityColumn"), Width = 120, CellTemplate = new DataTemplate { VisualTree = quantity } });
        foreach (var (label, path) in new[] { (UiText.Get("Crafts.EquipmentMaterialUnitGoldColumn"), "UnitPrice"), (UiText.Get("Crafts.EquipmentMaterialTotalGoldColumn"), "Total") })
        {
            var style = new Style(typeof(TextBlock)); style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right)); style.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(8, 0, 8, 0))); style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            _rows.Columns.Add(new DataGridTextColumn { Header = label, IsReadOnly = true, Width = 100, ElementStyle = style, Binding = new Binding(path) { StringFormat = "N4", TargetNullValue = UiText.Get("Crafts.EquipmentMaterialUnpriced") } });
        }
        var issue = new FrameworkElementFactory(typeof(TextBlock)); issue.SetBinding(TextBlock.TextProperty, new Binding("PriceStatus")); issue.SetBinding(TextBlock.ToolTipProperty, new Binding("PriceNote")); issue.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center); issue.SetValue(TextBlock.MarginProperty, new Thickness(8, 0, 8, 0));
        _rows.Columns.Add(new DataGridTemplateColumn { Header = UiText.Get("Crafts.EquipmentMaterialPriceColumn"), Width = 80, IsReadOnly = true, CellTemplate = new DataTemplate { VisualTree = issue } });
        var remove = new FrameworkElementFactory(typeof(Button)); remove.SetValue(Button.ContentProperty, "×"); remove.SetValue(Button.ToolTipProperty, UiText.Get("Crafts.RemoveEquipmentMaterialHint")); remove.SetValue(Button.WidthProperty, 26d); remove.SetValue(Button.PaddingProperty, new Thickness(0)); remove.SetValue(Button.HorizontalContentAlignmentProperty, HorizontalAlignment.Center); remove.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, _) => Run(() => { Commit(); if (sender is Button { DataContext: Material row }) { _materials.Remove(row); Changed(); } })));
        _rows.Columns.Add(new DataGridTemplateColumn { Width = 36, CellTemplate = new DataTemplate { VisualTree = remove } }); _rows.ItemsSource = _materials;
        _rows.SizeChanged += (_, _) => FitMaterialColumns();
    }
    private static Style MaterialTextStyle()
    {
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        style.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(8, 0, 8, 0)));
        return style;
    }
    private void FitMaterialColumns()
    {
        if (_rows.Columns.Count != 7) return;
        var widths = new[] { 40d, Math.Max(160, _rows.ActualWidth - 526), 120, 110, 110, 90, 36 };
        for (var i = 0; i < widths.Length; i++) { _rows.Columns[i].MinWidth = i == 1 ? 160 : widths[i]; _rows.Columns[i].Width = new DataGridLength(widths[i]); }
    }
}
