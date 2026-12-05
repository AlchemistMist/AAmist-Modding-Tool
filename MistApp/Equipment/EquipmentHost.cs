// Author: AAmistAI
using System.IO;
using MistCore.Localisation;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;

namespace MistApp.Equipment;

// One loopback server per manager. Only the catalogue images and bundled UI are served.
public sealed class EquipmentHost : IDisposable
{
    private readonly HttpListener listener = new();
    private readonly EquipmentStore? store;
    private readonly LiveWearableCatalogue? live;
    private readonly string cacheRoot;
    private readonly string theme;
    public string Url { get; }
    public EquipmentHost(EquipmentStore store, FrameworkElement owner) : this(store, null, owner) { }
    internal EquipmentHost(LiveWearableCatalogue live, FrameworkElement owner) : this(null, live, owner) { }
    private EquipmentHost(EquipmentStore? store, LiveWearableCatalogue? live, FrameworkElement owner)
    {
        this.store = store;
        this.live = live;
        cacheRoot = live?.CacheRoot ?? store!.Root;
        var colors = new Dictionary<string,string>();
        foreach (var key in new[] { "Background", "PanelBackground", "ControlBackground", "Border", "Text", "Accent", "Link", "Error", "PreviewPending", "PreviewIncluded" })
            if (owner.TryFindResource("Theme." + key) is SolidColorBrush brush)
                colors[key] = $"rgb({brush.Color.R},{brush.Color.G},{brush.Color.B})";
        theme = ":root{" + string.Join(";", colors.Select(p => "--" + p.Key + ":" + p.Value)) + "}";
        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        Url = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(Url); listener.Start();
        _ = Run();
    }
    private async Task Run()
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (Exception) when (!listener.IsListening) { break; }
            try
            {
                if (context.Request.HttpMethod != "GET") { context.Response.StatusCode = 405; continue; }
                var path = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath).TrimStart('/');
                byte[] bytes;
                if(path=="asset-details")
                {
                    if (store == null) { context.Response.StatusCode = 404; continue; }
                    var entryId=context.Request.QueryString["entry"];var contextId=context.Request.QueryString["context"];
                    string[]? paths=null;
                    using var catalogue=store.CatalogueSnapshot();
                    foreach(var family in catalogue.RootElement.GetProperty("families").EnumerateArray())
                    foreach(var entry in family.GetProperty("entries").EnumerateArray())
                        if(entry.GetProperty("id").GetString()==entryId&&contextId!=null&&entry.GetProperty("cells").TryGetProperty(contextId,out var cell))
                            paths=cell.GetProperty("parts").EnumerateArray().Select(p=>p.GetProperty("cdf").GetString()!).ToArray();
                    if(paths==null){context.Response.StatusCode=404;continue;}
                    var files=await Task.Run(()=>AssetPreviewDetails.Read(store.GameRoot,paths));
                    context.Response.ContentType="application/json";
                    bytes=JsonSerializer.SerializeToUtf8Bytes(new{files},new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase});
                }
                else if(path=="piece-images")
                {
                    context.Response.ContentType="application/json";
                    bytes=JsonSerializer.SerializeToUtf8Bytes(await Task.Run(()=>PiecePreviewCache.Index(cacheRoot)));
                }
                else if (path == "data")
                {
                    context.Response.ContentType = "application/json";
                    var race = context.Request.QueryString["race"] ?? "nu";
                    if (live != null) bytes = await Task.Run(() => live.UiData(race));
                    else if (context.Request.QueryString["view"] == "sorter") bytes = await Task.Run(() => store!.SorterUiData(race));
                    else bytes = await Task.Run(store!.UiData);
                }
                else if (path == "theme.css") { context.Response.ContentType = "text/css"; bytes = Encoding.UTF8.GetBytes(theme); }
                else
                {
                    var images = path.StartsWith("images/", StringComparison.Ordinal);
                    var root = images ? cacheRoot : Path.Combine(AppContext.BaseDirectory, "WebContent", "Equipment");
                    var file = Path.GetFullPath(Path.Combine(root, path.Length == 0 ? "viewer.html" : path));
                    if (!file.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                        || (images && Path.GetExtension(file) != ".png") || !File.Exists(file))
                    { context.Response.StatusCode = 404; continue; }
                    context.Response.ContentType = Path.GetExtension(file) switch { ".js" => "text/javascript", ".css" => "text/css", ".png" => "image/png", ".html" => "text/html; charset=utf-8", _ => "application/octet-stream" };
                    bytes = await File.ReadAllBytesAsync(file);
                }
                var namedPiece = path.StartsWith("images/pieces/", StringComparison.Ordinal) &&
                    !path.StartsWith("images/pieces/images/", StringComparison.Ordinal);
                context.Response.Headers["Cache-Control"] = !namedPiece&&path.StartsWith("images/",StringComparison.Ordinal)&&Path.GetExtension(path)==".png"?"private, max-age=31536000, immutable":"no-store";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes);
            }
            catch { context.Response.StatusCode = 500; }
            finally { context.Response.Close(); }
        }
    }
    public void Dispose() { listener.Close(); store?.DisposeCatalogue(); }
}

