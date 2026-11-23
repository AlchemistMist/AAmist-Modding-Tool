// Author: AAmistAI
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MistCore.Db.Game;
using MistModules.Items.Layout;
using MistModules.Items.Services;
using MistTests.Helpers;
using MistUi.PromptContext;

namespace MistTests;

[Collection(WpfApplicationTests.Name)]
public sealed class PromptContextTests
{
    [Fact]
    public void ALocalProviderCanReplaceOrSuppressDataWithoutLosingUiIdentity()
    {
        WpfTestHost.Run(() =>
        {
            var button = new Button { Name = "ApplyButton", Content = "Apply", DataContext = 731 };
            var panel = new StackPanel { Name = "ItemPanel", Children = { button } };
            var window = new Window { Title = "Items", Content = panel };
            try
            {
                Assert.Contains("Bound value: 731", PromptContext.Describe(button));
                PromptContext.SetProvider(panel, (_, fields) => fields.AddValue("Item ID", 732));
                Assert.Contains("Item ID: 732", PromptContext.Describe(button));

                PromptContext.SetProvider(button, (_, _) => { });
                var text = PromptContext.Describe(button);
                Assert.Contains("Window: Items", text);
                Assert.Contains("Control: Button #ApplyButton", text);
                Assert.Contains("Label: Apply", text);
                Assert.DoesNotContain("Item ID", text);
                Assert.DoesNotContain("731", text);

                PromptContext.SetExclude(panel, true);
                Assert.Equal("Mist Modding Tool", PromptContext.Describe(button));
            }
            finally { window.Close(); }
        }, 15);
    }

    [Fact]
    public void ExistingMenuSnapshotsOncePerOpenAndKeepsItsOwnCommands()
    {
        WpfTestHost.Run(() =>
        {
            PromptMenus.Install();
            var index = 0;
            var target = new TextBox();
            PromptContext.SetProvider(target, (_, fields) => fields.AddValue("Hit", ++index));
            var original = new MenuItem { Header = "Existing action" };
            var menu = new ContextMenu { PlacementTarget = target, Items = { original } };
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            var first = Assert.IsType<MenuItem>(menu.Items[2]);
            Assert.Equal(PromptFields.MenuLabel, first.Header);
            Assert.Same(original, menu.Items[0]);
            Assert.Equal(1, index);

            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            Assert.Equal(3, menu.Items.Count);
            Assert.NotSame(first, menu.Items[2]);
            Assert.Same(original, menu.Items[0]);
            Assert.Equal(2, index);
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        }, 15);
    }

