// Author: AAmistAI
using System.Windows;
using MistUi;
using System.Windows.Controls;
using AvalonDock;
using AvalonDock.Layout;
using MistApp;
using MistApp.Shell;
using MistCore;
using MistCore.DataWindow;
using MistCore.Db.Game;
using MistCore.Tools;
using MistModules.Contracts;
using MistModules.Items;
using MistModules.Items.Layout;
using MistModules.Items.Services;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using MistCore.Data.Imaging;
using MistTests.Helpers;
using Microsoft.Data.Sqlite;

namespace MistTests.Items;

internal static class ItemsUiChecks
{
    internal static void Run(string folder, Application app, ModuleRegistry modules)
    {
        var itemsPath = Path.Combine(folder, "items.sqlite3");
        ItemServiceTests.CreateDatabase(itemsPath);
        using (var populate = new SqliteConnection($"Data Source={itemsPath};Pooling=False"))
        {
            populate.Open();
            using var command = populate.CreateCommand();
            command.CommandText = """
                WITH RECURSIVE ids(n) AS (SELECT 100 UNION ALL SELECT n+1 FROM ids WHERE n<1104)
                INSERT INTO items(id,name,impl_id,category_id,level,sellable)
                SELECT n,'Extra item ' || n,0,20,1,'t' FROM ids;
                CREATE TABLE item_assets (id INTEGER PRIMARY KEY, path TEXT);
                INSERT INTO item_assets VALUES (25,'objects/hm_cloth252/test.cdf');
                """;
            command.ExecuteNonQuery();
        }
        using var itemsDb = new GameDatabase(itemsPath);
        itemsDb.Open();
        var service = new ItemService(itemsDb);
        modules.Register(new ItemsModule());
        var content = new DataWindowContentRegistry();
        var clipboard = new TestClipboard();
        content.Register("items", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory { ViewFactory = () => new ItemsView(service,
                new IconLoader(Path.Combine(ProjectTestHelper.RepoRoot, "game")), clipboard) },
            ["Asset lookup"] = new DataWindowModeFactory { ViewFactory = () => new ItemsView(service,
                clipboard: clipboard, assetLookup: true) }
        }));
        var itemsSession = Path.Combine(folder, "items-session.json");
        MainWindow ItemsWindow() => new(new ToolCatalog(), itemsDb, new Router(), modules,
            content, itemsSession) { Style = (System.Windows.Style)app.FindResource(typeof(Window)) };
        var editor = ItemsWindow();
        editor.Show();
        editor.OpenOrFocusInstance("items");
        var itemManager = (DockingManager)editor.FindName("DockManager");
        var itemsView = (ItemsView)((ModuleModeHost)itemManager.Layout.Descendents().OfType<LayoutDocument>()
            .Single(d => d.ContentId == "dw_items_1").Content).ActiveContent;
        PumpUntil(() => ((Button)itemsView.FindName("SearchButton")).IsEnabled);
        ((TextBox)itemsView.FindName("SearchText")).Text = "Sword";
        ((Button)itemsView.FindName("SearchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var results = (DataGrid)itemsView.FindName("Results");
        PumpUntil(() => results.Items.Count == 1 && results.IsEnabled);
        results.SelectedIndex = 0;
        var editButton = (ToggleButton)itemsView.FindName("ModeToggle");
        PumpUntil(() => editButton.IsEnabled);
        var pinned = (DataGrid)itemsView.FindName("PinnedResults");
        Assert.Equal(Visibility.Collapsed, pinned.Visibility);
        ((Button)itemsView.FindName("PinButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Single(pinned.Items.Cast<object>());
        Assert.Equal(44, pinned.Height);
        pinned.SelectedIndex = 0;
        Assert.Null(results.SelectedItem);
        results.SelectedIndex = 0;
        Assert.Null(pinned.SelectedItem);
        clipboard.Text = "(items,1)\n(npcs,2)";
        ((Button)itemsView.FindName("PastePinnedButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Single(pinned.Items.Cast<object>());
        Assert.Contains("only accepts", ((TextBlock)itemsView.FindName("Status")).Text);
        clipboard.Text = "(items,1)\n(items,2)\n(items,3)\n(items,100)\n(items,101)\n(items,102)\n(items,999999)";
        ((Button)itemsView.FindName("PastePinnedButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => pinned.Items.Count == 6 && ((Button)itemsView.FindName("PastePinnedButton")).IsEnabled);
        Assert.Equal(170, pinned.Height);
        Assert.Contains("not found", ((TextBlock)itemsView.FindName("Status")).Text);
        ((Button)itemsView.FindName("CopyPinnedButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("(items, 1)", clipboard.Text.Split(Environment.NewLine)[0]);

        editor.OpenOrFocusInstance("items");
        var secondDocument = itemManager.Layout.Descendents().OfType<LayoutDocument>().Single(d => d.ContentId == "dw_items_2");
        var secondView = (ItemsView)((ModuleModeHost)secondDocument.Content).ActiveContent;
        PumpUntil(() => ((Button)secondView.FindName("SearchButton")).IsEnabled);
        var secondPins = (DataGrid)secondView.FindName("PinnedResults");
        Assert.Empty(secondPins.Items.Cast<object>());
        ((Button)secondView.FindName("PastePinnedButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => secondPins.Items.Count == 6 && ((Button)secondView.FindName("PastePinnedButton")).IsEnabled);
        secondPins.SelectedIndex = 0;
        PumpUntil(() => ((ToggleButton)secondView.FindName("ModeToggle")).IsEnabled);
        ((Button)secondView.FindName("UnpinButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(5, secondPins.Items.Count);
        Assert.Equal(6, pinned.Items.Count);
        var secondHost = (ModuleModeHost)secondDocument.Content;
        void SwitchMode(ModuleModeHost host, string name) => ((DockPanel)host.Content).Children
            .OfType<WrapPanel>().Single().Children.OfType<Button>().Single(b => Equals(b.Content, name))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        SwitchMode(secondHost, "Asset lookup");
        var assetView = (ItemsView)secondHost.ActiveContent;
        PumpUntil(() => ((Button)assetView.FindName("SearchButton")).IsEnabled);
        Assert.Equal("Find items by asset", ((TextBlock)assetView.FindName("SearchHeading")).Text);
        Assert.Empty(((DataGrid)assetView.FindName("PinnedResults")).Items.Cast<object>());
        ((TextBox)assetView.FindName("SearchText")).Text = "hm_cloth252";
        ((Button)assetView.FindName("SearchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var assetResults = (DataGrid)assetView.FindName("Results");
        PumpUntil(() => assetResults.Items.Count == 1 && !assetView.IsBusy);
        Assert.Equal(1, Assert.IsType<VirtualSearchResults<ItemsView.SearchRow>.Slot>(assetResults.Items[0]).Row!.Id);
        assetResults.SelectedIndex = 0;
        PumpUntil(() => assetView.SelectedItemId == 1 && !assetView.IsBusy);
        ((System.Windows.Documents.Hyperlink)assetView.FindName("ItemCommandLink"))
            .RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
        Assert.Equal("/item add self 1 1", clipboard.Text);
        var assetFiles = ((DataGrid)assetView.FindName("AssetResults")).Items.Cast<ItemAsset>().ToList();
        Assert.Equal("test.cdf", Assert.Single(assetFiles).Filename);
        Assert.Equal(25, assetFiles[0].Id);
        Assert.Equal(Visibility.Visible, ((Expander)assetView.FindName("AssetSection")).Visibility);
        var assetState = secondHost.CaptureState();
        var restoredHost = new ModuleModeHost(new ItemsModule().DataWindow, content.Get("items")!);
        restoredHost.RestoreState(assetState);
        var restoredAssetView = (ItemsView)restoredHost.ActiveContent;
        restoredAssetView.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        PumpUntil(() => restoredAssetView.SelectedItemId == 1 && !restoredAssetView.IsBusy);
        Assert.Equal("Find items by asset", ((TextBlock)restoredAssetView.FindName("SearchHeading")).Text);
        Assert.Single(((DataGrid)restoredAssetView.FindName("Results")).Items.Cast<object>());
        SwitchMode(secondHost, "Browse");
        Assert.Same(secondView, secondHost.ActiveContent);
        Assert.Equal("test.cdf", Assert.Single(((DataGrid)itemsView.FindName("AssetResults")).Items.Cast<ItemAsset>()).Filename);
        Assert.Equal(5, secondPins.Items.Count);
        SwitchMode(secondHost, "Asset lookup");
        Assert.Same(assetView, secondHost.ActiveContent);
        Assert.Equal(1, assetView.SelectedItemId);
        secondDocument.Close();
        itemManager.Layout.Descendents().OfType<LayoutDocument>().Single(d => d.ContentId == "dw_items_1").IsSelected = true;

        var searchText = (TextBox)itemsView.FindName("SearchText");
        var categoryFilter = (ComboBox)itemsView.FindName("CategoryFilter");
        Assert.DoesNotContain(((IEnumerable<ItemCategory>)categoryFilter.ItemsSource), c => c.Id == 20);
        Assert.Contains(((IEnumerable<ItemCategory>)categoryFilter.ItemsSource), c => c.Id == 10 && c.Name == "Weapons (1)");
        Assert.Equal(6, pinned.Items.Count);
        categoryFilter.SelectedIndex = 0;
        searchText.Text = "";
        ((Button)itemsView.FindName("SearchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => results.Items.Count == 1008 && results.IsEnabled);
        results.SelectedIndex = 0;
        PumpUntil(() => editButton.IsEnabled);
        editor.UpdateLayout();
        var searchScroll = FindVisual<ScrollViewer>(results)!;
        var extent = searchScroll.ExtentHeight;
        Assert.Equal(1008, extent);
        var last = Assert.IsType<VirtualSearchResults<ItemsView.SearchRow>.Slot>(results.Items[1007]);
        Assert.Null(last.Row);
        searchScroll.ScrollToEnd();
        PumpUntil(() => last.Row is not null);
        Assert.Equal(extent, searchScroll.ExtentHeight);
        Assert.Equal(searchScroll.ScrollableHeight, searchScroll.VerticalOffset);
        Assert.Null(Assert.IsType<VirtualSearchResults<ItemsView.SearchRow>.Slot>(results.Items[500]).Row);
        Assert.Equal(1, Assert.IsType<VirtualSearchResults<ItemsView.SearchRow>.Slot>(results.SelectedItem).Row!.Id);
        searchText.Text = "Sword";
        ((Button)itemsView.FindName("SearchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => results.Items.Count == 1 && results.IsEnabled);
        pinned.SelectedIndex = 1;
        PumpUntil(() => ((TextBlock)itemsView.FindName("ItemIdText")).Text == "Item #2" && editButton.IsEnabled);
        Assert.Null(results.SelectedItem);
        results.SelectedIndex = 0;
        PumpUntil(() => ((TextBlock)itemsView.FindName("ItemIdText")).Text == "Item #1" && editButton.IsEnabled);
        Assert.Null(pinned.SelectedItem);
        editor.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)editor.ActualWidth, (int)editor.ActualHeight,
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(editor);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var preview = File.Create(Path.Combine(Path.GetTempPath(), "MistItems-preview.png")))
            encoder.Save(preview);

        editButton.IsChecked = true;
        editButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var descriptionEditor = (TextBox)itemsView.FindName("DescriptionEditor");
        var descriptionField = (ItemField)descriptionEditor.DataContext;
        var nullMenu = descriptionEditor.ContextMenu;
        nullMenu.PlacementTarget = descriptionEditor;
        nullMenu.IsOpen = true;
        PumpUntil(() => nullMenu.DataContext == descriptionField);
        ((MenuItem)nullMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        nullMenu.IsOpen = false;
        Assert.True(descriptionField.IsNull);
        Assert.Equal("A sturdy sword.", descriptionField.Value);
        ((Button)itemsView.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Null(service.Load(1).Records.Single(r => r.Key == "localized:description").Values["en_us"]);
        editButton.IsChecked = true;
        editButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        descriptionField = (ItemField)descriptionEditor.DataContext;
        nullMenu.PlacementTarget = descriptionEditor;
        nullMenu.IsOpen = true;
        PumpUntil(() => nullMenu.DataContext == descriptionField);
        ((MenuItem)nullMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        nullMenu.IsOpen = false;
        Assert.False(descriptionField.IsNull);
        Assert.Equal("", descriptionField.Value);
        ((Button)itemsView.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("", service.Load(1).Records.Single(r => r.Key == "localized:description").Values["en_us"]);
        editButton.IsChecked = true;
        editButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var fields = (ItemsControl)itemsView.FindName("Fields");
        ItemField Level(ItemsControl grid) => grid.Items.Cast<ItemField>().Single(f => f.Table == "items" && f.Name == "level");
        Level(fields).Value = "9";
        ((Button)itemsView.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(9L, service.Load(1).Records[0].Values["level"]);
        editButton.IsChecked = true;
        editButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Level(fields).Value = "11";
        pinned.SelectedIndex = 0;
        Assert.Null(results.SelectedItem);
        itemManager.Layout.Descendents().OfType<LayoutDocument>()
            .Single(d => d.ContentId == "dw_items_1").Float();
        editor.Close();
        service.Apply(service.Load(1), [new("items", "level", "10")]);

        var reopened = ItemsWindow();
        reopened.Show();
        ((Button)reopened.FindName("RestoreSessionButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var reopenedManager = (DockingManager)reopened.FindName("DockManager");
        var reopenedView = (ItemsView)((ModuleModeHost)reopenedManager.Layout.Descendents().OfType<LayoutDocument>()
            .Single(d => d.ContentId == "dw_items_1").Content).ActiveContent;
        var reopenedFields = (ItemsControl)reopenedView.FindName("Fields");
        PumpUntil(() => reopenedView.HasChanges && ((Button)reopenedView.FindName("ApplyButton")).IsEnabled);
        Assert.True(reopenedManager.Layout.Descendents().OfType<LayoutDocument>()
            .Single(d => d.ContentId == "dw_items_1").IsFloating);
        Assert.Equal("11", Level(reopenedFields).Value);
        Assert.Equal("Sword", ((TextBox)reopenedView.FindName("SearchText")).Text);
        Assert.Equal(6, ((DataGrid)reopenedView.FindName("PinnedResults")).Items.Count);
        Assert.Null(((DataGrid)reopenedView.FindName("Results")).SelectedItem);
        Assert.Equal(1, Assert.IsType<ItemsView.SearchRow>(
            ((DataGrid)reopenedView.FindName("PinnedResults")).SelectedItem).Id);
        ((Button)reopenedView.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(10L, service.Load(1).Records[0].Values["level"]);
        ((Button)reopenedView.FindName("DiscardButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("10", Level(reopenedFields).Value);
        Assert.False(reopenedView.HasChanges);
        reopened.Close();
    }

    private static void PumpUntil(Func<bool> condition)
    {
        var frame = new DispatcherFrame();
        var timeout = DateTime.UtcNow.AddSeconds(10);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (condition() || DateTime.UtcNow >= timeout) frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Assert.True(condition(), "The Items UI did not finish loading.");
    }

    private static T? FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindVisual<T>(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }

    private sealed class TestClipboard : ITextClipboard
    {
        public string Text { get; set; } = "";
        public string GetText() => Text;
        public void SetText(string text) => Text = text;
    }
}
