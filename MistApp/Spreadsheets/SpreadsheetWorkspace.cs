// Author: AAmistAI
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using MistCore.Localisation;
namespace MistApp.Spreadsheets;

public sealed class SpreadsheetWorkspace : UserControl
{
    private readonly SpreadsheetStore store;
    private readonly TextBox search = new() { ToolTip = UiText.Get("Spreadsheets.WorkbookSearchTooltip") };
    private readonly ListView list = new();
    private readonly TextBlock resultCount = new() { Text = UiText.Get("Spreadsheets.WorkbookLibraryLoading"), Margin = new Thickness(0, 6, 0, 6) };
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
        AddButton(bar, UiText.Get("Spreadsheets.NewWorkbookButton"), () => Open(null)); AddButton(bar, UiText.Get("Spreadsheets.ImportWorkbookButton"), Import); AddButton(bar, UiText.Get("Common.Refresh"), Refresh);
        AddButton(bar, UiText.Get("Spreadsheets.OpenWorkbookFolderButton"), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(store.Folder) { UseShellExecute = true }));
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        var hint = new TextBlock { Text = UiText.Get("Spreadsheets.WorkbookSearchHint"), Margin = new Thickness(0, 8, 0, 4) };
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
        storageStatus.Text = UiText.Get("Spreadsheets.SavedWorkbookListLoading");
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
            var header = new GridViewColumnHeader { Content = label, Tag = key, ToolTip = key is null ? label : UiText.Get("Spreadsheets.SortColumnTooltip") };
            if (property == nameof(SpreadsheetEntry.SizeDisplay)) header.ToolTip = UiText.Get("Spreadsheets.SavedWorkbookFileSizeColumnTooltip");
            if (key == SpreadsheetSort.LastModified) header.ToolTip = UiText.Get("Spreadsheets.LocalFileModifiedTimeColumnTooltip");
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
        Column(UiText.Get("Common.Name"), nameof(SpreadsheetEntry.Name), 350, SpreadsheetSort.Name);
        Column(UiText.Get("Spreadsheets.LastModifiedColumnHeading"), nameof(SpreadsheetEntry.ModifiedDisplay), 170, SpreadsheetSort.LastModified);
        Column(UiText.Get("Spreadsheets.FileSizeColumnHeading"), nameof(SpreadsheetEntry.SizeDisplay), 95);
        Column(UiText.Get("Spreadsheets.SheetCountColumnHeading"), nameof(SpreadsheetEntry.SheetCountDisplay), 70);
        Column(UiText.Get("Spreadsheets.SheetNamesColumnHeading"), nameof(SpreadsheetEntry.SheetNames), 600);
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
        {
            var label = UiText.Get(key == SpreadsheetSort.Name ? "Common.Name" : "Spreadsheets.LastModifiedColumnHeading");
            header.Content = key != sort ? label : UiText.Format(
                descending ? "Spreadsheets.SortHeaderDescending" : "Spreadsheets.SortHeaderAscending", label);
        }
    }
    private static void AddButton(Panel bar, string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 4, 8, 4) };
        button.Click += (_, _) => { try { action(); } catch (Exception ex) { MessageBox.Show(UiText.Format("Spreadsheets.WorkbookActionFailed", ex.Message), UiText.Get("Spreadsheets.ModuleTitle")); } }; bar.Children.Add(button);
    }
    private async void Refresh()
    {
        try
        {
            // Show the existing index before doing any workbook I/O.
            await ResetResultsAsync();
            var running = synchronization ??= Task.Run(store.Synchronize);
            storageStatus.Text = UiText.Get("Spreadsheets.CheckingForWorkbookChanges");
            try { await running; }
            finally { if (ReferenceEquals(synchronization, running)) synchronization = null; }
            await ResetResultsAsync();
        }
        catch (Exception ex) { storageStatus.Text = UiText.Format("Spreadsheets.RefreshWorkbooksFailed", ex.Message); }
    }
    private async void QueueSearch()
    {
        searchDelay?.Cancel(); searchDelay?.Dispose();
        var delay = searchDelay = new CancellationTokenSource();
        // Invalidate an older result immediately, even while the new debounce is pending.
        queryVersion++;
        more = false; resultCount.Text = UiText.Get("Spreadsheets.WorkbookSearchInProgress");
        try { await Task.Delay(250, delay.Token); await ResetResultsAsync(); }
        catch (OperationCanceledException) { }
    }
    private async Task ResetResultsAsync()
    {
        searchDelay?.Cancel();
        var version = ++queryVersion;
        query = search.Text; entries.Clear(); list.Items.Clear(); more = true; resultCount.Text = UiText.Get("Spreadsheets.WorkbookSearchResultsLoading");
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
            var countKey = (result.TotalCount == 1, more) switch
            {
                (true, true) => "Spreadsheets.WorkbookResultCountOneWithLoaded",
                (true, false) => "Spreadsheets.WorkbookResultCountOne",
                (false, true) => "Spreadsheets.WorkbookResultCountOtherWithLoaded",
                _ => "Spreadsheets.WorkbookResultCountOther"
            };
            resultCount.Text = UiText.Format(countKey, result.TotalCount, entries.Count);
            storageStatus.Text = store.IndexErrors.Count == 0
                ? UiText.Format("Spreadsheets.WorkbookStorageFolderSummary", store.Folder)
                : UiText.Format("Spreadsheets.FileIndexErrorsSummary", string.Join("\n", store.IndexErrors));
        }
        catch (Exception ex) { if (version == queryVersion) storageStatus.Text = UiText.Format("Spreadsheets.WorkbookSearchFailed", ex.Message); }
        finally { if (loadingVersion == version) loadingVersion = -1; }
    }
    private void Open(SpreadsheetEntry? entry)
    {
        try { var window = new SpreadsheetEditor(store, entry); window.Closed += (_, _) => Refresh(); window.Show(); }
        catch (Exception ex) { MessageBox.Show(UiText.Format("Spreadsheets.OpenWorkbookFailed", ex.Message), UiText.Get("Spreadsheets.ModuleTitle")); }
    }
    private void Import()
    {
        var dialog = new OpenFileDialog { Filter = UiText.Get("Spreadsheets.SpreadsheetImportFileFilter") };
        if (dialog.ShowDialog() != true) return;
        var xlsx = Path.GetExtension(dialog.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase);
        if (xlsx && MessageBox.Show(UiText.Get("Spreadsheets.XlsxImportConfirmation"), UiText.Get("Spreadsheets.XlsxImportDialogTitle"), MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        var snapshot = xlsx ? SpreadsheetXlsx.Import(dialog.FileName) : File.ReadAllText(dialog.FileName);
        var data = JsonNode.Parse(snapshot)!;
        var entry = store.Save(Guid.NewGuid().ToString("N"), data["name"]?.ToString() ?? Path.GetFileNameWithoutExtension(dialog.FileName), snapshot, 0);
        Refresh(); Open(entry);
    }
}
