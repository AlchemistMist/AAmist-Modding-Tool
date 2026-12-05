// Author: AAmistAI
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using MistCore.Localisation;
namespace MistApp.Spreadsheets;

public sealed class SpreadsheetEditor : Window
{
    private readonly WebView2 web = new();
    private bool dirty;
    private bool started;
    private bool saving;
    private long generation;
    public SpreadsheetEditor(SpreadsheetStore store, SpreadsheetEntry? entry)
    {
        Title = entry?.Name ?? UiText.Get("Spreadsheets.NewWorkbookWindowTitle"); Width = 1400; Height = 900; Content = web;
        var id = entry?.Id ?? Guid.NewGuid().ToString("N"); var revision = entry?.Revision ?? 0;
        var snapshot = entry is null ? null : JsonNode.Parse(store.Read(id));
        Loaded += async (_, _) =>
        {
            if (started) return; started = true;
            try
            {
                await web.EnsureCoreWebView2Async();
                await MistApp.WebPanelLanguage.ConfigureAsync(web.CoreWebView2);
                const string origin = "https://mist-spreadsheets.local/";
                await MistApp.PromptContext.WebPromptMenus.InstallAsync(web.CoreWebView2, this, origin);
                web.CoreWebView2.SetVirtualHostNameToFolderMapping("mist-spreadsheets.local", Path.Combine(AppContext.BaseDirectory, "WebContent"), CoreWebView2HostResourceAccessKind.DenyCors);
                web.CoreWebView2.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(origin, StringComparison.Ordinal)) e.Cancel = true; };
                web.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
                web.CoreWebView2.WebMessageReceived += async (_, e) =>
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(e.WebMessageAsJson); var message = doc.RootElement; var kind = message.GetProperty("kind").GetString();
                        if (kind == "mist.copyForPrompt" && MistApp.PromptContext.WebPromptMenus.TryCopy(kind, message, this, e.Source, origin)) return;
                        if (kind == "ready")
                        {
                            var theme = new Dictionary<string, string>();
                            foreach (var key in new[] { "Background", "Text", "ControlBackground", "Border" })
                                if (TryFindResource("Theme." + key) is SolidColorBrush brush) theme[key] = $"rgb({brush.Color.R},{brush.Color.G},{brush.Color.B})";
                            web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "load", snapshot, theme })); return;
                        }
                        if (kind == "dirty") { dirty = true; generation++; return; }
                        if (kind is not ("save" or "export")) return;
                        var json = message.GetProperty("snapshot").GetRawText();
                        if (kind == "export")
                        {
                            var dialog = new SaveFileDialog { Filter = UiText.Get("Spreadsheets.UniverWorkbookExportFileFilter"), FileName = "workbook.univer.json", InitialDirectory = store.Folder };
                            if (dialog.ShowDialog(this) == true) File.WriteAllText(dialog.FileName, json); return;
                        }
                        var currentGeneration = generation;
                        var name = message.GetProperty("name").GetString()!;
                        saving = true;
                        SpreadsheetEntry saved;
                        try { saved = await Task.Run(() => store.Save(id, name, json, revision)); }
                        finally { saving = false; }
                        revision = saved.Revision; Title = saved.Name; dirty = generation != currentGeneration;
                        web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "saved", dirty }));
                    }
                    catch (Exception ex) { web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "error", error = ex.Message })); }
                };
                web.Source = new Uri(origin + "Spreadsheets/index.html");
            }
            catch (Exception ex) { Content = new TextBlock { Text = UiText.Format("Spreadsheets.EditorStartupFailed", ex.Message) }; }
        };
        Closing += (_, e) =>
        {
            if (saving) { e.Cancel = true; return; }
            if (dirty && MessageBox.Show(this, UiText.Get("Spreadsheets.DiscardUnsavedWorkbookConfirmation"), UiText.Get("Spreadsheets.ModuleTitle"), MessageBoxButton.YesNo) != MessageBoxResult.Yes) e.Cancel = true;
        };
        Closed += (_, _) => web.Dispose();
    }
}
