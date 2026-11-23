// Author: AAmistAI
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using MistApp.PromptContext;
using MistTests.Helpers;
using MistUi.PromptContext;

namespace MistTests;

[Collection(WpfApplicationTests.Name)]
public sealed class WebEditMenuTests
{
    [SkippableFact]
    public async Task TextEditingCommandsAndPromptShareOneNativeMenu()
    {
        try { _ = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException) { Skip.If(true, "WebView2 runtime not installed."); }
        Task? check = null;
        WpfTestHost.Run(() => check = InspectMenu(), 15);
        await check!.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static async Task InspectMenu()
    {
        var root = Directory.CreateTempSubdirectory("mist-web-menu-");
        var web = new WebView2 { CreationProperties = new() { UserDataFolder = Path.Combine(root.FullName, "profile") } };
        var window = new Window { Width = 400, Height = 200, Left = -20000, Top = -20000,
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Content = web };
        try
        {
            window.Show();
            await web.EnsureCoreWebView2Async();
            var core = web.CoreWebView2;
            const string origin = "https://mist-menu-test.local/";
            var page = root.CreateSubdirectory("page");
            File.WriteAllText(Path.Combine(page.FullName, "index.html"), "<input id='search' aria-label='Search assets' value='private search' style='width:200px;height:50px'>");
            core.SetVirtualHostNameToFolderMapping("mist-menu-test.local", page.FullName, CoreWebView2HostResourceAccessKind.DenyCors);
            await WebPromptMenus.InstallAsync(core, window, origin);
            var loaded = new TaskCompletionSource<bool>();
            core.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
            core.Navigate(origin + "index.html");
            Assert.True(await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10)));
            var menus = new TaskCompletionSource<List<(string Name, string Label)>>();
            core.ContextMenuRequested += async (_, e) =>
            {
                using var done = e.GetDeferral();
                try
                {
                    // Observe the final command list without showing a menu on the user's desktop.
                    e.Handled = true;
                    await Task.Delay(950);
                    menus.TrySetResult(e.MenuItems.Select(i => (i.Name, i.Label)).ToList());
                }
                catch (Exception error) { menus.TrySetException(error); }
            };
            await core.ExecuteScriptAsync("document.querySelector('input').select()");
            foreach (var type in new[] { "mousePressed", "mouseReleased" })
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    System.Text.Json.JsonSerializer.Serialize(new { type, x=30, y=20, button="right", clickCount=1 }));
            var commands = await menus.Task.WaitAsync(TimeSpan.FromSeconds(8));
            foreach (var edit in new[] { "cut", "copy", "paste" })
                Assert.Contains(commands, c => c.Name.Equals(edit, StringComparison.OrdinalIgnoreCase));
            Assert.Single(commands, c => c.Label == PromptFields.MenuLabel);
        }
        finally
        {
            window.Close(); web.Dispose();
            for (var retry = 0; retry < 10; retry++)
            {
                try { root.Delete(true); break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(200); }
            }
        }
    }
}
