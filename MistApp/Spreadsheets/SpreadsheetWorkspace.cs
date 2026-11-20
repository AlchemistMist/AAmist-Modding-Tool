// Author: AAmistAI
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
namespace MistApp.Spreadsheets;

public sealed class SpreadsheetWorkspace : UserControl
{
    private readonly SpreadsheetStore store;
    private readonly TextBox search = new() { ToolTip = "Search workbook names, tab names, cell text, and formulas" };
    private readonly ListView list = new();
    private readonly TextBlock resultCount = new() { Text = "Loading workbooks...", Margin = new Thickness(0, 6, 0, 6) };
    private readonly Dictionary<SpreadsheetSort, GridViewColumnHeader> sortHeaders = [];
    private SpreadsheetSort sort = SpreadsheetSort.Name;
    private bool descending;
    private readonly List<SpreadsheetEntry> entries = [];
    private readonly TextBlock storageStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private string query = "";
    private bool more;
    private int queryVersion;
    private int loadingVersion = -1;
    private CancellationTokenSource? searchDelay;
    private readonly SemaphoreSlim searchGate = new(1, 1);
    private Task? synchronization;
    public SpreadsheetWorkspace(string database)
    {
        store = new(database, synchronize: false);
        ConfigureColumns();
        var root = new DockPanel { Margin = new Thickness(12) };
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        AddButton(bar, "New workbook", () => Open(null)); AddButton(bar, "Import XLSX / native", Import); AddButton(bar, "Refresh", Refresh);
        AddButton(bar, "Open spreadsheet folder", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(store.Folder) { UseShellExecute = true }));
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        var hint = new TextBlock { Text = "Search all saved spreadsheets (names, tabs, and cell text)", Margin = new Thickness(0, 8, 0, 4) };
        DockPanel.SetDock(hint, Dock.Top); root.Children.Add(hint); DockPanel.SetDock(search, Dock.Top); root.Children.Add(search);
        DockPanel.SetDock(resultCount, Dock.Top); root.Children.Add(resultCount);
        DockPanel.SetDock(storageStatus, Dock.Bottom); root.Children.Add(storageStatus); root.Children.Add(list); Content = root;
        search.TextChanged += (_, _) => QueueSearch();
        list.MouseDoubleClick += (_, e) =>
        {
            // Column-header double-clicks resize/sort; only a result row opens a workbook.
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(list, source) is ListViewItem { Content: SpreadsheetEntry entry }) Open(entry);
        };
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => { if (more && e.VerticalChange > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 100) _ = LoadMoreAsync(queryVersion); }));
        storageStatus.Text = "Loading saved spreadsheet list...";
        Loaded += (_, _) => Refresh();
    }
    private void ConfigureColumns()
    {
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "Theme.ColumnListItem");
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(list, true);
        var columns = new GridView(); list.View = columns;
        void Column(string label, string property, double width, SpreadsheetSort? key = null)
        {
            var header = new GridViewColumnHeader { Content = label, Tag = key, ToolTip = key is null ? label : "Click to sort; click again to reverse" };
            if (label == "Size") header.ToolTip = "Size of the saved .univer.json file";
            if (key == SpreadsheetSort.LastModified) header.ToolTip = "Local file modified time. Click to sort; click again to reverse";
            if (key is SpreadsheetSort sortKey)
            {
                sortHeaders[sortKey] = header;
                header.Click += async (_, _) =>
                {
                    if (sort == sortKey) descending = !descending;
                    else { sort = sortKey; descending = sortKey == SpreadsheetSort.LastModified; }
                    UpdateSortHeaders(); await ResetResultsAsync();
                };
            }
            columns.Columns.Add(new GridViewColumn { Header = header, DisplayMemberBinding = new Binding(property), Width = width });
        }
        Column("Name", nameof(SpreadsheetEntry.Name), 350, SpreadsheetSort.Name);
        Column("Last modified", nameof(SpreadsheetEntry.ModifiedDisplay), 170, SpreadsheetSort.LastModified);
        Column("Size", nameof(SpreadsheetEntry.SizeDisplay), 95);
        Column("Sheets", nameof(SpreadsheetEntry.SheetCountDisplay), 70);
        Column("Sheet names", nameof(SpreadsheetEntry.SheetNames), 600);
        // Keep long tab lists available without requiring an extremely wide column.
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(SpreadsheetEntry.SheetNames)));
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        // A bound tooltip inherits the full untrimmed names from the result row.
        text.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(SpreadsheetEntry.SheetNames)));
        columns.Columns[^1].DisplayMemberBinding = null;
        columns.Columns[^1].CellTemplate = new DataTemplate { VisualTree = text };
        UpdateSortHeaders();
    }
    private void UpdateSortHeaders()
    {
        foreach (var (key, header) in sortHeaders)
            header.Content = (key == SpreadsheetSort.Name ? "Name" : "Last modified") + (key == sort ? descending ? " \u2193" : " \u2191" : "");
    }
    private static void AddButton(Panel bar, string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 4, 8, 4) };
        button.Click += (_, _) => { try { action(); } catch (Exception ex) { MessageBox.Show(ex.Message, "Spreadsheets"); } }; bar.Children.Add(button);
    }
    private async void Refresh()
    {
        try
        {
            // Show the existing index before doing any workbook I/O.
            await ResetResultsAsync();
            var running = synchronization ??= Task.Run(store.Synchronize);
            storageStatus.Text = "Checking for changed workbook files...";
            try { await running; }
            finally { if (ReferenceEquals(synchronization, running)) synchronization = null; }
            await ResetResultsAsync();
        }
        catch (Exception ex) { storageStatus.Text = "Could not refresh spreadsheets: " + ex.Message; }
    }
    private async void QueueSearch()
    {
        searchDelay?.Cancel(); searchDelay?.Dispose();
        var delay = searchDelay = new CancellationTokenSource();
        // Invalidate an older result immediately, even while the new debounce is pending.
        queryVersion++;
        more = false; resultCount.Text = "Searching...";
        try { await Task.Delay(250, delay.Token); await ResetResultsAsync(); }
        catch (OperationCanceledException) { }
    }
    private async Task ResetResultsAsync()
    {
        searchDelay?.Cancel();
        var version = ++queryVersion;
        query = search.Text; entries.Clear(); list.Items.Clear(); more = true; resultCount.Text = "Loading results...";
        await LoadMoreAsync(version);
    }
    private async Task LoadMoreAsync(int version)
    {
        if (version != queryVersion || loadingVersion == version) return;
        loadingVersion = version;
        var filter = query; var offset = entries.Count; var sortKey = sort; var reverse = descending;
        try
        {
            await searchGate.WaitAsync();
            SpreadsheetResults result;
            try
            {
                if (version != queryVersion) return;
                result = await Task.Run(() => store.SearchPage(filter, offset, synchronize: false, sort: sortKey, descending: reverse));
            }
            finally { searchGate.Release(); }
            if (version != queryVersion) return;
            entries.AddRange(result.Rows); foreach (var item in result.Rows) list.Items.Add(item); more = entries.Count < result.TotalCount;
            resultCount.Text = $"{result.TotalCount:N0} {(result.TotalCount == 1 ? "workbook" : "workbooks")}" + (more ? $" ({entries.Count:N0} loaded)" : "");
            storageStatus.Text = store.IndexErrors.Count == 0
                ? "One file per workbook, including all tabs. Saved in " + store.Folder
                : "Some files could not be indexed:\n" + string.Join("\n", store.IndexErrors);
        }
        catch (Exception ex) { if (version == queryVersion) storageStatus.Text = "Search failed: " + ex.Message; }
        finally { if (loadingVersion == version) loadingVersion = -1; }
    }
    private void Open(SpreadsheetEntry? entry)
    {
        try { var window = new SpreadsheetEditor(store, entry); window.Closed += (_, _) => Refresh(); window.Show(); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Spreadsheets"); }
    }
    private void Import()
    {
        var dialog = new OpenFileDialog { Filter = "Spreadsheets|*.xlsx;*.univer.json|Excel workbook|*.xlsx|Univer workbook|*.univer.json" };
        if (dialog.ShowDialog() != true) return;
        var xlsx = Path.GetExtension(dialog.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase);
        if (xlsx && MessageBox.Show("Import basic cells, formulas, fonts, RGB colours, and merged cells? Charts, images, conditional formatting, and other Excel features are not imported. Your original file is not changed.", "XLSX import", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        var snapshot = xlsx ? SpreadsheetXlsx.Import(dialog.FileName) : File.ReadAllText(dialog.FileName);
        var data = JsonNode.Parse(snapshot)!;
        var entry = store.Save(Guid.NewGuid().ToString("N"), data["name"]?.ToString() ?? Path.GetFileNameWithoutExtension(dialog.FileName), snapshot, 0);
        Refresh(); Open(entry);
    }
}

public sealed class SpreadsheetEditor : Window
{
    private readonly WebView2 web = new();
    private bool dirty;
    private bool started;
    private bool saving;
    private long generation;
    public SpreadsheetEditor(SpreadsheetStore store, SpreadsheetEntry? entry)
    {
        Title = entry?.Name ?? "New spreadsheet"; Width = 1400; Height = 900; Content = web;
        var id = entry?.Id ?? Guid.NewGuid().ToString("N"); var revision = entry?.Revision ?? 0;
        var snapshot = entry is null ? null : JsonNode.Parse(store.Read(id));
        Loaded += async (_, _) =>
        {
            if (started) return; started = true;
            try
            {
                await web.EnsureCoreWebView2Async();
                const string origin = "https://mist-spreadsheets.local/";
                web.CoreWebView2.SetVirtualHostNameToFolderMapping("mist-spreadsheets.local", Path.Combine(AppContext.BaseDirectory, "WebContent"), CoreWebView2HostResourceAccessKind.DenyCors);
                web.CoreWebView2.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(origin, StringComparison.Ordinal)) e.Cancel = true; };
                web.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
                web.CoreWebView2.WebMessageReceived += async (_, e) =>
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(e.WebMessageAsJson); var message = doc.RootElement; var kind = message.GetProperty("kind").GetString();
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
                            var dialog = new SaveFileDialog { Filter = "Univer workbook|*.univer.json", FileName = "workbook.univer.json", InitialDirectory = store.Folder };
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
            catch (Exception ex) { Content = new TextBlock { Text = "Spreadsheet could not start: " + ex.Message }; }
        };
        Closing += (_, e) =>
        {
            if (saving) { e.Cancel = true; return; }
            if (dirty && MessageBox.Show(this, "Discard unsaved changes? Wait for Saved locally or use Save now in the spreadsheet to keep them.", "Spreadsheets", MessageBoxButton.YesNo) != MessageBoxResult.Yes) e.Cancel = true;
        };
        Closed += (_, _) => web.Dispose();
    }
}
