// Author: AAmistAI
using System.Runtime.ExceptionServices;
using System.Windows.Controls;
using MistApp.Shell;
using MistModules.Contracts;

namespace MistTests.MapWindow;

public class ShellTests
{
    [Fact]
    public void ExistingModules_DefaultToNoMapWorkspace()
    {
        IModule module = new PlainModule();
        Assert.False(module.UsesMap);
        Assert.Null(module.MapWindow);
    }

    [Fact]
    public void ModeSwitching_PreservesInstanceContent_AndDisposesOnce() => RunSta(() =>
    {
        var first = new DisposableView();
        var second = new DisposableView();
        var firstCalls = 0;
        var registration = new MapWindowContentRegistration(new()
        {
            ["Browse"] = new() { ViewFactory = () => { firstCalls++; return first; } },
            ["Inspect"] = new() { ViewFactory = () => second }
        });
        var host = new MapModuleModeHost(new("Maps", false,
            [new("Browse", true, false), new("Inspect", true, false)], "maps", 0), registration);
        Assert.Same(first, host.ActiveContent);
        host.Switch("inspect");
        Assert.Same(second, host.ActiveContent);
        host.Switch("browse");
        Assert.Same(first, host.ActiveContent);
        Assert.Equal(1, firstCalls);
        host.Dispose();
        host.Dispose();
        Assert.Equal(1, first.Disposals);
        Assert.Equal(1, second.Disposals);
    });

    [Fact]
    public void FailedFactory_DoesNotPreventOtherModes() => RunSta(() =>
    {
        var good = new DisposableView();
        var registration = new MapWindowContentRegistration(new()
        {
            ["Broken"] = new() { ViewFactory = () => throw new InvalidOperationException("broken test factory") },
            ["Browse"] = new() { ViewFactory = () => good }
        });
        using var host = new MapModuleModeHost(new("Maps", false,
            [new("Broken", true, false), new("Browse", true, false)], "maps", 0), registration);
        Assert.Contains("broken test factory", Assert.IsType<TextBlock>(host.ActiveContent).Text);
        host.Switch("Browse");
        Assert.Same(good, host.ActiveContent);
    });

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    private sealed class DisposableView : UserControl, IDisposable
    {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    private sealed class PlainModule : IModule
    {
        public string ModuleId => "plain";
        public string DisplayName => "Plain";
        public void Initialize() { }
        public void Shutdown() { }
    }
}