public sealed class EquipmentWindow : Window
{
    private readonly WebView2 web = new();
    private bool dirty;private int editGeneration;
    private bool started;
    public bool HasUnsavedChanges => dirty;
    public void Reload() { if(web.CoreWebView2 is {} core) core.Reload(); }
    public EquipmentWindow(EquipmentHost host, EquipmentStore store, bool sheet)
    {
        Title = sheet ? UiText.Get("EquipmentPanel.SheetWindowTitle") : UiText.Get("EquipmentPanel.AssetsWindowTitle");
        Topmost = false;
        Width = 1450; Height = 900; Content = web;
        Loaded += async (_, _) =>
        {
            if (started) return;
            started = true;
            try
            {
                await web.EnsureCoreWebView2Async();
                await WebPanelLanguage.ConfigureAsync(web.CoreWebView2);
                await MistApp.PromptContext.WebPromptMenus.InstallAsync(web.CoreWebView2, this, host.Url);
                web.CoreWebView2.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(host.Url, StringComparison.Ordinal)) e.Cancel = true; };
                web.CoreWebView2.WebMessageReceived += async (_, e) =>
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                        var message = doc.RootElement;
                        var kind = message.GetProperty("kind").GetString();
                        if (kind == "mist.copyForPrompt" && MistApp.PromptContext.WebPromptMenus.TryCopy(kind, message, this, e.Source, host.Url)) return;
                        if (kind == "dirty") { dirty = true;editGeneration++; return; }
                        if (kind != "save") return;
                        var rows=message.GetProperty("rows").Deserialize<List<EquipmentRow>>()!;
                        var expected=message.TryGetProperty("revision",out var revision)?revision.GetString():null;var generation=editGeneration;var result=await store.RunSessionCommandAsync(expected,()=>store.SaveSheetRows(rows,expected));dirty=editGeneration!=generation;web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{saved=true,revision=result.Revision,keepDirty=dirty}));
                    }
                    catch (Exception ex) { MessageBox.Show(this, ex.Message, UiText.Get("EquipmentPanel.ManagerErrorTitle")); }
                };
                web.Source = new Uri(host.Url + (sheet ? "sheet.html" : "viewer.html"));
            }
            catch (Exception ex) { Content = new TextBlock { Text = UiText.Format("EquipmentPanel.WindowStartFailed",ex.Message), TextWrapping = TextWrapping.Wrap }; }
        };
        Closing += (_, e) => { if (dirty && MessageBox.Show(this, UiText.Get("EquipmentPanel.DiscardSheetChangesConfirmation"), UiText.Get("EquipmentPanel.ManagerErrorTitle"), MessageBoxButton.YesNo) != MessageBoxResult.Yes) e.Cancel = true; };
        Closed += (_, _) => web.Dispose();
    }
}
