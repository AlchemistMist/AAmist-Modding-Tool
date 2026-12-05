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
    private void BuildRecipeNavigator()
    {
        var pane = new DockPanel { Margin = new Thickness(10) };
        var header = new StackPanel(); DockPanel.SetDock(header, Dock.Top); pane.Children.Add(header);
        header.Children.Add(Label(UiText.Get("Crafts.FindEquipmentRecipeHeading")));
        _query.ToolTip = UiText.Get("Crafts.SearchEquipmentRecipeByItemOrIdHint"); _query.MinWidth = 0; _query.Height = 30; _query.MinHeight = 30; _query.AcceptsReturn = false; _query.TextWrapping = TextWrapping.NoWrap; _query.VerticalContentAlignment = VerticalAlignment.Center; _query.VerticalAlignment = VerticalAlignment.Top;
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var search = ActionButton(UiText.Get("Common.Search"), () => { }, () => !_busy); search.Click += async (_, _) => await Search(true); DockPanel.SetDock(search, Dock.Right); bar.Children.Add(search); bar.Children.Add(_query); header.Children.Add(bar);
        _query.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await Search(true); } };
        AddEquipmentCategoryFilters(header);
        header.Children.Add(_equipmentSlotFilter);
        var results = new DataGrid { ItemsSource = _results, AutoGenerateColumns = false, IsReadOnly = true,
            CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
            SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
            RowHeight = 40, HeadersVisibility = DataGridHeadersVisibility.Column, EnableRowVirtualization = true };
        var icon = new FrameworkElementFactory(typeof(Image)); icon.SetValue(Image.WidthProperty, 30d); icon.SetValue(Image.HeightProperty, 30d); icon.SetBinding(Image.SourceProperty, new Binding("Icon"));
        results.Columns.Add(new DataGridTemplateColumn { Width = 38, CellTemplate = new DataTemplate { VisualTree = icon } });
        results.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Crafts.EquipmentRecipeItemIdColumn"), Width = 58, Binding = new Binding("ItemId") });
        var nameStyle = MaterialTextStyle(); nameStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis)); nameStyle.Setters.Add(new Setter(TextBlock.ToolTipProperty, new Binding("Name")));
        results.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Common.Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 70, ElementStyle = nameStyle, Binding = new Binding("Name") });
        results.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Crafts.RecipeIdColumnHeading"), Width = 72, Binding = new Binding("CraftId") });
        results.SelectionChanged += (_, _) =>
        {
            if (_changingSelection || results.SelectedItem is not RecipeSearchResult selected) return;
            var row = selected.Product;
            Run(() => { try { Commit(); foreach (var board in _setEditors.Values) board.Commit(); _assignmentCandidate = row; _workTabs.SelectedItem = _recipeTab; Open(row); } catch { _changingSelection = true; results.SelectedItem = _results.FirstOrDefault(p => p.ProductRowId == _current?.ProductRowId); _changingSelection = false; throw; } });
        };
        results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(async (_, e) => { if (_more && !_busy && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 100) await Search(false); }));
        pane.Children.Add(results); _navigation.Items.Add(new TabItem { Header = UiText.Get("Crafts.EquipmentRecipeSearchTab"), Content = pane });
    }
    private void BuildSetNavigator()
    {
        var pane = new DockPanel { Margin = new Thickness(10) };
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); pane.Children.Add(top);
        top.Children.Add(Label(UiText.Get("Crafts.FindArmourSetHeading")));
        var search = new TextBox { Height = 30, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = UiText.Get("Crafts.SearchSavedArmourSetsHint") }; top.Children.Add(search);
        var create = new Expander { Header = UiText.Get("Crafts.NewArmourSetButton"), Margin = new Thickness(0, 8, 0, 10) };
        var newPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; newPanel.Children.Add(Label(UiText.Get("Crafts.NewArmourSetNameLabel"))); _setName.MinWidth = 0; newPanel.Children.Add(_setName);
        var visibleSets = new ObservableCollection<EquipmentSet>();
        var results = new ListBox { DisplayMemberPath = "Name", ItemsSource = visibleSets };
        List<EquipmentSet> matchingSets = [];
        void MoreSets() { foreach (var set in matchingSets.Skip(visibleSets.Count).Take(500)) visibleSets.Add(set); }
        void Refresh() { matchingSets = _sets.List().Where(s => s.Name.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList(); visibleSets.Clear(); MoreSets(); }
        results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => { if (visibleSets.Count < matchingSets.Count && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 100) MoreSets(); }));
        newPanel.Children.Add(ActionButton(UiText.Get("Crafts.CreateArmourSetButton"), () => { var set = _sets.Create(_setName.Text); _setName.Clear(); create.IsExpanded = false; Refresh(); OpenSetWorkspace(set); }, () => !string.IsNullOrWhiteSpace(_setName.Text)));
        _setName.TextChanged += (_, _) => UpdateActions(); create.Content = newPanel; top.Children.Add(create);
        search.TextChanged += (_, _) => Refresh();
        var preview = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var previewTitle = Label(UiText.Get("Crafts.ArmourSetPreviewHeading")); previewTitle.TextTrimming = TextTrimming.CharacterEllipsis; DockPanel.SetDock(previewTitle, Dock.Top); preview.Children.Add(previewTitle);
        var open = ActionButton(UiText.Get("Crafts.OpenArmourSetButton"), () => { if (results.SelectedItem is EquipmentSet selected) OpenSetWorkspace(selected); }, () => results.SelectedItem is EquipmentSet);
        DockPanel.SetDock(open, Dock.Bottom); preview.Children.Add(open);
        var mini = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = 38 };
        var icon = new FrameworkElementFactory(typeof(Image)); icon.SetValue(Image.WidthProperty, 30d); icon.SetValue(Image.HeightProperty, 30d); icon.SetBinding(Image.SourceProperty, new Binding("Icon"));
        mini.Columns.Add(new DataGridTemplateColumn { Width = 36, MinWidth = 36, CellTemplate = new DataTemplate { VisualTree = icon } });
        var style = MaterialTextStyle(); style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis)); style.Setters.Add(new Setter(TextBlock.ToolTipProperty, new Binding("Name")));
        mini.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Crafts.ArmourSetItemColumn"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 80, Binding = new Binding("Name"), ElementStyle = style });
        mini.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Crafts.ArmourSetItemLevelColumn"), Width = 42, MinWidth = 42, Binding = new Binding("Level") }); preview.Children.Add(mini);
        mini.SizeChanged += (_, _) => mini.Columns[1].Width = new DataGridLength(Math.Max(80, mini.ActualWidth - 102));
        var body = new Grid(); body.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star), MinHeight = 80 }); body.RowDefinitions.Add(new() { Height = new GridLength(6) }); body.RowDefinitions.Add(new() { Height = new GridLength(240), MinHeight = 100 });
        body.Children.Add(results); var splitter = new GridSplitter { Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center }; Grid.SetRow(splitter, 1); body.Children.Add(splitter);
        Grid.SetRow(preview, 2); body.Children.Add(preview);
        results.SelectionChanged += (_, _) => Run(() =>
        {
            if (results.SelectedItem is not EquipmentSet selected) { mini.ItemsSource = null; previewTitle.Text = UiText.Get("Crafts.ArmourSetPreviewHeading"); return; }
            mini.ItemsSource = _service.GetSetPreviewItems(_sets.LoadItems(selected.Id)).Select(item => new SetPreviewRow(item.Name, item.Level, _icons(item.IconFilename))).ToList();
            previewTitle.Text = selected.Name;
        });
        results.MouseDoubleClick += (_, e) =>
        {
            if (results.SelectedItem is EquipmentSet selected && ItemsControl.ContainerFromElement(results, e.OriginalSource as DependencyObject) is ListBoxItem) Run(() => OpenSetWorkspace(selected));
        };
        pane.Children.Add(body); Refresh(); _navigation.Items.Add(new TabItem { Header = UiText.Get("Crafts.ArmourSetLibraryTab"), Content = pane });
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
}
