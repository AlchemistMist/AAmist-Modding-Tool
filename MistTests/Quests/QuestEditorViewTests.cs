// Author: AAmistAI
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MistApp;
using MistApp.Shell;
using MistModules.Quests.Services;
using MistTests.Helpers;

namespace MistTests.Quests;

public sealed class QuestEditorViewTests
{
    [Fact]
    public void NativeCanvas_RendersConnectsCancelsDisconnectsAndKeepsPositions()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            App? app = null; Window? window = null;
            try
            {
                app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
                using var fixture = new QuestWorkspaceTests();
                var state = new QuestWorkspace(); fixture.Service.IncludeChain(state, 1); fixture.Service.IncludeChain(state, 2); fixture.Service.Draft(state, 1); state.SelectedId = 1;
                var view = new QuestEditorView(fixture.Service); view.RestoreState(state.Serialize());
                window = new Window { Content = view, Width = 1500, Height = 1000, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
                window.SetResourceReference(Window.BackgroundProperty, "Theme.Background"); window.SetResourceReference(Window.ForegroundProperty, "Theme.Text");
                window.Show(); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); window.UpdateLayout();
                var canvas = Assert.IsType<Nodify.NodifyEditor>(view.FindName("ChainCanvas"));
                Assert.Equal(2, canvas.Items.Count); Assert.NotNull(canvas.Template);
                var graph = Assert.IsType<QuestGraphPresentation>(canvas.DataContext);
                var pending = Descendants<Nodify.PendingConnection>(canvas).First(); Assert.Same(graph.Started, pending.StartedCommand); Assert.Same(graph.Completed, pending.CompletedCommand);
                Assert.True(pending.AllowOnlyConnectors);
                graph.Started!.Execute(graph.Nodes.Single(n => n.QuestId == 1).Outputs[0]); graph.Completed!.Execute(graph.Nodes.Single(n => n.QuestId == 2).Inputs[0]);
                Assert.Single(view.Workspace.Links); Assert.Equal(2, view.Workspace.Quests.Count);
                graph = (QuestGraphPresentation)canvas.DataContext; Assert.Single(graph.Connections).Reconnect!.Execute(null);
                graph.Started!.Execute(graph.Nodes.Single(n => n.QuestId == 1).Outputs[0]); graph.Completed!.Execute(null);
                Assert.Single(view.Workspace.Links);
                ((QuestGraphPresentation)canvas.DataContext).Connections.Single().Disconnect!.Execute(null);
                Assert.Empty(view.Workspace.Links); Assert.Equal(2, view.Workspace.Quests.Count);
                graph = (QuestGraphPresentation)canvas.DataContext; graph.MoveStarted!.Execute(null); graph.Nodes[0].Location = new(-30, 260); graph.MoveCompleted!.Execute(null);
                var saved = view.CaptureState(); view.RestoreState(saved);
                Assert.Equal(-30, view.Workspace.Quests[0].X); Assert.Equal(260, view.Workspace.Quests[0].Y);
                canvas.FitToScreen();
                var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; }; timer.Start(); Dispatcher.PushFrame(frame); window.UpdateLayout();
                var module = new MistModules.Quests.QuestsModule(); Assert.True(module.UsesMap);
                using (var map = new MapModuleModeHost(module.MapWindow, new(new() { ["Editor"] = new() { ViewFactory = () => new QuestEditorView(fixture.Service) } })))
                    Assert.IsType<QuestEditorView>(map.ActiveContent);
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(window);
                var output = Path.Combine(ProjectTestHelper.RepoRoot, "artifacts", "quest-editor-native.png"); Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                using var file = File.Create(output); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(file);
                // Remove unapplied changes before closing the isolated test window.
                window.Content = null;
            }
            catch (Exception ex) { failure = ex; }
            finally { window?.Close(); app?.Shutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "Native canvas test timed out.");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i); if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
}
