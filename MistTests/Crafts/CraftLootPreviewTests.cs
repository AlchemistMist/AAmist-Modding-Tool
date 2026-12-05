// Author: AAmistAI
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MistCore.Db.Game;
using MistModules.Crafts.Layout;
using MistModules.Crafts.Services;
using MistModules.Items.Layout;
using MistModules.Items.Services;
using MistModules.Loot.Services;
using MistTests.Helpers;

namespace MistTests.Crafts;

[Collection(WpfApplicationTests.Name)]
public sealed class CraftLootPreviewTests
{
    [Fact]
    public void PreviewKeepsDirectProductsAndShowsOnlyTheLinkedPackContents()
    {
        var folder = Directory.CreateTempSubdirectory("MistCraftLoot_");
        try
        {
            var path = Path.Combine(folder.FullName, "craft.sqlite3");
            CraftServiceTests.CreateDatabase(path);
            using var database = new GameDatabase(path);
            database.Open();
            using (var connection = CompactFixture.OpenSeedConnection(database))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    ALTER TABLE crafts ADD COLUMN products_pack_id INTEGER;
                    UPDATE crafts SET products_pack_id=91 WHERE id=10;
                    CREATE TABLE loot_packs(id INTEGER PRIMARY KEY, name TEXT);
                    CREATE TABLE loots(id INTEGER PRIMARY KEY, loot_pack_id INTEGER, item_id INTEGER, min_amount INTEGER, max_amount INTEGER,
                        "group" INTEGER, drop_rate INTEGER, grade_id INTEGER);
                    CREATE TABLE loot_groups(id INTEGER PRIMARY KEY, pack_id INTEGER, group_no INTEGER, drop_rate INTEGER, item_grade_distribution_id INTEGER);
                    CREATE TABLE loot_actability_groups(id INTEGER PRIMARY KEY, loot_pack_id INTEGER, loot_group_id INTEGER, min_dice INTEGER, max_dice INTEGER);
                    INSERT INTO loot_packs VALUES(91,'Bonus materials'),(92,'Other pack'),(93,'Empty pack');
                    INSERT INTO loots VALUES(1,91,2,2,5,1,3,4),(2,91,1,1,1,1,1,0),(3,92,1,9,9,1,1,0);
                    INSERT INTO loot_groups VALUES(1,91,1,5000000,12),(2,92,1,10000000,0);
                    INSERT INTO loot_actability_groups VALUES(1,92,1,10,20);
                    """;
                command.ExecuteNonQuery();
            }

            var items = new ItemService(database);
            var service = new CraftService(database, items) { LootPacks = new LootService(database, items) };
            var detail = service.Load(10);
            WpfTestHost.Run(() =>
            {
                var view = new CraftsView(service, new ItemsView(items));
                var state = JsonSerializer.Deserialize<CraftsView.ViewState>(view.CaptureState())!;
                view.RestoreState(JsonSerializer.Serialize(state with { Detail = detail }));
                view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                var deadline = DateTime.UtcNow.AddSeconds(5);
                timer.Tick += (_, _) => frame.Continue = view.OverviewVisibility != Visibility.Visible && DateTime.UtcNow < deadline;
                timer.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { timer.Stop(); }

                var panel = (StackPanel)view.FindName("LootPackPreview");
                Assert.Equal(Visibility.Visible, panel.Visibility);
                Assert.Contains("91", view.OverviewLootHeading);
                Assert.Equal("Bonus materials", view.OverviewLootDescription);
                Assert.Equal("Iron Sword", Assert.Single(view.OverviewProducts).Name);
                Assert.Collection(view.OverviewLootItems, loot =>
                {
                    Assert.Equal("Healing Potion", loot.Entry.Name);
                    Assert.Equal("2-5x", loot.Entry.Amount);
                    Assert.Equal("37.5%", loot.Entry.Chance);
                    Assert.Contains("Group 1", loot.Entry.Group);
                    Assert.Contains("Fixed grade 4", loot.Entry.Notes);
                }, loot =>
                {
                    Assert.Equal("Iron Sword", loot.Entry.Name);
                    Assert.Equal("12.5%", loot.Entry.Chance);
                    Assert.Contains("Grade distribution #12", loot.Entry.Notes);
                });

                var field = ((ItemsControl)view.FindName("Records")).Items.Cast<CraftRecordEditor>()
                    .Single(editor => editor.Record.Table == "crafts").Fields.Single(f => f.Name == "products_pack_id");
                field.Value = "92";
                var proficiencyLoot = Assert.Single(view.OverviewLootItems).Entry;
                Assert.Equal("Unresolved", proficiencyLoot.Chance);
                Assert.Contains("Proficiency multiplier unknown", proficiencyLoot.Notes);
                field.Value = "93";
                Assert.Empty(view.OverviewLootItems);
                Assert.Equal(Visibility.Visible, panel.Visibility);
                field.Value = "999";
                Assert.Empty(view.OverviewLootItems);
                Assert.Equal(Visibility.Visible, panel.Visibility);
                field.Value = "0";
                Assert.Equal(Visibility.Collapsed, panel.Visibility);
                field.Value = "91";
                field.IsNull = true;
                Assert.Equal(Visibility.Collapsed, panel.Visibility);
                Assert.Empty(view.OverviewLootItems);
                Assert.Single(view.OverviewProducts);
            }, 15);
        }
        finally { folder.Delete(recursive: true); }
    }
}
