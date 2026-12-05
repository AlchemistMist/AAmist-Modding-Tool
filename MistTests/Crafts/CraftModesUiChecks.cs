// Author: AAmistAI
using System.Windows;
using MistUi;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AvalonDock.Layout;
using MistApp;
using MistApp.Shell;
using MistCore;
using MistCore.Db.Game;
using MistCore.Tools;
using MistModules.Contracts;
using MistModules.Crafts;
using MistModules.Crafts.Layout;
using MistModules.Crafts.Services;
using MistModules.Doodads.Services;
using MistModules.Skills.Services;

namespace MistTests.Crafts;

internal static class CraftModesUiChecks
{
    public static void Run(string folder)
    {
        var path = Path.Combine(folder, "craft-modes-ui.sqlite3"); WorkbenchTests.CreateDatabase(path);
        using var db = new GameDatabase(path); db.Open();
        var crafts = new CraftService(db, new MistModules.Items.Services.ItemService(db)); var skills = new SkillsService(db); var doodads = new DoodadsService(db);
        CraftsView Browse() => new(crafts, new ItemContext());
        CraftingSkillsView SkillMode() => new(new CraftingSkillsService(db, skills.Profile), crafts);
        WorkbenchesView BenchMode() => new(new WorkbenchService(db, doodads.Profile), new CraftPackService(db));
        var browse = Browse(); var window = new Window { Content = browse, Width = 1500, Height = 1000,
            Style = (System.Windows.Style)Application.Current.FindResource(typeof(Window)) };
        window.Show();
        try
        {
            LoadBrowse(browse);
            Assert.Equal(5, browse.SkillFields.Count);
            Assert.True(browse.SkillFields.Single(f => f.Name == "id").IsReadOnly);
            Assert.Equal("Build furniture", browse.SkillFields.Single(f => f.DisplayName == "Name").Value);
            Assert.Contains("Proficiency: Carpentry (ID: 7)", browse.OverviewProficiency);
            Assert.Contains("Required: 0", browse.OverviewProficiency);
            Assert.Contains("Labor: 5", browse.OverviewCosts);
            Assert.Contains("Skill ID: 1", browse.OverviewCosts);
            Assert.Contains("Carpentry Workbench (doodad_almighty ID: 1)", browse.OverviewWorkbenches);
            Assert.Contains("Pack bench (doodad_almighty ID: 2)", browse.OverviewWorkbenches);
            Click(browse, "ModeToggle");
            browse.SkillFields.Single(f => f.Name == "consume_lp").Value = "27";
            Assert.Contains("Labor: 27", browse.OverviewCosts);
            browse.SkillFields.Single(f => f.DisplayName == "Description").Value = "Edited in craft browse";
            Click(browse, "ApplyButton"); Assert.False(browse.HasChanges);
            Assert.Equal(27L, crafts.Load(30).Records.Single(r => r.Table == "skills").Values["consume_lp"]);
            Snapshot(browse, "CraftBrowse");

            window.Width = 1200; window.Height = 800;
            var skillMode = SkillMode(); window.Content = skillMode;
            Pump(() => !skillMode.IsBusy && Get<ContentControl>(skillMode, "EditorHost").IsEnabled);
            Get<ComboBox>(skillMode.Filters, "ActabilityFilter").SelectedItem = ((IEnumerable<CraftingActability>)Get<ComboBox>(skillMode.Filters, "ActabilityFilter").ItemsSource).Single(a => a.Id == 7);
            var editor = (EntityEditorView)Get<ContentControl>(skillMode, "EditorHost").Content;
            Get<TextBox>(editor, "SearchText").Text = "furniture"; Click(editor, "SearchButton");
            Pump(() => !skillMode.IsBusy && Get<DataGrid>(editor, "Results").Items.Count == 1);
            Get<DataGrid>(editor, "Results").SelectedIndex = 0;
            Pump(() => !skillMode.IsBusy && Get<DataGrid>(skillMode, "Crafts").Items.Count == 2);
            var fields = Get<DataGrid>(editor, "Fields");
            Assert.True(fields.Columns[1].ActualWidth >= 120);
            Assert.True(fields.Items.Cast<EntityEditorView.FieldEditor>().Single(f => f.Name == "id").IsReadOnly);
            Click(editor, "EditToggle");
            fields.Items.Cast<EntityEditorView.FieldEditor>().Single(f => f.Name == "cooldown_time").Value = "5000";
            Click(editor, "ApplyButton"); Pump(() => !skillMode.IsBusy && !Get<Button>(editor, "ApplyButton").IsEnabled);
            Assert.Equal(5000L, skills.Load(1).Records.Single(r => r.Table == "skills").Values["cooldown_time"]);
            window.UpdateLayout();
            var searchText = Get<TextBox>(editor, "SearchText");
            Assert.True(skillMode.Filters.TransformToAncestor(editor).Transform(new Point()).Y
                >= searchText.TransformToAncestor(editor).Transform(new Point()).Y + searchText.ActualHeight);
            var skillResults = Get<DataGrid>(editor, "Results");
            var craftList = Get<DataGrid>(skillMode, "Crafts");
            Assert.True(craftList.TransformToAncestor(skillMode).Transform(new Point()).X > editor.ActualWidth);
            Assert.True(skillResults.ActualHeight > 150);
            Snapshot(skillMode, "CraftingSkills");
            var editorHeight = editor.ActualHeight;
            Click(skillMode, "DetailsToggle"); Pump(() => !skillMode.IsBusy && Get<ItemsControl>(skillMode, "CraftRecords").Items.Count > 0);
            window.UpdateLayout(); Assert.Equal(editorHeight, editor.ActualHeight);
            Assert.Equal(Visibility.Visible, Get<Border>(skillMode, "DetailsPanel").Visibility);
            Snapshot(skillMode, "CraftingSkillsDetails");
            Click(skillMode, "DetailsToggle"); Assert.Equal(Visibility.Collapsed, Get<Border>(skillMode, "DetailsPanel").Visibility);

            var benches = BenchMode(); window.Content = benches;
            var benchEditor = (EntityEditorView)Get<ContentControl>(benches, "EditorHost").Content;
            Get<TextBox>(benchEditor, "SearchText").Text = "Pack bench"; Click(benchEditor, "SearchButton");
            Pump(() => !benches.IsBusy && Get<DataGrid>(benchEditor, "Results").Items.Count == 1);
            Get<DataGrid>(benchEditor, "Results").SelectedIndex = 0;
            Pump(() => !benches.IsBusy && Get<DataGrid>(benches, "Packs").Items.Count == 1 && Get<DataGrid>(benches, "Crafts").Items.Count == 3);
            Assert.Equal(70, ((CraftPackRow)Get<DataGrid>(benches, "Packs").SelectedItem).Id);
            Assert.All(Get<DataGrid>(benches, "Crafts").Items.Cast<CraftPackMember>(), row => Assert.Equal(70, row.PackId));
            var benchFields = Get<DataGrid>(benchEditor, "Fields"); Click(benchEditor, "EditToggle");
            benchFields.Items.Cast<EntityEditorView.FieldEditor>().Single(f => f.Name == "model").Value = "updated-bench.cgf";
            Click(benchEditor, "ApplyButton"); Pump(() => !benches.IsBusy && !Get<Button>(benchEditor, "ApplyButton").IsEnabled);
            Assert.Equal("updated-bench.cgf", doodads.Load(2).Records.Single(r => r.Table == "doodad_almighties").Values["model"]);
            Get<DataGrid>(benches, "Crafts").SelectedIndex = 0; Pump(() => !benches.IsBusy);
            Assert.True(Get<Button>(benches, "FindBenchesButton").IsEnabled);
            Snapshot(benches, "Workbenches");
            Click(benches, "FindBenchesButton"); Pump(() => !benches.IsBusy);
            Assert.Contains("craft pack #70", Get<TextBlock>(benches, "WorkbenchScope").Text);
        }
        finally { window.Close(); }

        var modules = new ModuleRegistry(); modules.Register(new CraftsModule());
        var registry = new DataWindowContentRegistry(); registry.Register("crafts", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory { ViewFactory = Browse },
            ["Crafting skills"] = new DataWindowModeFactory { ViewFactory = SkillMode },
            ["Workbenches"] = new DataWindowModeFactory { ViewFactory = BenchMode }
        }));
        var shell = new MainWindow(new ToolCatalog(), db, new Router(), modules, registry, Path.Combine(folder, "craft-modes-session.json"));
        shell.Show();
        try
        {
            shell.OpenOrFocusInstance("crafts");
            LayoutDocument Document() => ((AvalonDock.DockingManager)shell.FindName("DockManager")).Layout.Descendents()
                .OfType<LayoutDocument>().Single(d => d.Content is ModuleModeHost);
            var host = (ModuleModeHost)Document().Content;
            browse = (CraftsView)host.ActiveContent; LoadBrowse(browse); Click(browse, "ModeToggle");
            browse.SkillFields.Single(f => f.Name == "consume_lp").Value = "60";
            Mode(host, "Workbenches"); Pump(() => !host.IsBusy);
            Click(shell, "ReloadDbButton");
            host = (ModuleModeHost)Document().Content;
            Mode(host, "Browse"); browse = (CraftsView)host.ActiveContent;
            Pump(() => !host.IsBusy && browse.SkillFields.Any(f => f.Name == "consume_lp" && f.Value == "60"));
            Assert.True(Get<Button>(browse, "ApplyButton").IsEnabled);
            // Reloading a database changed outside the draft preserves it and blocks stale saves.
            using (var c = db.OpenConnection(false))
            using (var cmd = c.CreateCommand()) { cmd.CommandText = "UPDATE skills SET consume_lp=99 WHERE id=1"; cmd.ExecuteNonQuery(); }
            Click(shell, "ReloadDbButton"); host = (ModuleModeHost)Document().Content; browse = (CraftsView)host.ActiveContent;
            Pump(() => !host.IsBusy && browse.SkillFields.Any(f => f.Name == "consume_lp" && f.Value == "60"));
            Assert.False(Get<Button>(browse, "ApplyButton").IsEnabled);
            Click(browse, "DiscardButton"); Assert.Equal("99", browse.SkillFields.Single(f => f.Name == "consume_lp").Value);
            Snapshot(shell, "ReloadDb");
        }
        finally { shell.Close(); }
    }
    private static void LoadBrowse(CraftsView view)
    {
        Pump(() => Get<Button>(view, "SearchButton").IsEnabled);
        Get<TextBox>(view, "SearchText").Text = "10"; Click(view, "SearchButton");
        Pump(() => !view.IsBusy && Get<DataGrid>(view, "Results").Items.Count > 0);
        Get<DataGrid>(view, "Results").SelectedItem = Get<DataGrid>(view, "Results").Items.Cast<VirtualSearchResults<CraftsView.SearchRow>.Slot>().Single(r => r.Row?.Id == 10);
        Pump(() => !view.IsBusy && Get<ToggleButton>(view, "ModeToggle").IsEnabled);
    }
    private static void Mode(ModuleModeHost host, string mode)
    {
        Pump(() => host.IsLoaded && Visuals<Button>(host).Any(b => Equals(b.Content, mode)));
        Visuals<Button>(host).Single(b => Equals(b.Content, mode)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static T Get<T>(FrameworkElement root, string name) where T : class => name == "Fields"
        ? (T)(object)((Expander)((StackPanel)root.FindName("RecordPanels")).Children[0]).Content
        : (T)root.FindName(name);
    private static void Click(FrameworkElement root, string name)
    {
        var b = Get<ButtonBase>(root, name); if (b is ToggleButton toggle) toggle.IsChecked = toggle.IsChecked != true;
        b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T item) yield return item;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    private static void Pump(Func<bool> done)
    {
        var frame = new DispatcherFrame(); var deadline = DateTime.UtcNow.AddSeconds(10);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (done() || DateTime.UtcNow >= deadline) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Assert.True(done(), "Craft mode did not finish loading.");
    }
    private static void Snapshot(FrameworkElement view, string name)
    {
        var dir = Environment.GetEnvironmentVariable("MIST_CRAFT_MODES_QA_DIR"); if (dir is null) return;
        view.UpdateLayout(); var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(dir); using var output = File.Create(Path.Combine(dir, name + ".png")); png.Save(output);
    }
    private sealed class ItemContext : UserControl, IItemContextContent
    {
        public long? SelectedItemId => null;
        public bool DetailsVisible => false;
        public event Action<long?>? SelectedItemChanged { add { } remove { } }
        public event Action<bool>? DetailsVisibilityChanged { add { } remove { } }
        public string CaptureState() => "{}";
        public void RestoreState(string state) { }
        public bool CanClose() => true;
    }
}
