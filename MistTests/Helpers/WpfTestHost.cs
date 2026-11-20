using System.Windows;
using System.Windows.Threading;
using MistApp;

namespace MistTests.Helpers;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfApplicationTests
{
    public const string Name = "WPF application";
}

internal static class WpfTestHost
{
    private static readonly Lazy<Dispatcher> Ui = new(Start);

    internal static void Run(Action action, int timeoutSeconds)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var operation = Ui.Value.InvokeAsync(action, DispatcherPriority.Normal, timeout.Token);
        operation.Task.WaitAsync(TimeSpan.FromSeconds(timeoutSeconds)).GetAwaiter().GetResult();
    }

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
                ready.SetResult(dispatcher);
                Dispatcher.Run();
            }
            catch (Exception error) when (!ready.Task.IsCompleted) { ready.SetException(error); }
        }) { IsBackground = true, Name = "Mist WPF test host" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
    }
}
