// Author: AAmistAI
using System.Windows;
using MistUi;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MistApp.Shell;
using MistCore.Db.Game;
using MistModules.Contracts;
using MistModules.Loot;
using MistModules.Loot.Layout;
using MistModules.Loot.Services;

namespace MistTests.Loot;

internal static class LootUiChecks
{
    public static void Run(string folder)
    {
        var path = Path.Combine(folder, "loot-ui.sqlite3"); LootServiceTests.CreateDatabase(path);
        using var db = new GameDatabase(path); db.Open(); var service = new LootService(db, new MistModules.Items.Services.ItemService(db));
        LootView Create(bool select) => new(service, new ItemContextStub(), select,
            _ => BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4));
        var registration = new DataWindowContentRegistration(new()
        {
            ["Loot packs"] = new() { ViewFactory = () => Create(false) },
            ["Select items"] = new() { ViewFactory = () => Create(true) },
            ["Loot Sheets"] = new() { ViewFactory = () => new LootSheetsView(new LootSheetStore(Path.Combine(folder, "sheets.sqlite3")), service, Create(false)) }
        });
        ModuleModeHost Host() => new(new LootModule().DataWindow, registration);
        var host = Host(); var window = new Window { Content = host, Width = 1440, Height = 950,
            Style = (System.Windows.Style)Application.Current.FindResource(typeof(Window)), Title = "Loot UI verification" };
        window.Show();
        try
        {
            var view = (LootView)host.ActiveContent;
            Click(view, "SearchButton");
            Pump(() => Get<DataGrid>(view, "Results").Items.Count == 2 && Get<Button>(view, "SearchButton").IsEnabled);
            Get<DataGrid>(view, "Results").SelectedIndex = 0;
            Pump(() => Get<ToggleButton>(view, "EditToggle").IsEnabled);
            Assert.Equal(3, Get<ItemsControl>(view, "Preview").Items.Count);
            Assert.Equal("50%", ((LootView.PreviewRow)Get<ItemsControl>(view, "Preview").Items[0]).Entry.Chance);
            Assert.NotNull(((LootView.PreviewRow)Get<ItemsControl>(view, "Preview").Items[0]).Icon);
            Get<ToggleButton>(view, "EditToggle").IsChecked = true; Click(view, "EditToggle");
            Assert.True(view.IsEditing);
            var editors = Get<ItemsControl>(view, "Records").Items.Cast<LootView.RecordEditor>().ToList();
            var rate = editors.Single(e => e.Record.Key == "loots:1").Fields.Single(f => f.Name == "drop_rate");
            rate.Value = "2500000";
            Pump(() => ((LootView.PreviewRow)Get<ItemsControl>(view, "Preview").Items[0]).Entry.Chance == "25%");
            Assert.True(view.HasChanges);
            var bar = (WrapPanel)((DockPanel)host.Content).Children[0];
            bar.Children.OfType<Button>().Single(b => Equals(b.Content, "Select items")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var selection = (LootView)host.ActiveContent;
            Assert.NotSame(view, selection);
            Click(selection, "SearchButton");
            Pump(() => Get<DataGrid>(selection, "Results").Items.Count == 1 && Get<Button>(selection, "SearchButton").IsEnabled);
            Get<DataGrid>(selection, "Results").SelectedIndex = 0;
            Pump(() => Get<ToggleButton>(selection, "EditToggle").IsEnabled);
            Assert.All(Get<ItemsControl>(selection, "Preview").Items.Cast<LootView.PreviewRow>(), r => Assert.Equal("Player choice", r.Entry.Chance));
            Assert.Equal(Visibility.Collapsed, Get<Button>(selection, "AddGroupButton").Visibility);
            bar.Children.OfType<Button>().Single(b => Equals(b.Content, "Loot packs")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(view, host.ActiveContent); Assert.True(view.HasChanges);
            var state = host.CaptureState();
            var restored = Host(); restored.RestoreState(state); window.Content = restored;
            var restoredView = (LootView)restored.ActiveContent;
            try { Pump(() => restoredView.HasChanges && Get<Button>(restoredView, "ApplyButton").IsEnabled); }
            catch (Exception ex) { throw new InvalidOperationException(Get<TextBlock>(restoredView, "Status").Text + " Editing=" + restoredView.IsEditing + " Dirty=" + restoredView.HasChanges, ex); }
            Assert.Equal("25%", ((LootView.PreviewRow)Get<ItemsControl>(restoredView, "Preview").Items[0]).Entry.Chance);
            Click(restoredView, "ApplyButton"); Assert.False(restoredView.HasChanges);
            Assert.Equal(2500000, LootService.Number(service.Load(false, 10).Records.Single(r => r.Key == "loots:1"), "drop_rate"));
            Click(restoredView, "NewButton"); Assert.True(restoredView.HasChanges);
            Click(restoredView, "AddItemButton"); Assert.Single(Get<ItemsControl>(restoredView, "Preview").Items);
            Click(restoredView, "DiscardButton"); Assert.False(restoredView.HasChanges);
            LootServiceTests.AddSearchRows(db);
            foreach (var mode in new[] { "Loot packs", "Select items" })
            {
                var restoredBar = (WrapPanel)((DockPanel)restored.Content).Children[0];
                restoredBar.Children.OfType<Button>().Single(b => Equals(b.Content, mode)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var scrollingView = (LootView)restored.ActiveContent;
                Assert.Null(scrollingView.FindName("NextButton")); Assert.Null(scrollingView.FindName("PreviousButton"));
                Click(scrollingView, "SearchButton");
                var results = Get<DataGrid>(scrollingView, "Results");
                Pump(() => results.Items.Count == 1007 && results.IsEnabled);
                results.SelectedIndex = 0;
                Pump(() => Get<ToggleButton>(scrollingView, "EditToggle").IsEnabled);
                Get<ToggleButton>(scrollingView, "EditToggle").IsChecked = true; Click(scrollingView, "EditToggle");
                var parent = Get<ItemsControl>(scrollingView, "Records").Items.Cast<LootView.RecordEditor>().First();
                parent.Fields.Single(f => f.Name == (mode == "Loot packs" ? "name" : "desc")).Value = "Preserved draft";
                var viewer = FindScrollViewer(results)!;
                window.UpdateLayout();
                var extent = viewer.ExtentHeight;
                Assert.Equal(1007, extent);
                var last = Assert.IsType<VirtualSearchResults<LootSearchRow>.Slot>(results.Items[1006]);
                Assert.Null(last.Row);
                viewer.ScrollToEnd();
                Pump(() => last.Row is not null);
                Assert.Equal(extent, viewer.ExtentHeight);
                Assert.Equal(viewer.ScrollableHeight, viewer.VerticalOffset);
                Assert.Null(Assert.IsType<VirtualSearchResults<LootSearchRow>.Slot>(results.Items[500]).Row);
                Assert.NotNull(results.SelectedItem); Assert.True(scrollingView.HasChanges);
                var scrollState = restored.CaptureState();
                var reloadedHost = Host(); reloadedHost.RestoreState(scrollState); window.Content = reloadedHost;
                restored = reloadedHost;
                var reloadedView = (LootView)restored.ActiveContent;
                Pump(() => Get<DataGrid>(reloadedView, "Results").Items.Count == 1007 && reloadedView.HasChanges && Get<Button>(reloadedView, "ApplyButton").IsEnabled);
                Assert.NotNull(Get<DataGrid>(reloadedView, "Results").SelectedItem);
                Click(reloadedView, "DiscardButton");
            }
        }
        finally { window.Close(); }
        var store = new LootSheetStore(Path.Combine(folder, "sheet-check.sqlite3"));
        var sheetId = store.Create("Mob drops"); store.Add(sheetId, 10); store.Add(sheetId, 11);
        var editor = Create(false);
        var sheetsView = new LootSheetsView(store, service, editor);
        var sheetsWindow = new Window { Content = sheetsView, Width = 1440, Height = 950 };
        sheetsWindow.Show();
        try
        {
            Pump(() => !sheetsView.IsBusy);
            var tabs = ((DockPanel)sheetsView.Content).Children.OfType<TabControl>().Single();
            var overview = (StackPanel)((ScrollViewer)((TabItem)tabs.Items[0]).Content).Content;
            Assert.Equal(2, overview.Children.Count);
            var packPanel = (StackPanel)((Expander)overview.Children[0]).Content;
            Assert.Equal(3, packPanel.Children.OfType<DataGrid>().Single().Items.Count);
            var actions = packPanel.Children.OfType<WrapPanel>().Single();
            actions.Children.OfType<Button>().Single(b => Equals(b.Content, "Open / edit pack")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, tabs.SelectedIndex); Assert.Equal(10, editor.CurrentPackId);
            var saved = sheetsView.CaptureState();
            var replacement = new LootSheetsView(store, service, Create(false)); replacement.RestoreState(saved);
            sheetsWindow.Content = replacement;
            Pump(() => !replacement.IsBusy);
            Assert.Equal(sheetId, System.Text.Json.JsonSerializer.Deserialize<LootSheetsView.Saved>(replacement.CaptureState())!.Sheet);
            actions.Children.OfType<Button>().Single(b => Equals(b.Content, "Remove from sheet")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(() => !sheetsView.IsBusy);
            Assert.Equal(new long[] { 11 }, store.Packs(sheetId));
            Assert.Equal(10, service.Load(false, 10).Id);
        }
        finally { sheetsWindow.Close(); }
    }
    private static T Get<T>(FrameworkElement root, string name) where T : class => (T)root.FindName(name);
    private static void Click(FrameworkElement root, string name) => Get<ButtonBase>(root, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        return null;
    }
    private static void Pump(Func<bool> condition)
    {
        var frame = new DispatcherFrame(); var until = DateTime.UtcNow.AddSeconds(10);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (condition() || DateTime.UtcNow >= until) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Assert.True(condition(), "Loot UI did not finish loading.");
    }
    private sealed class ItemContextStub : UserControl, IItemContextContent
    {
        public long? SelectedItemId => 1;
        public bool DetailsVisible => false;
        public event Action<long?>? SelectedItemChanged { add { } remove { } }
        public event Action<bool>? DetailsVisibilityChanged { add { } remove { } }
        public string CaptureState() => "{}";
        public void RestoreState(string state) { }
        public bool CanClose() => true;
    }
}

