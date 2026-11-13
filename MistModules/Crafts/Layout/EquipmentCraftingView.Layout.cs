// Author: AAmistAI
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
    private static readonly string[] ArmorSlots = ["head", "chest", "waist", "legs", "hands", "feet", "arms"];
    public sealed class SlotRow(string slot, string name, BitmapSource? icon, EquipmentCraftRow? recipe, long? itemId) : INotifyPropertyChanged
    {
        public string Slot { get; } = slot;
        public string Label => Title(Slot);
        public string Summary => ItemId is null ? Label + " - empty" : Label + " - " + Name;
        public string Name { get; } = name;
        public BitmapSource? Icon { get; } = icon;
        public EquipmentCraftRow? Recipe { get; } = recipe;
        public long? ItemId { get; } = itemId;
        private string _state = "";
        public string State { get => _state; set { _state = value; PropertyChanged?.Invoke(this, new(nameof(State))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    private readonly ObservableCollection<SlotRow> _slotRows = [];
    private readonly ListBox _slotList = new() { ItemsSource = null, BorderThickness = new Thickness(0) };
    private readonly List<(Button Button, Func<bool> Enabled)> _actions = [];
    private readonly TextBlock _recipeMeta = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly Image _productIcon = new() { Width = 48, Height = 48, Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _budgetTarget = new(), _budgetCurrent = new(), _budgetDelta = new();
    private readonly TextBlock _costDetails = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _draftState = new(), _roughState = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) };
    private readonly DockPanel _editor = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _empty = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 };
    private readonly Border _picker = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(12), Margin = new Thickness(12, 0, 0, 0) };
    private readonly ColumnDefinition _pickerColumn = new() { Width = new GridLength(0) };
    private readonly TextBlock _pickerTitle = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
    private Button _useItem = null!;
    private bool _assigningSlot;
    private EquipmentCraftRow? _assignmentCandidate;
    private Button _assignRecipe = null!;
    private TabControl _navigation = null!;
    private readonly ColumnDefinition _navigatorColumn = new() { Width = new GridLength(300), MinWidth = 260 };
    private bool _changingSelection;
    private static string Title(string text) => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text);
    private static TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 0, 0, 6), FontWeight = FontWeights.SemiBold };
    private Button ActionButton(string text, Action action, Func<bool>? enabled = null, string? tip = null)
    {
        var button = new Button { Content = text, MinHeight = 30, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6), ToolTip = tip ?? text };
        button.Click += (_, _) => Run(action);
        if (enabled is not null) _actions.Add((button, enabled));
        ToolTipService.SetShowOnDisabled(button, true);
        return button;
    }
    private static Border Panel(UIElement child, Thickness? padding = null)
    {
        var panel = new Border { Child = child, Padding = padding ?? new Thickness(12), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
        panel.SetResourceReference(Border.BackgroundProperty, "Theme.PanelBackground");
        panel.SetResourceReference(Border.BorderBrushProperty, "Theme.BorderSubtle");
        return panel;
    }
    private void BuildLayout(FrameworkElement itemContext)
    {
        var root = new Grid { Margin = new Thickness(12) };
        root.ColumnDefinitions.Add(_navigatorColumn);
        root.ColumnDefinitions.Add(new() { Width = new GridLength(12) });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star), MinWidth = 400 });
        root.ColumnDefinitions.Add(_pickerColumn);
        var split = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 32, 0, 0) };
        _searchSplitter = split; System.Windows.Controls.Panel.SetZIndex(split, 4); Grid.SetColumn(split, 1); root.Children.Add(split);
        _navigation = new TabControl { Template = NavigatorTemplate() }; System.Windows.Controls.Panel.SetZIndex(_navigation, 2); root.Children.Add(_navigation);
        _navigation.SizeChanged += (_, _) => { if (NavigatorContentVisibility == Visibility.Visible && _navigation.ActualWidth >= 260) { _lastSearchWidth = _navigation.ActualWidth; UpdateWorkspaceInsets(true); } };
        _searchToggle = new Button { Content = "<", Width = 26, Height = 26, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Hide search" };
        _searchToggle.Click += (_, _) => { _navigatorCollapsed = !_navigatorCollapsed; SetNavigatorVisible(!_navigatorCollapsed); };
        Grid.SetColumnSpan(_searchToggle, 3); System.Windows.Controls.Panel.SetZIndex(_searchToggle, 5); root.Children.Add(_searchToggle);
        _navigation.SelectionChanged += (_, e) => { if (e.Source == _navigation) { if (NavigatorContentVisibility == Visibility.Collapsed) { _navigatorCollapsed = false; SetNavigatorVisible(true); } UpdateActions(); } };
        _navigation.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (NavigatorContentVisibility != Visibility.Collapsed) return;
            var node = e.OriginalSource as DependencyObject;
            while (node is not null && node is not TabItem) node = node is FrameworkContentElement content ? content.Parent : System.Windows.Media.VisualTreeHelper.GetParent(node);
            if (node is TabItem) { _navigatorCollapsed = false; SetNavigatorVisible(true); }
        };
        BuildRecipeNavigator(); BuildSetNavigator();
        var main = new Grid();
        _workTabs = new TabControl { Template = WorkspaceTemplate() }; Grid.SetColumnSpan(_workTabs, 3); root.Children.Add(_workTabs); UpdateWorkspaceInsets(true);
        _recipeTab = new TabItem { Header = "Recipe", Content = main }; _workTabs.Items.Add(_recipeTab);
        _workTabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != _workTabs || _switchingWorkspace) return;
            try { foreach (var board in _setEditors.Values) board.Commit(); ClosePicker(); _lastWorkspaceTab = _workTabs.SelectedItem as TabItem; UpdateActions(); }
            catch (Exception ex) { _status.Text = ex.Message; _switchingWorkspace = true; _workTabs.SelectedItem = _lastWorkspaceTab; _switchingWorkspace = false; }
        };
        _workTabs.PreviewMouseDown += (_, _) => { foreach (var board in _setEditors.Values) { try { board.Commit(); } catch (Exception ex) { _status.Text = ex.Message; } } };
        _empty.Children.Add(new TextBlock { Text = "Select an equipment recipe", FontSize = 24, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        _empty.Children.Add(new TextBlock { Text = "Search recipes on the left, or open an armour set to start balancing its materials.", FontSize = 14, TextWrapping = TextWrapping.Wrap });
        main.Children.Add(_empty); main.Children.Add(_editor);
        BuildEditor(); BuildPicker(itemContext);
        var outer = new DockPanel();
        DockPanel.SetDock(_status, Dock.Bottom); outer.Children.Add(_status); outer.Children.Add(root); Content = outer;
        _status.Text = "Ready. Recipe drafts are kept when you switch pieces; Apply saves only the open recipe.";
    }
    public sealed record RecipeSearchResult(EquipmentCraftRow Product, BitmapSource? Icon)
    {
        public long ItemId => Product.ItemId;
        public long CraftId => Product.CraftId;
        public long ProductRowId => Product.ProductRowId;
        public string Name => Product.Name;
    }
    private readonly ComboBox _equipmentSlotFilter = new() { DisplayMemberPath = "Name", MinHeight = 28, Margin = new Thickness(0, 0, 0, 8), ToolTip = "Equipment slot. Filters apply when you press Search." };
    private long? _appliedSlotId, _pendingSlotId;
    private void BuildRecipeNavigator()
    {
        var pane = new DockPanel { Margin = new Thickness(10) };
        var header = new StackPanel(); DockPanel.SetDock(header, Dock.Top); pane.Children.Add(header);
        header.Children.Add(Label("Find an equipment recipe"));
        _query.ToolTip = "Item name, item ID or recipe ID"; _query.MinWidth = 0; _query.Height = 30; _query.MinHeight = 30; _query.AcceptsReturn = false; _query.TextWrapping = TextWrapping.NoWrap; _query.VerticalContentAlignment = VerticalAlignment.Center; _query.VerticalAlignment = VerticalAlignment.Top;
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var search = ActionButton("Search", () => { }, () => !_busy); search.Click += async (_, _) => await Search(true); DockPanel.SetDock(search, Dock.Right); bar.Children.Add(search); bar.Children.Add(_query); header.Children.Add(bar);
        _query.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await Search(true); } };
        AddEquipmentCategoryFilters(header);
        header.Children.Add(_equipmentSlotFilter);
        var results = new DataGrid { ItemsSource = _results, AutoGenerateColumns = false, IsReadOnly = true,
            CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
            SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
            RowHeight = 40, HeadersVisibility = DataGridHeadersVisibility.Column, EnableRowVirtualization = true };
        var icon = new FrameworkElementFactory(typeof(Image)); icon.SetValue(Image.WidthProperty, 30d); icon.SetValue(Image.HeightProperty, 30d); icon.SetBinding(Image.SourceProperty, new Binding("Icon"));
        results.Columns.Add(new DataGridTemplateColumn { Width = 38, CellTemplate = new DataTemplate { VisualTree = icon } });
        results.Columns.Add(new DataGridTextColumn { Header = "Item ID", Width = 58, Binding = new Binding("ItemId") });
        var nameStyle = MaterialTextStyle(); nameStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis)); nameStyle.Setters.Add(new Setter(TextBlock.ToolTipProperty, new Binding("Name")));
        results.Columns.Add(new DataGridTextColumn { Header = "Name", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 70, ElementStyle = nameStyle, Binding = new Binding("Name") });
        results.Columns.Add(new DataGridTextColumn { Header = "Recipe", Width = 58, Binding = new Binding("CraftId") });
        results.SelectionChanged += (_, _) =>
        {
            if (_changingSelection || results.SelectedItem is not RecipeSearchResult selected) return;
            var row = selected.Product;
            Run(() => { try { Commit(); foreach (var board in _setEditors.Values) board.Commit(); _assignmentCandidate = row; _workTabs.SelectedItem = _recipeTab; Open(row); } catch { _changingSelection = true; results.SelectedItem = _results.FirstOrDefault(p => p.ProductRowId == _current?.ProductRowId); _changingSelection = false; throw; } });
        };
        results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(async (_, e) => { if (_more && !_busy && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 100) await Search(false); }));
        pane.Children.Add(results); _navigation.Items.Add(new TabItem { Header = "Recipes", Content = pane });
    }
    private void BuildSetNavigator()
    {
        var pane = new DockPanel { Margin = new Thickness(10) };
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); pane.Children.Add(top);
        top.Children.Add(Label("Find an armour set"));
        var search = new TextBox { Height = 30, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Search saved sets by name" }; top.Children.Add(search);
        var create = new Expander { Header = "New set", Margin = new Thickness(0, 8, 0, 10) };
        var newPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; newPanel.Children.Add(Label("Set name")); _setName.MinWidth = 0; newPanel.Children.Add(_setName);
        var visibleSets = new ObservableCollection<EquipmentSet>();
        var results = new ListBox { DisplayMemberPath = "Name", ItemsSource = visibleSets };
        List<EquipmentSet> matchingSets = [];
        void MoreSets() { foreach (var set in matchingSets.Skip(visibleSets.Count).Take(500)) visibleSets.Add(set); }
        void Refresh() { matchingSets = _sets.List().Where(s => s.Name.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList(); visibleSets.Clear(); MoreSets(); }
        results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => { if (visibleSets.Count < matchingSets.Count && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 100) MoreSets(); }));
        newPanel.Children.Add(ActionButton("Create set", () => { var set = _sets.Create(_setName.Text); _setName.Clear(); create.IsExpanded = false; Refresh(); OpenSetWorkspace(set); }, () => !string.IsNullOrWhiteSpace(_setName.Text)));
        _setName.TextChanged += (_, _) => UpdateActions(); create.Content = newPanel; top.Children.Add(create);
        search.TextChanged += (_, _) => Refresh();
        var preview = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var previewTitle = Label("Set preview"); previewTitle.TextTrimming = TextTrimming.CharacterEllipsis; DockPanel.SetDock(previewTitle, Dock.Top); preview.Children.Add(previewTitle);
        var open = ActionButton("Open set", () => { if (results.SelectedItem is EquipmentSet selected) OpenSetWorkspace(selected); }, () => results.SelectedItem is EquipmentSet);
        DockPanel.SetDock(open, Dock.Bottom); preview.Children.Add(open);
        var mini = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = 38 };
        var icon = new FrameworkElementFactory(typeof(Image)); icon.SetValue(Image.WidthProperty, 30d); icon.SetValue(Image.HeightProperty, 30d); icon.SetBinding(Image.SourceProperty, new Binding("Icon"));
        mini.Columns.Add(new DataGridTemplateColumn { Width = 36, MinWidth = 36, CellTemplate = new DataTemplate { VisualTree = icon } });
        var style = MaterialTextStyle(); style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis)); style.Setters.Add(new Setter(TextBlock.ToolTipProperty, new Binding("Name")));
        mini.Columns.Add(new DataGridTextColumn { Header = "Item", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 80, Binding = new Binding("Name"), ElementStyle = style });
        mini.Columns.Add(new DataGridTextColumn { Header = "iLvl", Width = 42, MinWidth = 42, Binding = new Binding("Level") }); preview.Children.Add(mini);
        mini.SizeChanged += (_, _) => mini.Columns[1].Width = new DataGridLength(Math.Max(80, mini.ActualWidth - 102));
        var body = new Grid(); body.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star), MinHeight = 80 }); body.RowDefinitions.Add(new() { Height = new GridLength(6) }); body.RowDefinitions.Add(new() { Height = new GridLength(240), MinHeight = 100 });
        body.Children.Add(results); var splitter = new GridSplitter { Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center }; Grid.SetRow(splitter, 1); body.Children.Add(splitter);
        Grid.SetRow(preview, 2); body.Children.Add(preview);
        results.SelectionChanged += (_, _) => Run(() =>
        {
            if (results.SelectedItem is not EquipmentSet selected) { mini.ItemsSource = null; previewTitle.Text = "Set preview"; return; }
            mini.ItemsSource = _sets.LoadItems(selected.Id).Select(id => _service.GetSetPreviewItem(id)).Select(item => new SetPreviewRow(item.Name, item.Level, _icons(item.IconFilename))).ToList();
            previewTitle.Text = selected.Name;
        });
        results.MouseDoubleClick += (_, e) =>
        {
            if (results.SelectedItem is EquipmentSet selected && ItemsControl.ContainerFromElement(results, e.OriginalSource as DependencyObject) is ListBoxItem) Run(() => OpenSetWorkspace(selected));
        };
        pane.Children.Add(body); Refresh(); _navigation.Items.Add(new TabItem { Header = "Armour sets", Content = pane });
    }
    private static DataTemplate SlotTemplate()
    {
        var row = new FrameworkElementFactory(typeof(DockPanel)); row.SetValue(DockPanel.MarginProperty, new Thickness(3, 4, 3, 4)); row.SetBinding(DockPanel.ToolTipProperty, new Binding("Name"));
        var image = new FrameworkElementFactory(typeof(Image)); image.SetValue(Image.WidthProperty, 32d); image.SetValue(Image.HeightProperty, 32d); image.SetValue(Image.MarginProperty, new Thickness(0, 0, 8, 0)); image.SetBinding(Image.SourceProperty, new Binding("Icon")); image.SetValue(DockPanel.DockProperty, Dock.Left); row.AppendChild(image);
        var stack = new FrameworkElementFactory(typeof(StackPanel));
        var title = new FrameworkElementFactory(typeof(TextBlock)); title.SetBinding(TextBlock.TextProperty, new Binding("Summary")); title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold); title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis); stack.AppendChild(title);
        var state = new FrameworkElementFactory(typeof(TextBlock)); state.SetBinding(TextBlock.TextProperty, new Binding("State")); state.SetValue(TextBlock.FontSizeProperty, 11d); stack.AppendChild(state); row.AppendChild(stack);
        return new DataTemplate { VisualTree = row };
    }
    private void BuildEditor()
    {
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); _editor.Children.Add(top);
        var identity = new DockPanel { Margin = new Thickness(0, 0, 0, 14) }; DockPanel.SetDock(_productIcon, Dock.Left); identity.Children.Add(_productIcon);
        var names = new StackPanel(); _heading.Margin = new Thickness(0); _heading.FontSize = 22; _heading.FontWeight = FontWeights.SemiBold; names.Children.Add(_heading); names.Children.Add(_recipeMeta); identity.Children.Add(names); top.Children.Add(identity);
        var cards = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        var values = new[] { ("BUDGET / ITEM", _budgetTarget), ("CURRENT / ITEM", _budgetCurrent), ("OVER / UNDER BUDGET", _budgetDelta) };
        for (var i = 0; i < values.Length; i++)
        {
            cards.ColumnDefinitions.Add(new()); var stack = new StackPanel(); var caption = Label(values[i].Item1); caption.FontSize = 11; caption.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextDim"); stack.Children.Add(caption);
            var value = values[i].Item2; value.FontSize = i == 2 ? 17 : 22; value.FontWeight = FontWeights.SemiBold; value.TextWrapping = TextWrapping.Wrap; stack.Children.Add(value);
            var card = Panel(stack); card.Margin = new Thickness(0, 0, i == 2 ? 0 : 8, 0); Grid.SetColumn(card, i); cards.Children.Add(card);
        }
        top.Children.Add(cards);
        var priceBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) }; priceBar.Children.Add(new TextBlock { Text = "Material prices", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) }); _basis.Margin = new Thickness(0, 0, 8, 6); _basis.MinHeight = 30; priceBar.Children.Add(_basis); priceBar.Children.Add(ActionButton("Refresh", () => ShowMaterials(), () => _current is not null)); top.Children.Add(priceBar);
        _budget.FontSize = 12; _budget.Margin = new Thickness(0, 0, 0, 10); top.Children.Add(_budget);
        var details = new Expander { Header = "Cost details", Content = _costDetails, Margin = new Thickness(0, 0, 0, 12) }; top.Children.Add(details);
        var materialBar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; var add = ActionButton("+ Add material", () => OpenPicker(false), () => _current is not null); DockPanel.SetDock(add, Dock.Right); materialBar.Children.Add(add); materialBar.Children.Add(new TextBlock { Text = "Recipe materials", FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }); top.Children.Add(materialBar);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(footer, Dock.Bottom); _editor.Children.Add(footer);
        var buttons = new WrapPanel(); DockPanel.SetDock(buttons, Dock.Right);
        var apply = ActionButton("Apply recipe", Apply, () => CurrentDirty(), "Save the open recipe to the game database. Other pieces remain drafts."); apply.SetResourceReference(Button.BackgroundProperty, "Theme.SelectionBackground"); buttons.Children.Add(apply);
        buttons.Children.Add(ActionButton("Revert", DiscardCurrent, () => CurrentDirty(), "Reload only the open recipe. Other drafts stay unchanged.")); footer.Children.Add(buttons); _draftState.VerticalAlignment = VerticalAlignment.Center; footer.Children.Add(_draftState);
        BuildMaterialGrid(); _editor.Children.Add(_rows);
    }
    private void BuildMaterialGrid()
    {
        _rows.Columns.Clear(); _rows.RowHeight = 44; _rows.HeadersVisibility = DataGridHeadersVisibility.Column; _rows.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal; _rows.SelectionUnit = DataGridSelectionUnit.FullRow;
        var image = new FrameworkElementFactory(typeof(Image)); image.SetValue(Image.WidthProperty, 30d); image.SetValue(Image.HeightProperty, 30d); image.SetBinding(Image.SourceProperty, new Binding("Icon"));
        _rows.Columns.Add(new DataGridTemplateColumn { Width = 40, IsReadOnly = true, CellTemplate = new DataTemplate { VisualTree = image } });
        _rows.Columns.Add(new DataGridTextColumn { Header = "Material", IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 160, Binding = new Binding("Name"), ElementStyle = MaterialTextStyle() });
        var quantity = new FrameworkElementFactory(typeof(StackPanel)); quantity.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal); quantity.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Center);
        foreach (var sign in new[] { "-", "amount", "+" })
        {
            if (sign == "amount") { var input = new FrameworkElementFactory(typeof(TextBox)); input.SetValue(TextBox.WidthProperty, 52d); input.SetValue(TextBox.MarginProperty, new Thickness(3, 0, 3, 0)); input.SetValue(TextBox.HorizontalContentAlignmentProperty, HorizontalAlignment.Center); input.SetBinding(TextBox.TextProperty, new Binding("Amount") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnExceptions = true }); quantity.AppendChild(input); }
            else { var button = new FrameworkElementFactory(typeof(Button)); button.SetValue(Button.ContentProperty, sign); button.SetValue(Button.WidthProperty, 26d); button.SetValue(Button.PaddingProperty, new Thickness(0)); button.SetValue(Button.HorizontalContentAlignmentProperty, HorizontalAlignment.Center); button.SetValue(Button.VerticalContentAlignmentProperty, VerticalAlignment.Center); button.SetValue(Button.MinHeightProperty, 28d); button.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, _) => Run(() => { Commit(); if (sender is Button { DataContext: Material row } && (sign == "+" || row.Amount > 1)) row.Amount = checked(row.Amount + (sign == "+" ? 1 : -1)); }))); quantity.AppendChild(button); }
        }
        _rows.Columns.Add(new DataGridTemplateColumn { Header = "Quantity", Width = 120, CellTemplate = new DataTemplate { VisualTree = quantity } });
        foreach (var (label, path) in new[] { ("Unit (g)", "UnitPrice"), ("Total (g)", "Total") })
        {
            var style = new Style(typeof(TextBlock)); style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right)); style.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(8, 0, 8, 0))); style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            _rows.Columns.Add(new DataGridTextColumn { Header = label, IsReadOnly = true, Width = 100, ElementStyle = style, Binding = new Binding(path) { StringFormat = "N4", TargetNullValue = "Unpriced" } });
        }
        var issue = new FrameworkElementFactory(typeof(TextBlock)); issue.SetBinding(TextBlock.TextProperty, new Binding("PriceStatus")); issue.SetBinding(TextBlock.ToolTipProperty, new Binding("PriceNote")); issue.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center); issue.SetValue(TextBlock.MarginProperty, new Thickness(8, 0, 8, 0));
        _rows.Columns.Add(new DataGridTemplateColumn { Header = "Price", Width = 80, IsReadOnly = true, CellTemplate = new DataTemplate { VisualTree = issue } });
        var remove = new FrameworkElementFactory(typeof(Button)); remove.SetValue(Button.ContentProperty, "×"); remove.SetValue(Button.ToolTipProperty, "Remove this material"); remove.SetValue(Button.WidthProperty, 26d); remove.SetValue(Button.PaddingProperty, new Thickness(0)); remove.SetValue(Button.HorizontalContentAlignmentProperty, HorizontalAlignment.Center); remove.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, _) => Run(() => { Commit(); if (sender is Button { DataContext: Material row }) { _materials.Remove(row); Changed(); } })));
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
    private void BuildPicker(FrameworkElement itemContext)
    {
        var panel = new DockPanel(); var top = new DockPanel(); DockPanel.SetDock(top, Dock.Top); panel.Children.Add(top);
        _pickerTitle.FontSize = 14; _pickerTitle.TextWrapping = TextWrapping.Wrap; _pickerTitle.Text = "Select a piece card to choose a material target.";
        top.Children.Add(_pickerTitle);
        _useItem = ActionButton("Add selected item", () => UseItem(_items.SelectedItemId!.Value), CanUseItem);
        DockPanel.SetDock(_useItem, Dock.Bottom); panel.Children.Add(_useItem); panel.Children.Add(itemContext);
        _itemsTab = new TabItem { Header = "Items", Content = panel }; _navigation.Items.Add(_itemsTab);
        _items.ItemActivated += id => Run(() => { if (HasMaterialTarget()) UseItem(id); });
    }
    private TabItem _itemsTab = null!;
    private EquipmentSetEditor? ActiveSetEditor => (_workTabs?.SelectedItem as TabItem)?.Content as EquipmentSetEditor;
    private bool HasMaterialTarget() => _setPickAction is not null || ActiveSetEditor?.SelectedTargetName is not null || (_workTabs?.SelectedItem == _recipeTab && _current is not null);
    private bool CanUseItem() => _items.SelectedItemId is not null && HasMaterialTarget();
    private void UseItem(long id)
    {
        if (_setPickAction is { } pick) { pick(id); _setPickAction = null; }
        else if (ActiveSetEditor is { } board) board.AddMaterialToSelected(id);
        else if (_workTabs.SelectedItem == _recipeTab && _current is not null) AddMaterial(id);
        UpdateActions();
    }
    private void ShowItemsTab() { _navigatorCollapsed = false; SetNavigatorVisible(true); _navigation.SelectedItem = _itemsTab; }
    private SlotRow? SelectedSlot => _slotList.SelectedItem as SlotRow;
    private void OpenPicker(bool assigning) { _setPickAction = null; _assigningSlot = assigning; _pickerTitle.Text = assigning ? $"Choose {SelectedSlot?.Label} item" : "Add a recipe material"; ShowItemsTab(); UpdateActions(); }
    private void ClosePicker() { _setPickAction = null; SetNavigatorVisible(!_navigatorCollapsed); _picker.Visibility = Visibility.Collapsed; _pickerColumn.Width = new GridLength(0); }
    private bool CurrentDirty() => _current is not null && _drafts.TryGetValue(_current.CraftId, out var draft) && !CraftService.SameSnapshot(draft.Original, draft.Original with { Records = draft.Records });
    private void UpdateActions()
    {
        if (_navigation is not null) _navigation.IsEnabled = !_busy;
        foreach (var (button, enabled) in _actions) button.IsEnabled = !_busy && enabled();
        _draftState.Text = CurrentDirty() ? "Unsaved recipe changes" : "Recipe saved";
        _draftState.SetResourceReference(TextBlock.ForegroundProperty, CurrentDirty() ? "Theme.Warning" : "Theme.TextDim");
        if (_assignRecipe is not null) _assignRecipe.Content = (_assignmentCandidate ?? _current) is { } candidate ? $"Link #{candidate.CraftId}: {candidate.Name}" : "Find a recipe to link this slot";
        if (_useItem is not null)
        {
            var target = ActiveSetEditor?.SelectedTargetName ?? (_workTabs?.SelectedItem == _recipeTab ? _current?.Name : null);
            _useItem.Content = _setPickAction is not null ? "Use selected item" : target is not null ? "Add material" : "Select a piece card first";
            _useItem.ToolTip = target is not null ? $"Add the selected item as a material to {target}. Double-clicking an item does the same." : "Select a piece card first.";
            _pickerTitle.Text = _setPickAction is not null ? _pickerTitle.Text : target is not null ? $"Material target: {target}" : "Select a piece card to choose a material target.";
        }
        _roughState.Text = _setPicker.SelectedItem is null ? "Choose a set to fill its pieces from the chest." : RoughReady() ? $"Chest ready · {_set.Count - 1} other piece(s) · quantities scale by budget" : "Assign a chest recipe and at least one other piece. Every filled slot needs a recipe.";
    }
    private bool RoughReady() => _setPicker.SelectedItem is EquipmentSet && _slotRows.Any(s => s.Slot == "chest" && s.Recipe is not null) && _set.Count > 1 && _slotRows.Where(s => s.ItemId is not null).All(s => s.Recipe is not null);
    private void ClearEditor() { _current = null; _materials.Clear(); _editor.Visibility = Visibility.Collapsed; _empty.Visibility = Visibility.Visible; ClosePicker(); }
    private void DiscardCurrent() { if (_current is not { } row) return; _drafts.Remove(row.CraftId); _current = null; Open(row); RefreshSlotBadges(); }
    private void ClearSlot()
    {
        if (_setPicker.SelectedItem is not EquipmentSet set || SelectedSlot is not { } slot) return;
        Commit(); Stash(); if (slot.ItemId is { } itemId) _sets.RemoveItem(set.Id, itemId); ClearEditor(); LoadSet();
        _status.Text = $"{slot.Label} assignment cleared. Recipe data was not changed.";
    }
    private void AssignOpenRecipe()
    {
        if ((_assignmentCandidate ?? _current) is not { } product || SelectedSlot is not { } slot || _setPicker.SelectedItem is not EquipmentSet set) return;
        if (slot.Slot != product.Slot || product.ArmorType is null) throw new InvalidOperationException("Open an armour recipe that matches the highlighted slot.");
        _sets.AddItem(set.Id, product.ItemId); LoadSet();
    }
    private bool _settingSet, _settingBasis;
    private long? _loadedSetId;
    private int _loadedBasis = 2;
    private void ChangeSetSelection()
    {
        if (_settingSet) return;
        try
        {
            Commit(); Stash(); _assignmentCandidate = null; ClearEditor(); LoadSet();
            _loadedSetId = (_setPicker.SelectedItem as EquipmentSet)?.Id;
        }
        catch
        {
            _settingSet = true;
            _setPicker.SelectedItem = (_setPicker.ItemsSource as IEnumerable<EquipmentSet>)?.FirstOrDefault(s => s.Id == _loadedSetId);
            _settingSet = false; throw;
        }
    }
    private void ChangePriceBasis()
    {
        if (_settingBasis) return;
        try { ShowMaterials(); _loadedBasis = _basis.SelectedIndex; }
        catch { _settingBasis = true; _basis.SelectedIndex = _loadedBasis; _settingBasis = false; throw; }
    }
    private void OpenChestAndRoughIn()
    {
        var chest = _slotRows.First(s => s.Slot == "chest").Recipe!; Open(chest); _slotList.SelectedItem = _slotRows.First(s => s.Slot == "chest"); RoughIn();
    }
    private void RefreshSlotBadges()
    {
        foreach (var slot in _slotRows) slot.State = slot.ItemId is null ? "Choose an item" : slot.Recipe is null ? "Recipe not linked" : _drafts.TryGetValue(slot.Recipe.CraftId, out var draft) && !CraftService.SameSnapshot(draft.Original, draft.Original with { Records = draft.Records }) ? "Unsaved recipe draft" : $"Recipe #{slot.Recipe.CraftId}";
    }
}
