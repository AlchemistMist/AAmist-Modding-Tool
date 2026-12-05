// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MistApp.Shell;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Doodads.Services;
using MistModules.Skills.Services;

using MistTests.Helpers;

namespace MistTests.Entities;

internal static class EntityUiChecks
{
    public static void Run(string folder)
    {
        var path = Path.Combine(folder, "entity-ui.sqlite3"); EntityServiceTests.CreateDatabase(path); BuffsServiceTests.AddBuffs(path);
        using var db = new GameDatabase(path); db.Open();
        foreach (EntityService service in new EntityService[] { new SkillsService(db), new DoodadsService(db), new MistModules.Buffs.Services.BuffsService(db) })
        {
            EntityEditorView view = service is MistModules.Buffs.Services.BuffsService buffs
                ? new BuffsView(buffs) : new EntityEditorView(service);
            var window = new Window { Content = view, Width = 1440, Height = 950,
                Style = (System.Windows.Style)Application.Current.FindResource(typeof(Window)), Title = service.Profile.Title + " UI verification" };
            window.Show();
            try
            {
                Click(view, "SearchButton");
                var results = Get<DataGrid>(view, "Results");
                Pump(() => results.Items.Count == 500 && results.IsEnabled);
                results.SelectedIndex = 0;
                Pump(() => Get<ToggleButton>(view, "EditToggle").IsEnabled);
                EntityEditorView.FieldEditor Field(string name) => Get<DataGrid>(view, "Fields").Items.Cast<EntityEditorView.FieldEditor>().Single(f => f.Name == name);
                Assert.True(Field("name").IsReadOnly);
                Assert.False(Get<ToggleButton>(view, "EditToggle").IsChecked);
                Assert.Equal("View", Get<ToggleButton>(view, "EditToggle").Content);
                Click(view, "EditToggle"); Assert.False(Field("name").IsReadOnly); Assert.True(Field("id").IsReadOnly);
                Assert.True(Get<ToggleButton>(view, "EditToggle").IsChecked);
                Assert.Equal("Edit", Get<ToggleButton>(view, "EditToggle").Content);
                Click(view, "EditToggle");
                Pump(() => Get<ToggleButton>(view, "EditToggle").IsEnabled);
                Assert.True(Field("name").IsReadOnly);
                Assert.False(Get<ToggleButton>(view, "EditToggle").IsChecked);
                Click(view, "EditToggle");
                Field("name").Value = "Changed definition";
                Assert.True(Get<Button>(view, "ApplyButton").IsEnabled);
                var viewer = FindViewer(results)!; viewer.ScrollToEnd();
                Pump(() => results.Items.Count >= 1000);
                viewer.ScrollToTop(); window.UpdateLayout(); viewer.ScrollToEnd();
                Pump(() => results.Items.Count == 1007);
                Assert.Equal("Changed definition", Field("name").Value);
                Assert.NotNull(results.SelectedItem);
                var state = view.CaptureState();
                view = new EntityEditorView(service); view.RestoreState(state); window.Content = view;
                results = Get<DataGrid>(view, "Results");
                Pump(() => Get<Button>(view, "ApplyButton").IsEnabled && results.Items.Count == 1007);
                Assert.NotNull(results.SelectedItem);
                Assert.Equal("Changed definition", Field("name").Value);
                Click(view, "ApplyButton");
                Pump(() => Get<ToggleButton>(view, "EditToggle").IsEnabled && !Get<Button>(view, "ApplyButton").IsEnabled);
                Assert.Equal("Changed definition", service.Load(1).Records[0].Values["name"]);
                Click(view, "EditToggle");
                Field("name").Value = "Stale draft";
                state = view.CaptureState();
                using (var c = CompactFixture.OpenSeedConnection(db))
                using (var cmd = c.CreateCommand())
                {
                    cmd.CommandText = $"UPDATE {service.Profile.Root} SET name='External edit' WHERE id=1"; cmd.ExecuteNonQuery();
                }
                view = new EntityEditorView(service); view.RestoreState(state); window.Content = view;
                results = Get<DataGrid>(view, "Results");
                Pump(() => Get<TextBlock>(view, "Status").Text.StartsWith("The saved definition changed"));
                Assert.Equal("Stale draft", Field("name").Value);
                Assert.False(Get<Button>(view, "ApplyButton").IsEnabled);
                Assert.False(Get<ToggleButton>(view, "EditToggle").IsEnabled);
                Assert.True(Field("name").IsReadOnly);
                // A second close/restore must retain the conflict and its original baseline.
                state = view.CaptureState();
                view = new EntityEditorView(service); view.RestoreState(state); window.Content = view;
                Pump(() => Get<TextBlock>(view, "Status").Text.StartsWith("The saved definition changed"));
                Assert.False(Get<Button>(view, "ApplyButton").IsEnabled);
                var previewFolder = Environment.GetEnvironmentVariable("MIST_ENTITY_QA_DIR");
                if (previewFolder is not null)
                {
                    window.UpdateLayout();
                    var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(view); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                    Directory.CreateDirectory(previewFolder);
                    using var output = File.Create(Path.Combine(previewFolder, service.Profile.Title + ".png")); png.Save(output);
                }
            }
            finally { window.Close(); }
        }
    }
    public static void RunQuestRows(string folder)
    {
        var path = Path.Combine(folder, "quest-rows-ui.sqlite3");
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open(); using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE quest_contexts(id INTEGER PRIMARY KEY,name TEXT,category_id INTEGER,detail_id INTEGER,level INTEGER);
                CREATE TABLE quest_components(id INTEGER PRIMARY KEY,quest_context_id INTEGER,component_kind_id INTEGER);
                CREATE TABLE quest_acts(id INTEGER PRIMARY KEY,quest_component_id INTEGER,act_detail_type TEXT,act_detail_id INTEGER,enable TEXT);
                CREATE TABLE quest_act_supply_items(id INTEGER PRIMARY KEY,item_id INTEGER,count INTEGER);
                INSERT INTO quest_contexts VALUES(1000,'The Death of a Hero',NULL,2,10);
                INSERT INTO quest_components VALUES(4916,1000,8);
                INSERT INTO quest_acts VALUES(1,4916,'QuestActSupplyItem',7207,'t'),(2,4916,'QuestActSupplyItem',7299,'t');
                INSERT INTO quest_act_supply_items VALUES(7207,23633,1),(7299,23634,2);
                """;
            cmd.ExecuteNonQuery();
        }
        using var db = new GameDatabase(path); db.Open();
        var service = new MistModules.Quests.Services.QuestsService(db);
        var view = new QuestsView(service);
        var window = new Window { Content = view, Width = 1440, Height = 950,
            Style = (System.Windows.Style)Application.Current.FindResource(typeof(Window)) };
        window.Show();
        try
        {
            var editor = (EntityEditorView)view.Content;
            Pump(() => !view.IsBusy && editor.IsEnabled);
            Click(editor, "SearchButton");
            var results = Get<DataGrid>(editor, "Results");
            Pump(() => !view.IsBusy && results.Items.Count == 1);
            results.SelectedIndex = 0;
            Pump(() => Get<ToggleButton>(editor, "EditToggle").IsEnabled);
            Assert.Equal(Visibility.Visible, Get<ToggleButton>(editor, "EditToggle").Visibility);
            var tables = Get<TreeView>(editor, "Records");
            Assert.All(tables.Items.Cast<TreeViewItem>(), table => Assert.Empty(table.Items));
            void Select(string table) => tables.Items.Cast<TreeViewItem>().Single(t => Equals(t.Tag, table)).IsSelected = true;
            Expander[] Panels() => Get<StackPanel>(editor, "RecordPanels").Children.Cast<Expander>().ToArray();
            EntityEditorView.FieldEditor Field(int index, string name) => ((DataGrid)Panels()[index].Content).Items
                .Cast<EntityEditorView.FieldEditor>().Single(f => f.Name == name);
            Select("quest_act_supply_items");
            Assert.Equal(new[] { "quest_act_supply_items.id 7207", "quest_act_supply_items.id 7299" }, Panels().Select(p => p.Header));
            Assert.All(Panels(), p => Assert.True(p.IsExpanded));
            Assert.True(Field(0, "count").IsReadOnly);
            Click(editor, "EditToggle");
            Assert.False(Field(1, "count").IsReadOnly);
            Assert.True(Field(0, "id").IsReadOnly);
            Field(0, "count").Value = "3"; Field(1, "count").Value = "4";
            Panels()[1].IsExpanded = false;
            Get<TextBox>(editor, "FieldFilter").Text = "COUNT";
            Assert.All(Panels(), p => Assert.Single(((DataGrid)p.Content).Items.Cast<object>()));
            Assert.False(Panels()[1].IsExpanded);
            // Switching tables must retain both drafts, including the collapsed row.
            Select("quest_contexts"); Select("quest_act_supply_items");
            Assert.Equal("3", Field(0, "count").Value); Assert.Equal("4", Field(1, "count").Value);
            Panels()[1].IsExpanded = false;
            var saved = view.CaptureState();
            view = new QuestsView(new MistModules.Quests.Services.QuestsService(db)); view.RestoreState(saved); window.Content = view;
            editor = (EntityEditorView)view.Content;
            Pump(() => !view.IsBusy && Get<Button>(editor, "ApplyButton").IsEnabled);
            Assert.Equal("COUNT", Get<TextBox>(editor, "FieldFilter").Text);
            Assert.Equal(2, Panels().Length); Assert.False(Panels()[1].IsExpanded);
            Assert.Equal("4", Field(1, "count").Value);
            var preview = Environment.GetEnvironmentVariable("MIST_ENTITY_QA_DIR");
            if (preview is not null)
            {
                window.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(view); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory(preview); using var output = File.Create(Path.Combine(preview, "QuestRows.png")); png.Save(output);
            }
            Click(editor, "ApplyButton");
            Pump(() => !view.IsBusy && !Get<Button>(editor, "ApplyButton").IsEnabled);
            var rows = service.Load(1000).Records.Where(r => r.Table == "quest_act_supply_items").ToArray();
            Assert.Equal(new long[] { 3, 4 }, rows.Select(r => (long)r.Values["count"]!));
            Get<TextBox>(editor, "FieldFilter").Text = "";
            Assert.All(Panels(), p => Assert.Equal(3, ((DataGrid)p.Content).Items.Count));
        }
        finally { window.Close(); }
    }
    public static void RunSkillFilters(string folder)
    {
        var path = Path.Combine(folder, "skill-filters-ui.sqlite3"); EntityServiceTests.CreateDatabase(path); BuffsServiceTests.AddBuffs(path);
        using var db = new GameDatabase(path); db.Open();
        using (var c = db.OpenConnection(false))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                ALTER TABLE skills ADD COLUMN ability_id INTEGER;
                UPDATE skills SET ability_id=1;
                UPDATE skills SET ability_id=0 WHERE id=2;
                CREATE TABLE enum_abilities(id INTEGER PRIMARY KEY,name TEXT);
                INSERT INTO enum_abilities VALUES(0,'general'),(1,'fight');
                CREATE TABLE tags(id INTEGER PRIMARY KEY,name TEXT);
                INSERT INTO tags VALUES(7,'Potion');
                CREATE TABLE tagged_skills(id INTEGER PRIMARY KEY,skill_id INTEGER,tag_id INTEGER);
                INSERT INTO tagged_skills VALUES(1,1,7);
                """;
            cmd.ExecuteNonQuery();
        }
        var service = new SkillsService(db);
        var view = new SkillsView(service);
        var window = new Window { Content = view, Width = 1440, Height = 950,
            Style = (System.Windows.Style)Application.Current.FindResource(typeof(Window)) };
        window.Show();
        try
        {
            var editor = (EntityEditorView)view.Content;
            Pump(() => editor.IsEnabled);
            ComboBox[] Combos(EntityEditorView e) => ((StackPanel)Get<ContentControl>(e, "SearchFilters").Content).Children.OfType<ComboBox>().ToArray();
            var combos = Combos(editor);
            combos[0].SelectedIndex = 2; combos[1].SelectedIndex = 1;
            Click(editor, "SearchButton");
            var results = Get<DataGrid>(editor, "Results");
            Pump(() => results.Items.Count == 1 && !view.IsBusy);
            Assert.Equal(1, ((EntityEditorView.SearchResult)results.Items[0]).Id);
            combos[0].SelectedIndex = 1;
            var saved = view.CaptureState();
            var restoredService = new SkillsService(db);
            var restored = new SkillsView(restoredService); restored.RestoreState(saved); window.Content = restored;
            var restoredEditor = (EntityEditorView)restored.Content;
            var restoredResults = Get<DataGrid>(restoredEditor, "Results");
            Pump(() => restoredResults.Items.Count == 1 && !restored.IsBusy);
            Assert.Equal(new SkillSearchFilter(1, 7), restoredService.Filter);
            Assert.Equal(0, ((SkillFilterOption)Combos(restoredEditor)[0].SelectedItem).Id);
            Assert.Equal(1, ((EntityEditorView.SearchResult)restoredResults.Items[0]).Id);
            Click(restoredEditor, "SearchButton");
            Pump(() => restoredResults.Items.Count == 0 && !restored.IsBusy);
            Assert.Equal(new SkillSearchFilter(0, 7), restoredService.Filter);
            Assert.Equal(new SkillSearchFilter(1, 7), service.Filter);
        }
        finally { window.Close(); }
    }
    private static T Get<T>(FrameworkElement root, string name) where T : class => name == "Fields"
        ? (T)(object)((Expander)((StackPanel)root.FindName("RecordPanels")).Children[0]).Content
        : (T)root.FindName(name);
    private static void Click(FrameworkElement root, string name)
    {
        var button = Get<ButtonBase>(root, name);
        if (button is ToggleButton toggle) toggle.IsChecked = toggle.IsChecked != true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    private static ScrollViewer? FindViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) if (FindViewer(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        return null;
    }
    private static void Pump(Func<bool> condition)
    {
        var frame = new DispatcherFrame(); var deadline = DateTime.UtcNow.AddSeconds(10);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (condition() || DateTime.UtcNow >= deadline) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Assert.True(condition(), "Definition editor did not finish loading.");
    }
}