    [Fact]
    public void SharedMenuUsesTheClickedRowInsteadOfTheSelectedRow()
    {
        WpfTestHost.Run(() =>
        {
            PromptMenus.Install();
            var selected = new ListBoxItem { Content = "Selected recipe" };
            var clicked = new ListBoxItem { Content = "Right-clicked recipe" };
            var list = new ListBox { Items = { selected, clicked }, SelectedItem = selected };
            var action = new MenuItem { Header = "Existing command" };
            var menu = new ContextMenu { PlacementTarget = list, Items = { action } };
            list.ContextMenu = menu;
            object? captured = null;
            PromptContext.SetProvider(list, (target, fields) =>
            {
                captured = target.Data;
                fields.Add("Recipe", target.Data as string);
            });
            var window = new Window { Content = list };
            try
            {
                // The opening event has no public constructor. Raise it without input
                // injection or opening a popup; the shared menu is already assigned.
                var opening = (ContextMenuEventArgs)Activator.CreateInstance(
                    typeof(ContextMenuEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
                    null, [clicked, true], null)!;
                clicked.RaiseEvent(opening);
                Assert.False(menu.IsOpen);
                Assert.Same(action, Assert.Single(menu.Items));

                menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                Assert.Equal("Right-clicked recipe", captured);
                Assert.Same(selected, list.SelectedItem);
                Assert.Same(action, menu.Items[0]);
                Assert.Equal(PromptFields.MenuLabel, Assert.IsType<MenuItem>(menu.Items[2]).Header);
                menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
            }
            finally { window.Close(); }
        }, 15);
    }

    [Fact]
    public void PopupContentKeepsTheActualRightClickedTarget()
    {
        WpfTestHost.Run(() =>
        {
            PromptMenus.Install();
            var clicked = new Button { Content = "Popup action", DataContext = "clicked popup record" };
            var panel = new StackPanel { Children = { clicked }, DataContext = "popup container" };
            var menu = new ContextMenu { PlacementTarget = panel };
            panel.ContextMenu = menu;
            object? captured = null;
            PromptContext.SetProvider(panel, (target, _) => captured = target.Data);
            var popup = new Popup
            {
                Child = panel, Placement = PlacementMode.Absolute,
                HorizontalOffset = -10000, VerticalOffset = -10000
            };
            try
            {
                popup.IsOpen = true;
                panel.UpdateLayout();
                var opening = (ContextMenuEventArgs)Activator.CreateInstance(
                    typeof(ContextMenuEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
                    null, [clicked, true], null)!;
                clicked.RaiseEvent(opening);
                menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                Assert.Equal("clicked popup record", captured);
                Assert.Equal(PromptFields.MenuLabel, Assert.IsType<MenuItem>(Assert.Single(menu.Items)).Header);
                menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
            }
            finally { popup.IsOpen = false; }
        }, 15);
    }

    [Fact]
    public void ComboBoxOptionPromptSurvivesDropdownClosingWithoutChangingSelection()
    {
        WpfTestHost.Run(() =>
        {
            PromptMenus.Install();
            var combo = new ComboBox { Items = { "All abilities", "1 - fight" }, SelectedIndex = 0 };
            var window = new Window { Content = combo, Width = 400, Height = 250,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            ContextMenu? menu = null;
            try
            {
                window.Show(); combo.IsDropDownOpen = true; combo.UpdateLayout();
                var option = Assert.IsType<ComboBoxItem>(combo.ItemContainerGenerator.ContainerFromIndex(1));
                var opening = (ContextMenuEventArgs)Activator.CreateInstance(
                    typeof(ContextMenuEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
                    null, [option, true], null)!;
                option.RaiseEvent(opening);
                combo.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                Assert.True(opening.Handled);
                Assert.False(combo.IsDropDownOpen);
                Assert.Equal(0, combo.SelectedIndex);
                menu = PresentationSource.CurrentSources.Cast<PresentationSource>()
                    .SelectMany(source => Visuals(source.RootVisual)).OfType<ContextMenu>()
                    .Single(m => m.IsOpen);
                var copy = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
                Assert.Equal(PromptFields.MenuLabel, copy.Header);
                copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Contains("1 - fight", Clipboard.GetText());
                Assert.Equal(0, combo.SelectedIndex);
            }
            finally { if (menu is not null) menu.IsOpen = false; window.Close(); }
        }, 15);

        static IEnumerable<DependencyObject> Visuals(DependencyObject? node)
        {
            if (node is null) yield break;
            yield return node;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                foreach (var child in Visuals(VisualTreeHelper.GetChild(node, i))) yield return child;
        }
    }

    [Fact]
    public void ItemsSearchReportsTextAndFilterSelectionWhileTheSearchIsBusy()
    {
        WpfTestHost.Run(() =>
        {
            PromptMenus.Install();
            // No database or window needs to be opened to exercise this UI state.
            using var database = new GameDatabase(Path.Combine(Path.GetTempPath(), "unused-prompt-test.sqlite3"));
            var view = new ItemsView(new ItemService(database));
            var box = Assert.IsType<TextBox>(view.FindName("SearchText"));
            box.Text = "Moonstone";

            var filter = Assert.IsType<ComboBox>(view.FindName("TypeFilter"));
            filter.SelectedIndex = 1;
            var selected = Assert.IsType<ItemType>(filter.SelectedItem);
            Assert.Contains($"Selected option: {selected.Name}", PromptContext.Describe(filter));
            Assert.Contains("Hint: Item type", PromptContext.Describe(filter));

            typeof(ItemsView).GetMethod("SetBusy", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(view, [true]);
            Assert.True(view.IsBusy);
            Assert.True(box.IsEnabled);
            Assert.False(Assert.IsType<Button>(view.FindName("SearchButton")).IsEnabled);
            Assert.Contains("Search text: Moonstone", PromptContext.Describe(box));
            Assert.DoesNotContain("Moonstone", PromptContext.Describe(new TextBox { Text = "Moonstone" }));

            var stockAction = new MenuItem { Header = "Cut" };
            var menu = new ContextMenu { PlacementTarget = box, Items = { stockAction } };
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            var prompt = Assert.IsType<MenuItem>(menu.Items[2]);
            Assert.Equal(PromptFields.MenuLabel, prompt.Header);
            Assert.True(prompt.IsEnabled);
            Assert.Same(Application.Current.TryFindResource(typeof(MenuItem)), prompt.Style);
            Assert.Same(stockAction, menu.Items[0]);
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        }, 15);
    }

    [Fact]
    public void MapContextReportsLoadedLayersAndOnlyExplicitPointerCoordinates()
    {
        WpfTestHost.Run(() =>
        {
            using var map = new MistUi.MapViewport.WorldMapViewport();
            map.SetScene(new(new Rect(0, 0, 100, 100), 10,
                [new("Terrain", []), new("Hidden", []) { IsVisible = false }]));
            var keyboard = PromptContext.Describe(map);
            Assert.Contains("Visible layers: Terrain", keyboard);
            Assert.DoesNotContain("Hidden", keyboard);
            Assert.DoesNotContain("World X:", keyboard);
            var pointer = PromptContext.Describe(map, new Point(12, 34));
            Assert.Contains("World X: 12", pointer);
            Assert.Contains("World Y: -34", pointer);
            using var texture = new MistUi.MapViewport.DdsMapViewport();
            Assert.Contains("Texture: No texture loaded", PromptContext.Describe(texture));
            Assert.DoesNotContain("Texture X:", PromptContext.Describe(texture, new Point(12, 34)));
        }, 15);
    }

    [Fact]
    public void ListViewContextIncludesRealizedVisibleValuesWithoutReadingHiddenText()
    {
        WpfTestHost.Run(() =>
        {
            var name = new TextBlock { Text = "Moonstone" };
            var secret = new TextBlock { Text = "Hidden note" };
            PromptContext.SetExclude(secret, true);
            var item = new ListViewItem { Content = new StackPanel { Children = { name, secret } } };
            var list = new ListView { Items = { item } };
            var window = new Window { Content = list, Width = 400, Height = 250,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            try
            {
                window.Show(); list.UpdateLayout();
                var payload = PromptContext.Describe(name);
                Assert.Contains("Row text: Moonstone", payload);
                Assert.Contains("Row index (zero-based): 0", payload);
                Assert.DoesNotContain("Hidden note", payload);
            }
            finally { window.Close(); }
        }, 15);
    }

    [Fact]
    public void GenericGridCopyOmitsExcludedCellContent()
    {
        WpfTestHost.Run(() =>
        {
            var grid = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                ItemsSource = new[] { "record" }
            };
            grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new System.Windows.Data.Binding(".") });
            grid.Columns.Add(new DataGridTextColumn { Header = "Private", Binding = new System.Windows.Data.Binding(".") });
            var window = new Window
            {
                Content = grid, Width = 600, Height = 350, ShowActivated = false,
                ShowInTaskbar = false, Left = -10000, Top = -10000
            };
            try
            {
                window.Show();
                grid.UpdateLayout();
                var row = Assert.IsType<DataGridRow>(grid.ItemContainerGenerator.ContainerFromIndex(0));
                var cells = Descendants(row).OfType<DataGridCell>().ToArray();
                var secret = Assert.IsType<TextBlock>(cells.Single(c => Equals(c.Column.Header, "Private")).Content);
                PromptContext.SetExclude(secret, true);
                var payload = PromptContext.Describe(cells.Single(c => Equals(c.Column.Header, "Name")));
                Assert.Contains("Cell Name: record", payload);
                Assert.DoesNotContain("Cell Private", payload);
            }
            finally { window.Close(); }
        }, 15);

        static IEnumerable<DependencyObject> Descendants(DependencyObject node)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                yield return child;
                foreach (var nested in Descendants(child)) yield return nested;
            }
        }
    }
}
