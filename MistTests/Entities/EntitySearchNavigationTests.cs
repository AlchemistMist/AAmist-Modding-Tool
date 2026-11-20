// Author: AAmistAI
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MistApp.Shell;
using MistCore.Db.Game;
using MistModules.Skills.Services;

namespace MistTests.Entities;

public sealed class EntitySearchNavigationTests
{
    [Fact]
    public void ArrowUpKeepsItsAnchorAndLoadsLatestSelection()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var folder = Path.Combine(Path.GetTempPath(), "MistSearchNavigation_" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "game.sqlite3"); EntityServiceTests.CreateDatabase(path);
                using var db = new GameDatabase(path); db.Open();
                var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/MistApp;component/Themes/DarkTheme.xaml", UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/MistApp;component/Themes/DarkTheme.Controls.xaml", UriKind.Relative) });
                var view = new EntityEditorView(new SkillsService(db));
                view.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/MistApp;component/Themes/DarkTheme.xaml", UriKind.Relative) });
                view.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/MistApp;component/Themes/DarkTheme.Controls.xaml", UriKind.Relative) });
                var window = new Window { Content = view, Width = 1000, Height = 600, ShowInTaskbar = false, Left = -10000, Top = -10000 };
                window.Show();
                try
                {
                    ((Button)view.FindName("SearchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var results = (DataGrid)view.FindName("Results");
                    Pump(() => !view.IsBusy && results.Items.Count == 500);
                    results.SelectedIndex = 250;
                    // SelectionChanged must not disable the grid during DataGrid.OnKeyDown.
                    Assert.True(results.IsEnabled);
                    Pump(() => !view.IsBusy);
                    results.ScrollIntoView(results.SelectedItem);
                    results.CurrentCell = new DataGridCellInfo(results.SelectedItem, results.Columns[1]);
                    window.UpdateLayout();
                    var row = (DataGridRow)results.ItemContainerGenerator.ContainerFromIndex(250);
                    Keyboard.Focus(Descendants(row).OfType<DataGridCell>().First(c => c.Column == results.Columns[1]));
                    for (int expected = 249; expected >= 210; expected--)
                    {
                        var focused = Keyboard.FocusedElement as UIElement ?? throw new InvalidOperationException("Search grid lost keyboard focus.");
                        focused.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(results), Environment.TickCount, Key.Up) { RoutedEvent = Keyboard.KeyDownEvent });
                        Assert.Equal(expected, results.SelectedIndex);
                        Assert.True(results.IsEnabled);
                        if (expected % 5 == 0) Pump(() => !view.IsBusy);
                    }
                    Pump(() => !view.IsBusy);
                    Assert.True(results.IsKeyboardFocusWithin);
                    var final = (EntityEditorView.SearchResult)results.SelectedItem;
                    Assert.StartsWith($"#{final.Id} - ", ((TextBlock)view.FindName("Title")).Text);
                }
                finally { window.Close(); }
            }
            catch (Exception ex) { failure = ex; }
            finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(folder, true); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(45)), "Search navigation test timed out.");
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
    private static void Pump(Func<bool> completed)
    {
        var timeout = Stopwatch.StartNew();
        while (!completed())
        {
            Assert.True(timeout.Elapsed < TimeSpan.FromSeconds(15), "Search load timed out.");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }
}
