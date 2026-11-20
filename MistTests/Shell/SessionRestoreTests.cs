// Author: AAmistAI
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using AvalonDock;
using AvalonDock.Layout;
using MistApp;
using MistApp.Shell;
using MistCore;
using MistCore.DataWindow;
using MistCore.Db.Game;
using MistCore.Tools;
using MistModules.Sample;
using MistModules.Contracts;
using MistTests.Items;

using MistTests.Helpers;

namespace MistTests.Shell;

[Collection(WpfApplicationTests.Name)]
public class SessionRestoreTests
{
    [Fact]
    public void RestoredInstances_KeepTheirIdsAndAdvanceNumbering()
    {
        var tracker = new InstanceTracker();
        tracker.Restore(new InstanceInfo("test", "Test-7", 7, "dw_test_7"));
        Assert.Equal("dw_test_8", tracker.Open("test", "Test", false).Instance.InstanceId);
        Assert.Throws<ArgumentException>(() =>
            tracker.Restore(new InstanceInfo("test", "Test-7", 7, "dw_test_7")));
    }

    [Fact]
    public void Session_RestoresFloatingTabAndDoesNotEraseOnWelcomeOnlyClose()
    {
        Exception? failure = null;
        WpfTestHost.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "MistSessionTests_" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            try
            {
                var app = Application.Current;
                var path = Path.Combine(folder, "session.json");
                using var db = new GameDatabase(Path.Combine(folder, "missing.sqlite3"));
                var modules = new ModuleRegistry();
                modules.Register(new SampleModule());
                MainWindow Create() => new(new ToolCatalog(), db, new Router(), modules,
                    new DataWindowContentRegistry(), path);

                var first = Create();
                first.Show();
                first.OpenOrFocusInstance("sample");
                var manager = (DockingManager)first.FindName("DockManager");
                var sample = manager.Layout.Descendents().OfType<LayoutDocument>()
                    .Single(d => d.ContentId == "dw_sample");
                sample.Float();
                first.Close();
                var saved = File.ReadAllText(path);
                Assert.Contains("dw_sample", saved);

                var welcomeOnly = Create();
                welcomeOnly.Show();
                var welcomeManager = (DockingManager)welcomeOnly.FindName("DockManager");
                Assert.Single(welcomeManager.Layout.Descendents().OfType<LayoutDocument>());
                welcomeOnly.Close();
                Assert.Equal(saved, File.ReadAllText(path));

                var restored = Create();
                restored.Show();
                var button = (Button)restored.FindName("RestoreSessionButton");
                Assert.True(button.IsEnabled);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var restoredManager = (DockingManager)restored.FindName("DockManager");
                var restoredSample = restoredManager.Layout.Descendents().OfType<LayoutDocument>()
                    .Single(d => d.ContentId == "dw_sample");
                Assert.True(restoredSample.IsFloating);
                Assert.NotNull(restoredSample.Content);
                restored.OpenOrFocusInstance("sample");
                Assert.Single(restoredManager.Layout.Descendents().OfType<LayoutDocument>(),
                    d => d.ContentId == "dw_sample");
                restoredSample.Close();
                restored.OpenOrFocusInstance("sample");
                Assert.Single(restoredManager.Layout.Descendents().OfType<LayoutDocument>(),
                    d => d.ContentId == "dw_sample");
                restored.Close();

                ItemsUiChecks.Run(folder, app, modules);
                MistTests.Crafts.CraftUiChecks.Run(folder);
                MistTests.Loot.LootUiChecks.Run(folder);
                MistTests.Entities.EntityUiChecks.Run(folder);
                MistTests.Entities.EntityUiChecks.RunSkillFilters(folder);
                MistTests.Entities.EntityUiChecks.RunQuestRows(folder);
                MistTests.Crafts.CraftModesUiChecks.Run(folder);
                MistTests.Vendors.VendorsUiChecks.Run(folder);
                MistTests.Trade.TradeUiChecks.Run(folder);
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }, 90);
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
