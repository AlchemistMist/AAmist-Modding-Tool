// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Input;
using MistApp.Shell;
using MistCore.Db.Game;
using MistModules.Npcs.Services;
using MistModules.Vendors.Layout;
using MistModules.Vendors.Services;
using MistModules.Items.Layout;
using MistModules.Items.Services;
namespace MistTests.Vendors;

internal static class VendorsUiChecks
{
    public static void Run(string folder)
    {
        var path = Path.Combine(folder, "vendors-ui.sqlite3"); VendorsServiceTests.CreateDatabase(path);
        using var db = new GameDatabase(path); db.Open(); var service = new VendorsService(db);
        VendorsView Create() => new(service, new ItemsView(new ItemService(db), listColumns: ["Icon", "Id", "Name"], detailsVisible: false), _ => BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[] {20,80,150,255},4));
        var view = Create();
        var window = new Window { Content = view, Width = 1500, Height = 950,
            Style = (System.Windows.Style)Application.Current.FindResource(typeof(Window)), Title = "Vendors UI verification" };
        window.Show();
        try
        {
            Click(view, "SearchButton"); var results = Get<DataGrid>(view, "Results");
            Pump(() => results.Items.Count == 500 && results.IsEnabled); results.SelectedIndex = 0;
            Pump(() => Get<ToggleButton>(view, "ModeToggle").IsEnabled);
            var goods = Get<DataGrid>(view, "Goods"); Assert.Equal(2, goods.Items.Count); goods.SelectedIndex = 0;
            var row = (VendorsView.RowEditor)goods.SelectedItem;
            Assert.True(row.Fields.Single(f => f.Name == "cost").IsReadOnly);
            Click(view, "ModeToggle"); row.Fields.Single(f => f.Name == "cost").Value = "987";
            Assert.True(row.Fields.Single(f => f.Name == "merchant_pack_id").IsReadOnly);
            var items = (ItemsView)Get<ContentControl>(view, "ItemContext").Content;
            Get<TextBox>(items, "SearchText").Text = "Potion"; Click(items, "SearchButton");
            var itemResults = Get<DataGrid>(items, "Results"); Pump(() => itemResults.Items.Count == 1 && itemResults.IsEnabled);
            itemResults.SelectedIndex = 0; Pump(() => Get<Button>(view, "AddButton").IsEnabled);
            Click(view, "AddButton"); Assert.Equal(3, goods.Items.Count);
            Assert.Equal("Healing Potion", ((VendorsView.RowEditor)goods.SelectedItem).Name);
            goods.SelectedIndex = 1; Click(view, "RemoveButton"); Assert.Equal(2, goods.Items.Count);
            var viewer = FindViewer(results)!; viewer.ScrollToEnd(); Pump(() => results.Items.Count >= 1000);
            viewer.ScrollToTop(); window.UpdateLayout(); viewer.ScrollToEnd(); Pump(() => results.Items.Count == 1007);
            Assert.True(Get<Button>(view, "ApplyButton").IsEnabled);
            var state = view.CaptureState(); view = Create(); view.RestoreState(state); window.Content = view;
            results = Get<DataGrid>(view, "Results"); goods = Get<DataGrid>(view, "Goods");
            Pump(() => results.Items.Count == 1007 && Get<Button>(view, "ApplyButton").IsEnabled);
            Assert.Equal(2, goods.Items.Count);
            Assert.Contains(goods.Items.Cast<VendorsView.RowEditor>(), r => r.Record.Id < 0);
            Assert.Equal("987", goods.Items.Cast<VendorsView.RowEditor>().Single(r => r.Record.Id == 10).Fields.Single(f => f.Name == "cost").Value);
            Click(view, "ApplyButton"); Pump(() => Get<ToggleButton>(view, "ModeToggle").IsEnabled && !Get<Button>(view, "ApplyButton").IsEnabled);
            Assert.Equal(987L, service.Load(1).Records.Single(r => r.Key == "merchant_goods:10").Values["cost"]);
            Assert.DoesNotContain(service.Load(1).Records, r => r.Key == "merchant_goods:11");
            Capture(view, window, "Vendors");
            Click(view, "ModeToggle"); goods.SelectedIndex = 0;
            ((VendorsView.RowEditor)goods.SelectedItem).Fields.Single(f => f.Name == "cost").Value = "888";
            state = view.CaptureState();
            using (var c = db.OpenConnection(false)) using (var cmd = c.CreateCommand())
            { cmd.CommandText = "UPDATE merchant_goods SET cost=666 WHERE id=10"; cmd.ExecuteNonQuery(); }
            view = Create(); view.RestoreState(state); window.Content = view;
            Pump(() => Get<TextBlock>(view, "Status").Text.StartsWith("The saved vendor changed"));
            Assert.False(Get<Button>(view, "ApplyButton").IsEnabled);
            Assert.True(((VendorsView.RowEditor)Get<DataGrid>(view, "Goods").Items[0]).Fields.Single(f => f.Name == "cost").IsReadOnly);
            state = view.CaptureState(); view = Create(); view.RestoreState(state); window.Content = view;
            Pump(() => Get<TextBlock>(view, "Status").Text.StartsWith("The saved vendor changed"));
            Capture(view, window, "VendorsConflict");

            CheckNewActionsAndScrolling(window, service, db, Create);

            var npcs = new EntityEditorView(new NpcsService(db)); window.Content = npcs;
            Click(npcs, "SearchButton"); var npcResults = Get<DataGrid>(npcs, "Results");
            Pump(() => npcResults.Items.Count == 207 && npcResults.IsEnabled); npcResults.SelectedIndex = 0;
            Pump(() => Get<ToggleButton>(npcs, "EditToggle").IsEnabled); Click(npcs, "EditToggle");
            var fields = Get<DataGrid>(npcs, "Fields");
            fields.Items.Cast<EntityEditorView.FieldEditor>().Single(f => f.Name == "level").Value = "42";
            Click(npcs, "ApplyButton"); Pump(() => Get<ToggleButton>(npcs, "EditToggle").IsEnabled && !Get<Button>(npcs, "ApplyButton").IsEnabled);
            Assert.Equal(42L, new NpcsService(db).Load(1).Records.Single(r => r.Table == "npcs").Values["level"]);
            Capture(npcs, window, "NPCs");
        }
        finally { window.Close(); }
    }
    private static void CheckNewActionsAndScrolling(Window window, VendorsService service, GameDatabase db, Func<VendorsView> create)
    {
        var view=create(); window.Content=view;
        Click(view,"SearchButton"); var results=Get<DataGrid>(view,"Results");
        Pump(() => results.Items.Count==500 && results.IsEnabled); results.SelectedIndex=0;
        Pump(() => Get<ToggleButton>(view,"ModeToggle").IsEnabled);
        var goods=Get<DataGrid>(view,"Goods"); goods.SelectedIndex=0;
        Assert.NotNull(((VendorsView.RowEditor)goods.SelectedItem).Icon);
        Assert.Equal("0.0666",((VendorsView.RowEditor)goods.SelectedItem).Cost);
        Assert.Equal("Gold",((VendorsView.RowEditor)goods.SelectedItem).Currency);
        Assert.Contains("[Gold]",Get<TextBlock>(view,"Title").Text);
        Assert.Contains(results.Columns,c => Equals(c.Header,"Currency"));
        Assert.DoesNotContain(goods.Columns,c => Equals(c.Header,"Currency"));
        Assert.False(Get<Expander>(view,"LinkedNpcsExpander").IsExpanded);
        window.Height=520; window.UpdateLayout();
        var outer=Get<ScrollViewer>(view,"DetailScroll"); var inner=FindViewer(goods)!;
        Assert.Equal(0,inner.ScrollableHeight); Assert.True(outer.ScrollableHeight>0);
        Wheel(inner,-120); Pump(() => outer.VerticalOffset>0);

        Click(view,"FindNpcToggle"); Assert.Equal(Visibility.Visible,Get<DockPanel>(view,"NpcSearchPanel").Visibility);
        Get<TextBox>(view,"NpcSearchText").Text="NPC 100"; Click(view,"NpcSearchButton");
        var npcs=Get<DataGrid>(view,"NpcResults"); Pump(() => npcs.Items.Count==1 && npcs.IsEnabled); npcs.SelectedIndex=0;
        Click(view,"ModeToggle"); Click(view,"AddNpcButton");
        Assert.Equal(3,Get<DataGrid>(view,"LinkedNpcs").Items.Count);
        Assert.True(Get<Expander>(view,"LinkedNpcsExpander").IsExpanded);
        Get<Expander>(view,"InventoryExpander").IsExpanded=false;
        var state=view.CaptureState(); view=create(); view.RestoreState(state); window.Content=view;
        Pump(() => Get<Button>(view,"ApplyButton").IsEnabled && Get<DataGrid>(view,"LinkedNpcs").Items.Count==3);
        Assert.False(Get<Expander>(view,"InventoryExpander").IsExpanded);
        Assert.True(Get<ToggleButton>(view,"FindNpcToggle").IsChecked);
        Assert.Equal(100,((MistCore.Db.Game.Editing.EntitySearchRow)Get<DataGrid>(view,"NpcResults").SelectedItem).Id);
        Click(view,"ApplyButton"); Pump(() => Get<ToggleButton>(view,"ModeToggle").IsEnabled && !Get<Button>(view,"ApplyButton").IsEnabled);
        Assert.Contains(service.Load(1).Records,r => r.Table=="merchants" && Convert.ToInt64(r.Values["npc_id"])==100);
        Click(view,"ClonePackButton"); Pump(() => Get<Button>(view,"ApplyButton").IsEnabled && Get<TextBlock>(view,"Title").Text.StartsWith("New pack"));
        Assert.Empty(Get<DataGrid>(view,"LinkedNpcs").Items.Cast<object>());
        state=view.CaptureState(); view=create(); view.RestoreState(state); window.Content=view;
        Pump(() => Get<Button>(view,"ApplyButton").IsEnabled && Get<TextBlock>(view,"Title").Text.StartsWith("New pack"));
        Click(view,"ApplyButton"); Pump(() => Get<ToggleButton>(view,"ModeToggle").IsEnabled && !Get<Button>(view,"ApplyButton").IsEnabled);
        Assert.Equal(1008,service.Search("").Total);
        Click(view,"NewPackButton"); Pump(() => Get<Button>(view,"ApplyButton").IsEnabled);
        Click(view,"AddNpcButton"); Click(view,"ApplyButton");
        Pump(() => Get<ToggleButton>(view,"ModeToggle").IsEnabled && !Get<Button>(view,"ApplyButton").IsEnabled);
        Assert.Equal(1009,service.Search("").Total);

        using(var c=db.OpenConnection(false)) using(var cmd=c.CreateCommand())
        {
            cmd.CommandText="""
                INSERT INTO merchants(id,npc_id,merchant_pack_id) SELECT 1000+id,id,1 FROM npcs WHERE id BETWEEN 100 AND 199;
                WITH RECURSIVE n(id) AS (SELECT 2000 UNION ALL SELECT id+1 FROM n WHERE id<2079)
                    INSERT INTO merchant_goods(id,merchant_pack_id,item_id) SELECT id,1,2 FROM n;
                """;
            cmd.ExecuteNonQuery();
        }
        view=create(); window.Content=view; Click(view,"SearchButton"); results=Get<DataGrid>(view,"Results");
        Pump(() => results.Items.Count==500 && results.IsEnabled); results.SelectedIndex=0;
        Pump(() => Get<ToggleButton>(view,"ModeToggle").IsEnabled);
        goods=Get<DataGrid>(view,"Goods"); goods.SelectedIndex=0;
        Get<Expander>(view,"LinkedNpcsExpander").IsExpanded=true; window.UpdateLayout();
        Assert.Equal(102,Get<DataGrid>(view,"LinkedNpcs").Items.Count);
        outer=Get<ScrollViewer>(view,"DetailScroll"); inner=FindViewer(goods)!;
        Assert.Equal(0,inner.ScrollableHeight);
        Assert.True(goods.ActualHeight>3000);
        outer.ScrollToTop(); window.UpdateLayout(); Wheel(inner,-120); Pump(() => outer.VerticalOffset>0);
        outer.ScrollToEnd(); window.UpdateLayout();
        var before=outer.VerticalOffset; Wheel(inner,120); Pump(() => outer.VerticalOffset<before);
        var inventory=Get<Expander>(view,"InventoryExpander"); var expandedHeight=outer.ExtentHeight;
        inventory.IsExpanded=false; window.UpdateLayout(); Assert.True(outer.ExtentHeight<expandedHeight-3000);
        Assert.NotNull(goods.SelectedItem);
        var npcViewer=FindViewer(Get<DataGrid>(view,"LinkedNpcs"))!;
        Assert.True(npcViewer.ScrollableHeight>0);
        outer.ScrollToTop(); npcViewer.ScrollToEnd(); window.UpdateLayout();
        Wheel(npcViewer,-120); Pump(() => outer.VerticalOffset>0);
        outer.ScrollToTop(); window.Height=850; window.UpdateLayout(); Capture(view,window,"VendorLongNpcList");
    }
    private static void Wheel(ScrollViewer viewer,int delta)
    {
        var preview=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta) { RoutedEvent=Mouse.PreviewMouseWheelEvent };
        viewer.RaiseEvent(preview);
        if(!preview.Handled) viewer.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta) { RoutedEvent=Mouse.MouseWheelEvent });
    }
    private static void Capture(FrameworkElement view, Window window, string name)
    {
        var folder = Environment.GetEnvironmentVariable("MIST_VENDOR_QA_DIR"); if (folder is null) return;
        window.UpdateLayout(); var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(view); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); Directory.CreateDirectory(folder);
        using var output = File.Create(Path.Combine(folder, name + ".png")); png.Save(output);
    }
    private static T Get<T>(FrameworkElement root, string name) where T : class => name == "Fields"
        ? (T)(object)((Expander)((StackPanel)root.FindName("RecordPanels")).Children[0]).Content
        : (T)root.FindName(name);
    private static void Click(FrameworkElement root, string name)
    {
        var button = Get<ButtonBase>(root, name); if (button is ToggleButton toggle) toggle.IsChecked = toggle.IsChecked != true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    private static ScrollViewer? FindViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        for (var i=0; i<VisualTreeHelper.GetChildrenCount(root); i++) if (FindViewer(VisualTreeHelper.GetChild(root,i)) is { } found) return found;
        return null;
    }
    private static void Pump(Func<bool> condition)
    {
        var frame = new DispatcherFrame(); var deadline = DateTime.UtcNow.AddSeconds(10);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (condition() || DateTime.UtcNow >= deadline) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Assert.True(condition(), "Vendor/NPC UI did not finish loading.");
    }
}

