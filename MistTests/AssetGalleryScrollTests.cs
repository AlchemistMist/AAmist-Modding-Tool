// Author: AAmistAI
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using MistApp.Shell;
using MistCore.Data.Assets;
using MistCore.Data.Imaging;
using MistCore.Db.Game;
using MistModules.Items.Layout;
using MistModules.Npcs.Services;

namespace MistTests;

public sealed class AssetGalleryScrollTests
{
    private const int MatchCount = 1200;

    [Fact]
    public void AssetRelations_ReachesLastMatchWithoutRealizingEarlierRows() => OnSta(root =>
    {
        var csv = Path.Combine(root, "relations.csv");
        File.WriteAllLines(csv, new[] { "cdf,chr,race,gender,asset" }.Concat(Enumerable.Range(1, MatchCount)
            .Select(i => $"nu_m_asset{i:D4}.cdf,shared.chr,nu,male,asset{i:D4}")));
        var window = new AssetRelationsWindow(new AssetRelations(csv));
        Show(window, () =>
        {
            window.SetItem(null, ["nu_m_asset0001.cdf"], "");
            var list = (ListBox)window.FindName("RowsList");
            AssertOneJump(list, item => Assert.Equal("asset1200", Assert.IsType<AssetRelationsWindow.RelationRow>(item).Label));
        });
    });

    [Fact]
    public void NpcOutfitGallery_ReachesLastPackWithoutRealizingEarlierCards() => OnSta(root =>
    {
        var path = Path.Combine(root, "game.sqlite3");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE equip_pack_cloths(id INTEGER PRIMARY KEY, name TEXT, shirt_id INTEGER);
                WITH RECURSIVE ids(id) AS (VALUES(1) UNION ALL SELECT id+1 FROM ids WHERE id<$count)
                INSERT INTO equip_pack_cloths SELECT id, 'Pack ' || id, 0 FROM ids;
                CREATE TABLE npcs(id INTEGER, name TEXT, char_race_id INTEGER, model_id INTEGER, equip_weapons_id INTEGER, equip_cloths_id INTEGER);
                CREATE TABLE models(id INTEGER, name TEXT, sub_id INTEGER, sub_type TEXT);
                CREATE TABLE actor_models(id INTEGER, model_file TEXT);
                CREATE TABLE npc_spawner_npcs(npc_spawner_id INTEGER, member_id INTEGER, member_type TEXT);
                CREATE TABLE npc_group_members(npc_group_id INTEGER, npc_id INTEGER);
                CREATE TABLE zones(id INTEGER, zone_key INTEGER, name TEXT, display_text TEXT);
                """;
            command.Parameters.AddWithValue("$count", MatchCount);
            command.ExecuteNonQuery();
        }
        using var database = new GameDatabase(path);
        database.Open();
        var view = new NpcOutfitView(database, new NpcSpawnersService(database, root), new IconLoader(root));
        Show(new Window { Content = view, Width = 1100, Height = 760 }, () =>
        {
            var list = Find<ListBox>(view, l => l.Name == "OutfitGallery")!;
            AssertOneJump(list, item => Assert.Equal(MatchCount, Assert.IsType<OutfitPackSummary>(item).Id));
        });
    });

    internal static void AssertOneJump(ListBox list, Action<object> assertLast, int matchCount = MatchCount)
    {
        PumpUntil(() => list.Items.Count == matchCount);
        var scroll = Find<ScrollViewer>(list)!;
        PumpUntil(() => scroll.ExtentHeight == matchCount);
        Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(matchCount - 1));
        scroll.ScrollToEnd();
        PumpUntil(() => list.ItemContainerGenerator.ContainerFromIndex(matchCount - 1) is not null);
        Assert.Equal(matchCount, scroll.ExtentHeight);
        Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);
        Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(matchCount / 2));
        assertLast(list.Items[matchCount - 1]);
    }

    internal static void Show(Window window, Action check)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -5000;
        window.Top = -5000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        try { check(); }
        finally { window.Close(); }
    }

    internal static T? Find<T>(DependencyObject root, Predicate<T>? match = null) where T : DependencyObject
    {
        if (root is T candidate && (match is null || match(candidate))) return candidate;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Find(VisualTreeHelper.GetChild(root, i), match) is { } child) return child;
        return null;
    }

    internal static void PumpUntil(Func<bool> condition)
    {
        var frame = new DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (condition() || DateTime.UtcNow >= deadline) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Assert.True(condition(), "The virtualized list did not reach the expected scroll state.");
    }

    internal static void OnSta(Action<string> test)
    {
        var root = Directory.CreateTempSubdirectory("MistGallery");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try { test(root.FullName); }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "Gallery scroll check did not finish.");
        root.Delete(true);
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
