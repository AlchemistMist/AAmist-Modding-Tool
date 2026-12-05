// Author: AAmistAI
using System.Windows;
using MistUi;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MistCore.Db.Game;
using MistModules.Crafts.Layout;
using MistModules.Crafts.Services;
using MistModules.Items.Layout;
using MistModules.Items.Services;
using MistModules.Contracts;

using MistTests.Helpers;

namespace MistTests.Crafts;

// Runs on the existing shell test's STA thread and Application instance.
internal static class CraftUiChecks
{
    public static void Run(string folder)
    {
        var path = Path.Combine(folder, "crafts-ui.sqlite3");
        CraftServiceTests.CreateDatabase(path);
        using var database = new GameDatabase(path);
        database.Open();
        using (var connection = database.OpenConnection(readOnly: false))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE crafts SET craft_c_category_id=21,craft_d_category_id=31 WHERE id=10; UPDATE crafts SET craft_c_category_id=22,craft_d_category_id=32 WHERE id=20;";
            command.ExecuteNonQuery();
        }
        var service = new CraftService(database, new MistModules.Items.Services.ItemService(database));
        var items = new ItemsView(new ItemService(database), listColumns: ["Icon", "Id", "Name"]);
        var clipboard = new TestClipboard();
        var view = new CraftsView(service, items, iconFactory: _ => BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[4],4), clipboard: clipboard);
        Window Host(CraftsView content) => new() { Content = content, Width = 1720, Height = 950,
            Style = (System.Windows.Style)Application.Current.FindResource(typeof(Window)), Title = "Crafts UI verification" };
        var window = Host(view);
        window.Show();
        try
        {
            PumpUntil(() => Get<Button>(items, "SearchButton").IsEnabled);
            PumpUntil(() => Get<Button>(view, "SearchButton").IsEnabled);
            var categoryA = Get<ComboBox>(view, "CategoryAFilter");
            var categoryD = Get<ComboBox>(view, "CategoryDFilter");
            void SelectCategory(ComboBox filter, long? id) => filter.SelectedItem = ((IEnumerable<CraftCategory>)filter.ItemsSource).Single(c => c.Id == id);
            SelectCategory(categoryD, 31);
            SelectCategory(categoryA, 1);
            Assert.Equal(31, ((CraftCategory)categoryD.SelectedItem).Id);
            SelectCategory(categoryA, 2);
            Assert.Null(((CraftCategory)categoryD.SelectedItem).Id);
            Assert.DoesNotContain(((IEnumerable<CraftCategory>)categoryD.ItemsSource), c => c.Id == 31);
            SelectCategory(categoryA, null);
            var itemTypes = Get<ComboBox>(items, "TypeFilter");
            var itemCategories = Get<ComboBox>(items, "CategoryFilter");
            itemTypes.SelectedItem = ((IEnumerable<ItemType>)itemTypes.ItemsSource).Single(t => t.Id == 1);
            Assert.DoesNotContain(((IEnumerable<ItemCategory>)itemCategories.ItemsSource), c => c.Id == 20);
            itemCategories.SelectedItem = ((IEnumerable<ItemCategory>)itemCategories.ItemsSource).Single(c => c.Id == 10);
            itemTypes.SelectedIndex = 0;
            Assert.Equal(10, ((ItemCategory)itemCategories.SelectedItem).Id);
            itemCategories.SelectedIndex = 0;
            Assert.Equal(3, Get<DataGrid>(items, "Results").Columns.Count);
            Assert.Equal(3, Get<DataGrid>(items, "PinnedResults").Columns.Count);
            Assert.DoesNotContain(Get<DataGrid>(items, "Results").Columns, c => Equals(c.Header, "Level"));
            items.SetListColumns(["Name", "Id"]);
            Assert.Equal("Name", Get<DataGrid>(items, "Results").Columns[0].Header);
            Assert.Throws<ArgumentException>(() => items.SetListColumns(["NoSuchColumn"]));
            Assert.Equal(2, Get<DataGrid>(items, "Results").Columns.Count);
            items.SetListColumns(["Icon", "Id", "Name"]);
            Get<TextBox>(items, "SearchText").Text = "Sword";
            Click(items, "SearchButton");
            PumpUntil(() => Get<DataGrid>(items, "Results").Items.Count == 1 && Get<DataGrid>(items, "Results").IsEnabled);
            Get<DataGrid>(items, "Results").SelectedIndex = 0;
            PumpUntil(() => items.SelectedItemId == 1 && Get<ToggleButton>(items, "ModeToggle").IsEnabled);
            Assert.Null(view.FindName("SelectedItemText"));
            Assert.Null(view.FindName("UseSelectedItem"));
            Assert.Null(view.FindName("ActabilityFilter"));
            Click(items, "PinButton");
            Assert.Single(Get<DataGrid>(items, "PinnedResults").Items.Cast<object>());
            Click(items, "ClearPinnedButton");
            Assert.Empty(Get<DataGrid>(items, "PinnedResults").Items.Cast<object>());
            Assert.Equal(1, items.SelectedItemId);
            var detailsToggle = Get<CheckBox>(items, "DetailsToggle");
            detailsToggle.IsChecked = false;
            detailsToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(Visibility.Collapsed, Get<DockPanel>(items, "DetailPanel").Visibility);
            Assert.Equal(940, Get<Grid>(view, "LayoutRoot").MinWidth);
            Get<TextBox>(view, "SearchText").Text = "Healing Potion";
            Get<ToggleButton>(view, "ProduceToggle").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(Get<ToggleButton>(view, "ProduceToggle").IsChecked);
            Assert.False(Get<ToggleButton>(view, "BothToggle").IsChecked);
            Click(view, "SearchButton");
            PumpUntil(() => Get<Button>(view, "SearchButton").IsEnabled && Get<DataGrid>(view, "Results").Items.Count == 1);
            Assert.Equal(20, ((VirtualSearchResults<CraftsView.SearchRow>.Slot)Get<DataGrid>(view, "Results").Items[0]).Row!.Id);
            Get<ToggleButton>(view, "UseToggle").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Click(view, "SearchButton");
            PumpUntil(() => Get<Button>(view, "SearchButton").IsEnabled && Get<DataGrid>(view, "Results").Items.Count == 1);
            Assert.Equal(10, ((VirtualSearchResults<CraftsView.SearchRow>.Slot)Get<DataGrid>(view, "Results").Items[0]).Row!.Id);
            Get<ToggleButton>(view, "BothToggle").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Click(view, "SearchButton");
            PumpUntil(() => Get<Button>(view, "SearchButton").IsEnabled && Get<DataGrid>(view, "Results").Items.Count == 2);
            Get<TextBox>(view, "SearchText").Text = "Iron Sword";
            Get<ToggleButton>(view, "ProduceToggle").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Click(view, "SearchButton");
            PumpUntil(() => Get<DataGrid>(view, "Results").Items.Count == 1 && Get<DataGrid>(view, "Results").IsEnabled);
            Get<DataGrid>(view, "Results").SelectedIndex = 0;
            PumpUntil(() => Get<ToggleButton>(view, "ModeToggle").IsEnabled);
            Assert.Equal("Forge Sword", Get<TextBlock>(view, "CraftTitle").Text);
            Assert.True(Get<Expander>(view, "CraftingInfo").IsExpanded);
            Assert.Equal(Visibility.Visible, view.OverviewVisibility);
            Assert.Equal("Iron Sword", Assert.Single(view.OverviewProducts).Name);
            Assert.Equal("Item ID: 1", view.OverviewProducts[0].ItemId);
            Assert.Equal("x1", view.OverviewProducts[0].Count);
            Assert.Equal(2, view.OverviewMaterials.Count);
            Assert.NotNull(view.OverviewMaterials[0].Icon);
            Assert.Contains("Cost: 0c", view.OverviewCosts);
            Assert.NotNull(((VirtualSearchResults<CraftsView.SearchRow>.Slot)Get<DataGrid>(view, "Results").Items[0]).Row!.Icon);
            Click(view, "PinButton");
            PumpUntil(() => Get<DataGrid>(view, "PinnedResults").Items.Count == 1 && Get<Button>(view, "SearchButton").IsEnabled);
            Click(view, "CopyPinnedButton");
            Assert.Contains("(crafts, 10)", clipboard.Text);
            clipboard.Text = "(crafts,20)\n(crafts,999)";
            Click(view, "PastePinnedButton");
            PumpUntil(() => Get<DataGrid>(view, "PinnedResults").Items.Count == 2 && Get<Button>(view, "SearchButton").IsEnabled);
            clipboard.Text = "(items,1)";
            Click(view, "PastePinnedButton");
            Assert.Equal(2, Get<DataGrid>(view, "PinnedResults").Items.Count);
            Click(view, "ClearPinnedButton");
            Assert.Empty(Get<DataGrid>(view, "PinnedResults").Items.Cast<object>());
            clipboard.Text = "(crafts,10)\n(crafts,20)";
            Click(view, "PastePinnedButton");
            PumpUntil(() => Get<DataGrid>(view, "PinnedResults").Items.Count == 2 && Get<Button>(view, "SearchButton").IsEnabled);
            Get<DataGrid>(view, "PinnedResults").SelectedIndex = 0;
            Assert.Null(Get<DataGrid>(view, "Results").SelectedItem);
            window.UpdateLayout();
            var editors = Get<ItemsControl>(view, "Records").Items.Cast<CraftRecordEditor>().ToList();
            Assert.Contains(editors, e => e.Title.Contains("Healing Potion"));
            Assert.DoesNotContain(editors, e => e.Record.Table == "localized_texts");
            Assert.Equal("craft_products", editors[0].Record.Table);
            Assert.True(editors.FindIndex(e => e.Record.Table == "craft_products") < editors.FindIndex(e => e.Record.Table == "craft_materials"));
            var toggle = Get<ToggleButton>(view, "ModeToggle");
            toggle.IsChecked = true;
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(view.IsEditing);
            window.UpdateLayout();
            Assert.Contains(Visuals<TextBox>(view), t => t.DataContext is CraftField { Name: "amount" } && t.IsVisible && !t.IsReadOnly);
            var amount = editors.Single(e => e.Record.Key == "craft_materials:100").Fields.Single(f => f.Name == "amount");
            amount.Value = "9";
            Assert.Equal("x9", view.OverviewMaterials[0].Count);
            Assert.Equal("Material - Healing Potion 9x", editors.Single(e => e.Record.Key == "craft_materials:100").Title);
            var materialId = editors.Single(e => e.Record.Key == "craft_materials:100").Fields.Single(f => f.Name == "item_id");
            materialId.Value = "1";
            Assert.Equal("Iron Sword", view.OverviewMaterials[0].Name);
            Assert.Equal("Material - Iron Sword 9x", editors.Single(e => e.Record.Key == "craft_materials:100").Title);
            materialId.Value = "2";
            var materialButton = Get<Button>(view, "AddMaterialButton");
            var productButton = Get<Button>(view, "AddProductButton");
            Assert.True(((Panel)materialButton.Parent).Children.IndexOf(materialButton) < ((Panel)productButton.Parent).Children.IndexOf(productButton));
            Click(view, "AddProductButton");
            Assert.Contains(Get<ItemsControl>(view, "Records").Items.Cast<CraftRecordEditor>(),
                editor => !editor.Record.Exists && editor.Title == "Product - Iron Sword 100x");
            Assert.True(view.HasChanges);
            Assert.True(Get<Button>(view, "ApplyButton").IsEnabled);
            SelectCategory(categoryD, 31);
            SelectCategory(categoryA, 1);
            var saved = view.CaptureState();

            var screenshot = Environment.GetEnvironmentVariable("MIST_CRAFTS_SCREENSHOT");
            if (!string.IsNullOrEmpty(screenshot))
            {
                window.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(view);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var output = File.Create(screenshot);
                encoder.Save(output);
            }

            var restoredItems = new ItemsView(new ItemService(database), listColumns: ["Icon", "Id", "Name"]);
            var restored = new CraftsView(service, restoredItems);
            restored.RestoreState(saved);
            var restoredWindow = Host(restored);
            restoredWindow.Show();
            try
            {
                PumpUntil(() => restored.HasChanges && Get<Button>(restored, "ApplyButton").IsEnabled && restoredItems.SelectedItemId == 1);
                Assert.False(restoredItems.DetailsVisible);
                Assert.True(Get<ToggleButton>(restored, "ProduceToggle").IsChecked);
                Assert.Equal(1, ((CraftCategory)Get<ComboBox>(restored, "CategoryAFilter").SelectedItem).Id);
                Assert.Equal(31, ((CraftCategory)Get<ComboBox>(restored, "CategoryDFilter").SelectedItem).Id);
                Assert.Equal(2, Get<DataGrid>(restored, "PinnedResults").Items.Count);
                Assert.Null(Get<DataGrid>(restored, "Results").SelectedItem);
                Assert.Equal(10, ((CraftsView.SearchRow)Get<DataGrid>(restored, "PinnedResults").SelectedItem).Id);
                var restoredEditors = Get<ItemsControl>(restored, "Records").Items.Cast<CraftRecordEditor>().ToList();
                Assert.Equal("9", restoredEditors.Single(e => e.Record.Key == "craft_materials:100").Fields.Single(f => f.Name == "amount").Value);
                Assert.Equal("x9", restored.OverviewMaterials[0].Count);
                Assert.Equal(2, restored.OverviewProducts.Count);
                Assert.Contains(restoredEditors, e => !e.Record.Exists && e.Record.Table == "craft_products");
                Click(restored, "ApplyButton");
                Assert.False(restored.HasChanges);
                Assert.Equal(9L, service.Load(10).Records.Single(r => r.Key == "craft_materials:100").Values["amount"]);
                Assert.Equal(2, service.Load(10).Records.Count(r => r.Table == "craft_products"));
                Click(restored, "CloneCraftButton");
                Assert.True(restored.HasChanges);
                Assert.True(restored.IsEditing);
                Assert.Equal("New craft (unapplied)", Get<TextBlock>(restored, "CraftIdText").Text);
                Assert.False(Get<Button>(restored, "CloneCraftButton").IsEnabled);
                Click(restored, "DiscardButton");
                Assert.False(restored.HasChanges);
                Click(restored, "NewCraftButton");
                Assert.True(restored.HasChanges);
                var newDraftState = restored.CaptureState();
                var draftRestored = new CraftsView(service, new ItemsView(new ItemService(database)));
                draftRestored.RestoreState(newDraftState);
                var draftWindow = Host(draftRestored);
                draftWindow.Show();
                try
                {
                    PumpUntil(() => draftRestored.HasChanges && Get<Button>(draftRestored, "ApplyButton").IsEnabled);
                    Assert.Equal("New craft (unapplied)", Get<TextBlock>(draftRestored, "CraftIdText").Text);
                    Click(draftRestored, "ApplyButton");
                    Assert.False(draftRestored.HasChanges);
                    Assert.Equal("New craft", Get<TextBlock>(draftRestored, "CraftTitle").Text);
                }
                finally { draftWindow.Close(); }
                Click(restored, "DiscardButton");
                Click(restored, "ClearPinnedButton");
                Assert.Empty(Get<DataGrid>(restored, "PinnedResults").Items.Cast<object>());
            }
            finally { restoredWindow.Close(); }

            var conflict = new CraftsView(service, new ItemsView(new ItemService(database), listColumns: ["Id", "Name"]));
            conflict.RestoreState(saved);
            var conflictWindow = Host(conflict);
            conflictWindow.Show();
            try
            {
                PumpUntil(() => Get<TextBlock>(conflict, "Status").Text.Contains("changed since"));
                Assert.False(Get<Button>(conflict, "ApplyButton").IsEnabled);
                Click(conflict, "DiscardButton");
                Assert.False(conflict.HasChanges);
                Assert.False(conflict.IsEditing);
                Assert.Equal("9", Get<ItemsControl>(conflict, "Records").Items.Cast<CraftRecordEditor>()
                    .Single(e => e.Record.Key == "craft_materials:100").Fields.Single(f => f.Name == "amount").Value);
            }
            finally { conflictWindow.Close(); }
        }
        finally { window.Close(); }
        RunScrollingChecks(database, service, Host);
    }

    private static void RunScrollingChecks(GameDatabase database, CraftService service, Func<CraftsView, Window> host)
    {
        using (var connection = CompactFixture.OpenSeedConnection(database))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                WITH RECURSIVE ids(n) AS (SELECT 100 UNION ALL SELECT n+1 FROM ids WHERE n<1104)
                INSERT INTO crafts(id,title) SELECT n,'Extra recipe ' || n FROM ids;
                """;
            command.ExecuteNonQuery();
        }
        CraftsView Create() => new(service, new ItemsView(new ItemService(database)));
        var view = Create();
        var window = host(view);
        window.Show();
        try
        {
            PumpUntil(() => Get<Button>(view, "SearchButton").IsEnabled);
            Assert.Null(view.FindName("PreviousButton"));
            Assert.Null(view.FindName("NextButton"));
            Assert.Null(view.FindName("PageText"));
            Get<TextBox>(view, "SearchText").Text = "Extra recipe";
            Click(view, "SearchButton");
            var results = Get<DataGrid>(view, "Results");
            PumpUntil(() => results.IsEnabled && results.Items.Count == 1005);
            Assert.Equal("1,005 crafts", Get<TextBlock>(view, "SearchCount").Text);
            results.SelectedIndex = 0;
            PumpUntil(() => Get<ToggleButton>(view, "ModeToggle").IsEnabled);
            window.UpdateLayout();
            var scroll = Visuals<ScrollViewer>(results).First();
            var extent = scroll.ExtentHeight;
            Assert.Equal(1005, extent);
            var last = Assert.IsType<VirtualSearchResults<CraftsView.SearchRow>.Slot>(results.Items[1004]);
            Assert.Null(last.Row);
            scroll.ScrollToEnd();
            PumpUntil(() => last.Row is not null);
            Assert.Equal(extent, scroll.ExtentHeight);
            Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);
            Assert.Null(Assert.IsType<VirtualSearchResults<CraftsView.SearchRow>.Slot>(results.Items[500]).Row);
            Assert.Equal(100, ((VirtualSearchResults<CraftsView.SearchRow>.Slot)results.SelectedItem).Row!.Id);
            var saved = view.CaptureState();
            var restored = Create();
            restored.RestoreState(saved);
            var restoredWindow = host(restored);
            restoredWindow.Show();
            try
            {
                PumpUntil(() => Get<Button>(restored, "SearchButton").IsEnabled
                    && Get<DataGrid>(restored, "Results").Items.Count == 1005
                    && Get<DataGrid>(restored, "Results").SelectedItem is VirtualSearchResults<CraftsView.SearchRow>.Slot { Row.Id: 100 });
            }
            finally { restoredWindow.Close(); }
            Get<TextBox>(view, "SearchText").Text = "Forge Sword";
            Click(view, "SearchButton");
            PumpUntil(() => results.IsEnabled && results.Items.Count == 1);
            Assert.Equal("1 craft", Get<TextBlock>(view, "SearchCount").Text);
        }
        finally { window.Close(); }
    }
    private sealed class TestClipboard : ITextClipboard
    {
        public string Text { get; set; } = "";
        public string GetText() => Text;
        public void SetText(string text) => Text = text;
    }
    private static T Get<T>(FrameworkElement view, string name) where T : FrameworkElement => (T)view.FindName(name);
    private static void Click(FrameworkElement view, string name) => Get<Button>(view, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    private static void PumpUntil(Func<bool> condition)
    {
        var frame = new DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (condition() || DateTime.UtcNow >= deadline) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Assert.True(condition(), "Crafts UI did not finish loading.");
    }
}
