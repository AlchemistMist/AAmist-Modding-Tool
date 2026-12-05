// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistApp.Shell;
using MistCore.Data.Imaging;
using MistCore.Db.App;
using MistCore.Db.Game;
using MistModules.Npcs.Services;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

using MistTests.Helpers;

namespace MistTests;

public sealed class SummonCatalogueTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "mist-summons-" + Guid.NewGuid());

    [Fact]
    public void GroupsSummonItemsByModelAndIncludesMatesWithoutItems()
    {
        using var db = OpenFixture();
        var models = new SummonCatalogue(db).ReadModels();
        Assert.Equal(3, models.Count);
        var horse = Assert.Single(models, m => m.Id == 100);
        Assert.Equal(SummonKind.Mount, horse.Kinds);
        Assert.Equal("Brown Horse", horse.Name);
        Assert.Equal("horse.cdf", horse.Path);
        Assert.Equal(["horse"], horse.Families);
        Assert.Equal([21L, 22L], horse.Items.Select(i => i.Id));
        Assert.Contains("Wild Horse", horse.NpcNames);
        var pet = Assert.Single(models, m => m.Kinds == SummonKind.BattlePet);
        Assert.Empty(pet.Items);
        Assert.Single(models, m => m.Kinds == SummonKind.Npc);
    }

    [Fact]
    public void ArmourFollowsAllModelAliasesButNotOtherModelsMeshVariants()
    {
        using var db = OpenFixture();
        var catalogue = new SummonCatalogue(db);
        var pieces = catalogue.ReadArmour(100);
        Assert.Equal(2, pieces.Count);
        var helmet = Assert.Single(pieces, p => p.AssetId == 50);
        Assert.Equal("helm.dds", helmet.Icon);
        Assert.Equal("head", helmet.SlotName);
        Assert.Equal(["Helmet", "Helmet upgrade"], helmet.Items.Select(i => i.Name));
        Assert.Equal(["extra.chr", "horse-helm.chr"], helmet.Paths);
        Assert.Equal(["default-saddle.cdf"], Assert.Single(pieces, p => p.AssetId == 54).Paths);
        Assert.Empty(catalogue.ReadArmour(200));
    }

    [Fact]
    public void GroupAndNotesPersistInAppDbByModelAndCanBeCleared()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "app.sqlite3");
        using (var app = new AppDatabase(path))
        {
            app.Open();
            app.WriteSummonModelAnnotation(100, new("Stable", "Brown horse\nTwo summon items"));
            app.WriteSummonModelAnnotation(200, new("", "Unsorted"));
        }
        using (var app = new AppDatabase(path))
        {
            app.Open();
            var saved = app.ReadSummonModelAnnotations();
            Assert.Equal(new("Stable", "Brown horse\nTwo summon items"), saved[100]);
            Assert.Equal(new("", "Unsorted"), saved[200]);
            app.WriteSummonModelAnnotation(100, SummonModelAnnotation.Empty);
            Assert.False(app.ReadSummonModelAnnotations().ContainsKey(100));
            Assert.True(app.ReadSummonModelAnnotations().ContainsKey(200));
        }
    }

    [Fact]
    public void BrowseLoadsMoreOnScrollAndBareClearsEquippedIcons()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try
            {
                using var db = OpenFixture();
                using (var conn = CompactFixture.OpenSeedConnection(db))
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = """
                        WITH RECURSIVE ids(id) AS (VALUES(1000) UNION ALL SELECT id+1 FROM ids WHERE id<1504)
                        INSERT INTO models SELECT id, 'Model ' || id, 30, 'ActorModel' FROM ids;
                        INSERT INTO npcs SELECT id,id,'Extra ' || id,0,0 FROM models WHERE id>=1000;
                        """;
                    cmd.ExecuteNonQuery();
                }
                using var app = new AppDatabase(Path.Combine(root, "app.sqlite3"));
                app.Open();
                var view = new SummonsView(new(db), app, new IconLoader());
                var window = new Window { Width = 1080, Height = 720, Left = -5000, Top = -5000, ShowActivated = false,
                    ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Content = view };
                try
                {
                    window.Show();
                    var list = Find<DataGrid>(view).Single();
                    PumpUntil(() => list.Items.Count == 1);
                    var type = Find<ComboBox>(view).First();
                    Assert.Equal("Montures", type.SelectedItem?.ToString());
                    type.SelectedValue = "NPCs";
                    Assert.Equal("PNJ", type.SelectedItem?.ToString());
                    Assert.Equal(500, list.Items.Count);
                    list.ScrollIntoView(list.Items[499]);
                    PumpUntil(() => list.Items.Count == 506);
                    var header = FindVisual<DataGridColumnHeader>(list).Single(h => Equals(h.Content, "Identifiant du modèle"));
                    var clickHeader = typeof(DataGridColumnHeader).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    clickHeader.Invoke(header, null);
                    PumpUntil(() => header.Column.SortDirection == System.ComponentModel.ListSortDirection.Ascending);
                    clickHeader.Invoke(header, null);
                    PumpUntil(() => header.Column.SortDirection == System.ComponentModel.ListSortDirection.Descending);
                    list.SelectedIndex = 0;
                    using (var state = JsonDocument.Parse(view.CaptureState()))
                    {
                        Assert.Equal(1504, state.RootElement.GetProperty("ModelId").GetInt32());
                        Assert.Equal("NPCs", state.RootElement.GetProperty("Type").GetString());
                    }
                    type.SelectedValue = "Mounts";
                    list.SelectedIndex = 0;
                    PumpUntil(() => Find<ToggleButton>(view).Any(button => Equals(button.Content, "#50")));
                    var helm = Find<ToggleButton>(view).Single(button => Equals(button.Content, "#50"));
                    Assert.Contains("Helmet upgrade", Assert.IsType<string>(helm.ToolTip));
                    helm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Assert.True(helm.IsChecked);
                    var bare = Find<Button>(view).Single(button => Equals(button.Content, "Afficher le modèle sans armure"));
                    bare.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Assert.False(helm.IsChecked);
                    var text = Find<TextBox>(view).ToArray();
                    text.Single(input => input.AcceptsReturn).Text = "Useful model";
                    Assert.True(view.CanClose());
                    Assert.Equal("Useful model", app.ReadSummonModelAnnotations()[100].Notes);
                }
                finally { window.Close(); }
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "Summons view did not finish.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static IEnumerable<T> Find<T>(DependencyObject root)
    {
        if (root is T match) yield return match;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var item in Find<T>(child)) yield return item;
    }

    private static IEnumerable<T> FindVisual<T>(DependencyObject root)
    {
        if (root is T match) yield return match;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in FindVisual<T>(VisualTreeHelper.GetChild(root, index))) yield return child;
    }

    private static void PumpUntil(Func<bool> done)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
        Assert.True(done(), "The Summons view did not reach the expected state.");
    }

    private GameDatabase OpenFixture()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "game.sqlite3");
        using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE localized_texts(tbl_name, tbl_column_name, idx INTEGER, en_us);
                INSERT INTO localized_texts VALUES ('items','name',21,'Brown Horse'),('npcs','name',2,'Wild Horse');
                CREATE TABLE npcs(id INTEGER, model_id INTEGER, name, mate_equip_slot_pack_id INTEGER, mate_kind_id INTEGER);
                INSERT INTO npcs VALUES (1,100,'Horse',1,1),(2,100,'Horse variant',1,1),(3,200,'Wolf',2,2),(4,300,'Merchant',0,0);
                CREATE TABLE models(id INTEGER, name, sub_id INTEGER, sub_type);
                INSERT INTO models VALUES (100,'Horse model',10,'ActorModel'),(200,'Wolf model',20,'ActorModel'),(300,'Shop Model',30,'ActorModel');
                CREATE TABLE actor_models(id INTEGER, model_file);
                INSERT INTO actor_models VALUES (10,'horse.cdf'),(20,'wolf.chr'),(30,'merchant.cdf');
                CREATE TABLE vehicle_models(id INTEGER, normal);
                CREATE TABLE ship_models(id INTEGER, normal);
                CREATE TABLE mate_equip_slot_packs(id INTEGER, mate_type_id INTEGER);
                INSERT INTO mate_equip_slot_packs VALUES (1,1),(2,2);
                CREATE TABLE enum_mate_kinds(id INTEGER, name);
                INSERT INTO enum_mate_kinds VALUES (1,'horse'),(2,'wolf');
                CREATE TABLE item_summon_mates(npc_id INTEGER, item_id INTEGER);
                INSERT INTO item_summon_mates VALUES (1,21),(2,21),(2,22),(999,23);
                CREATE TABLE items(id INTEGER, name, icon_id INTEGER);
                INSERT INTO items VALUES (21,'Untranslated',NULL),(22,'Horse rental',NULL),(30,'Helmet',1),(31,'Saddle',NULL),(32,'Other helmet',NULL),(33,'Helmet upgrade',2);
                CREATE TABLE icons(id INTEGER, filename);
                INSERT INTO icons VALUES (1,'helm.dds');
                CREATE TABLE mate_equip_pack_groups(npc_id INTEGER, mate_equip_pack_id INTEGER);
                INSERT INTO mate_equip_pack_groups VALUES (1,10),(2,20);
                CREATE TABLE mate_equip_pack_items(mate_equip_pack_id INTEGER, item_id INTEGER);
                INSERT INTO mate_equip_pack_items VALUES (10,30),(20,30),(20,31),(20,32),(20,33);
                CREATE TABLE mate_equip_packs(id INTEGER, name);
                INSERT INTO mate_equip_packs VALUES (10,'First pack'),(20,'Second pack');
                CREATE TABLE item_armors(item_id INTEGER, slot_type_id INTEGER, asset_id INTEGER);
                INSERT INTO item_armors VALUES (30,1,10),(31,4,11),(32,1,12),(33,1,13);
                CREATE TABLE enum_equip_slot_types(id INTEGER, name);
                INSERT INTO enum_equip_slot_types VALUES (1,'head'),(4,'waist');
                CREATE TABLE item_armor_assets(armor_asset_id INTEGER, asset_id INTEGER);
                INSERT INTO item_armor_assets VALUES (10,50),(10,51),(10,52),(12,52),(13,50);
                CREATE TABLE armor_assets(id INTEGER, default_asset_id INTEGER);
                INSERT INTO armor_assets VALUES (10,0),(11,54),(12,0);
                CREATE TABLE item_assets(id INTEGER, model_id INTEGER, path, more_asset_id INTEGER);
                INSERT INTO item_assets VALUES (50,100,'horse-helm.chr',53),(51,0,'generic.chr',0),
                    (52,200,'wolf-helm.chr',0),(53,0,'extra.chr',50),(54,0,'default-saddle.cdf',0);
                """;
            cmd.ExecuteNonQuery();
        }
        var db = new GameDatabase(path);
        db.Open();
        return db;
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
}
