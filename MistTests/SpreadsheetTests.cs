// Author: AAmistAI
using MistApp.Spreadsheets;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
namespace MistTests;

public sealed class SpreadsheetTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "mist-spreadsheet-tests-" + Guid.NewGuid().ToString("N"));
    private SpreadsheetStore Store() => new(Path.Combine(root, "app.sqlite3"));
    private const string Snapshot = """{"id":"source","name":"Source","sheetOrder":["tab"],"styles":{"font":{"ff":"Arial","fs":18,"bl":1}},"sheets":{"tab":{"id":"tab","name":"Armour costs","cellData":{"0":{"0":{"v":"Moonstone","s":"font"},"1":{"f":"=2+3"},"2":{"p":{"body":{"dataStream":"Rich text"}}}}}}}}""";
    [Fact]
    public void SavesFullSnapshotAndSearchesNamesTabsCellsFormulasAndRichText()
    {
        var store = Store(); var entry = store.Save("one", "Gear budget", Snapshot, 0);
        foreach (var query in new[] { "gear", "armour", "moonstone", "=2+3", "rich text" }) Assert.Single(store.Search(query));
        var saved = JsonNode.Parse(new SpreadsheetStore(Path.Combine(root, "app.sqlite3")).Read(entry.Id))!;
        Assert.Equal("Arial", saved["styles"]!["font"]!["ff"]!.GetValue<string>());
        Assert.Equal("one", saved["id"]!.GetValue<string>());
        Assert.Equal("font", saved["sheets"]!["tab"]!["cellData"]!["0"]!["0"]!["s"]!.GetValue<string>());
        Assert.Empty(store.Search("absent"));
    }
    [Fact]
    public void RejectsStaleSaveWithoutLosingNewerChanges()
    {
        var store = Store(); store.Save("one", "First", Snapshot, 0);
        store.Save("one", "Latest", Snapshot, 1);
        Assert.Throws<InvalidOperationException>(() => store.Save("one", "Stale", Snapshot, 1));
        Assert.Equal("Latest", Assert.Single(store.Search("")).Name);
    }
    [Fact]
    public void SearchContinuesInBatchesOf500()
    {
        var store = Store();
        for (var i = 0; i < 503; i++)
        {
            store.Save(i.ToString(), "Book " + i.ToString("D4"), Snapshot, 0);
            File.SetLastWriteTimeUtc(Path.Combine(store.Folder, i + ".univer.json"), new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(i));
        }
        Assert.Equal(500, store.Search("").Count); Assert.Equal(3, store.Search("", 500).Count);
        var newest = store.SearchPage("", sort: SpreadsheetSort.LastModified, descending: true);
        Assert.Equal(503, newest.TotalCount); Assert.Equal(500, newest.Rows.Count);
        Assert.Equal("502", newest.Rows[0].Id); Assert.Equal("3", newest.Rows[^1].Id);
        var continuation = store.SearchPage("", 500, sort: SpreadsheetSort.LastModified, descending: true);
        Assert.Equal(503, continuation.TotalCount); Assert.Equal(new[] { "2", "1", "0" }, continuation.Rows.Select(r => r.Id));
        Assert.Equal(503, store.SearchPage("", 503).TotalCount);
    }
    [Fact]
    public void InvalidSnapshotDoesNotCreateEntry()
    {
        var store = Store(); Assert.Throws<ArgumentException>(() => store.Save("one", "Invalid", "{}", 0)); Assert.Empty(store.Search(""));
    }
    [Fact]
    public void OneFileContainsAllTabsAndCanRebuildTheSearchCache()
    {
        var store = Store(); var data = JsonNode.Parse(Snapshot)!;
        data["sheetOrder"]!.AsArray().Add("notes");
        data["sheets"]!["notes"] = new JsonObject { ["id"] = "notes", ["name"] = "Notes", ["cellData"] = new JsonObject() };
        store.Save("one", "Gear budget", data.ToJsonString(), 0);
        var file = Assert.Single(Directory.GetFiles(store.Folder, "*.univer.json"));
        Assert.Equal(2, JsonNode.Parse(File.ReadAllText(file))!["sheetOrder"]!.AsArray().Count);
        File.Delete(Path.Combine(root, "app.sqlite3"));
        var restored = Store(); Assert.Single(restored.Search("moonstone")); Assert.Single(restored.Search("Notes"));
    }
    [Fact]
    public void MigratesDatabaseOnlyWorkbooksAndKeepsStableFileOnRename()
    {
        var store = Store(); store.Save("one", "Original", Snapshot, 0);
        File.Delete(Path.Combine(store.Folder, "one.univer.json"));
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "app.sqlite3"), Pooling = false }.ToString()))
        {
            c.Open(); using var q = c.CreateCommand(); q.CommandText = "DELETE FROM spreadsheet_storage"; q.ExecuteNonQuery();
        }
        var migrated = Store(); Assert.True(File.Exists(Path.Combine(migrated.Folder, "one.univer.json")));
        migrated.Save("one", "Renamed", migrated.Read("one"), 1);
        Assert.Single(Directory.GetFiles(migrated.Folder, "*.univer.json"));
        Assert.Equal("Renamed", JsonNode.Parse(migrated.Read("one"))!["name"]!.GetValue<string>());
    }
    [Fact]
    public void ExternalChangesAreIndexedAndCannotBeSilentlyOverwritten()
    {
        var store = Store(); store.Save("one", "Original", Snapshot, 0);
        var changed = store.Read("one").Replace("Moonstone", "Starlight crystal");
        File.WriteAllText(Path.Combine(store.Folder, "one.univer.json"), changed);
        Assert.Throws<InvalidOperationException>(() => store.Save("one", "Stale", Snapshot, 1));
        var updated = Assert.Single(store.Search("Starlight")); Assert.Equal(2, updated.Revision);
        File.WriteAllText(Path.Combine(store.Folder, "broken.univer.json"), "not json");
        Assert.Single(store.Search("Starlight")); Assert.Single(store.IndexErrors);
    }
    [Fact]
    public void FailedFileSaveDoesNotPublishCacheEntryOrLeaveTemporaryFiles()
    {
        var store = Store(); Directory.CreateDirectory(Path.Combine(store.Folder, "one.univer.json"));
        var error = Record.Exception(() => store.Save("one", "Blocked", Snapshot, 0));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Empty(store.Search("")); Assert.Empty(Directory.GetFiles(store.Folder, "*.tmp"));
        Assert.Throws<ArgumentException>(() => store.Save("../outside", "Invalid", Snapshot, 0));
    }
    [Fact]
    public void ReopenedLibrarySkipsUnchangedWorkbookContents()
    {
        var store = Store(); store.Save("one", "Cached workbook", Snapshot, 0);
        // A warm library must still list it when its contents cannot be opened.
        using var locked = new FileStream(Path.Combine(store.Folder, "one.univer.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        var reopened = Store();
        Assert.Empty(reopened.IndexErrors);
        Assert.Equal("Cached workbook", Assert.Single(reopened.Search("")).Name);
    }
    [Fact]
    public void CachedListDoesNotIndexFilesUntilBackgroundRefreshIsRequested()
    {
        var store = Store(); store.Save("one", "Cached workbook", Snapshot, 0);
        File.WriteAllText(Path.Combine(store.Folder, "broken.univer.json"), "not json");
        var cached = new SpreadsheetStore(Path.Combine(root, "app.sqlite3"), synchronize: false);
        Assert.Single(cached.Search("", synchronize: false));
        Assert.Empty(cached.IndexErrors);
        cached.Synchronize(); Assert.Single(cached.IndexErrors);
    }
    [Fact]
    public void ReopenedLibraryDetectsChangedAndDeletedFiles()
    {
        var store = Store(); store.Save("one", "Original", Snapshot, 0);
        File.WriteAllText(Path.Combine(store.Folder, "one.univer.json"), store.Read("one").Replace("Moonstone", "Starlight crystal"));
        var reopened = Store(); Assert.Equal(2, Assert.Single(reopened.Search("Starlight")).Revision);
        File.Delete(Path.Combine(store.Folder, "one.univer.json"));
        Assert.Empty(Store().Search(""));
    }
    [Fact]
    public void UpgradesExistingSearchCacheWithoutChangingRevision()
    {
        var store = Store(); store.Save("one", "Original", Snapshot, 0);
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "app.sqlite3"), Pooling = false }.ToString()))
        {
            c.Open(); using var q = c.CreateCommand(); q.CommandText = "DROP TABLE spreadsheet_file_index"; q.ExecuteNonQuery();
        }
        var reopened = Store(); Assert.Equal(1, Assert.Single(reopened.Search("moonstone")).Revision);
        using var locked = new FileStream(Path.Combine(store.Folder, "one.univer.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Single(Store().Search(""));
    }
    [Fact]
    public void MetadataAndResultCountsStayCachedAndUpdateAfterSave()
    {
        var store = Store(); store.Save("one", "Zulu", Snapshot, 0); store.Save("two", "Alpha", Snapshot.Replace("Moonstone", "Sunstone"), 0);
        var date = new DateTime(2024, 4, 5, 6, 7, 8, DateTimeKind.Utc);
        var file = Path.Combine(store.Folder, "one.univer.json"); File.SetLastWriteTimeUtc(file, date);
        var first = Assert.Single(store.SearchPage("moonstone").Rows);
        Assert.Equal(date, first.ModifiedUtc); Assert.Equal(new FileInfo(file).Length, first.SizeBytes);
        Assert.Equal(1, first.SheetCount); Assert.Equal("Armour costs", first.SheetNames);
        Assert.Equal(2, store.SearchPage("").TotalCount); Assert.Equal(1, store.SearchPage("Sunstone").TotalCount);
        Assert.Equal(0, store.SearchPage("not present").TotalCount);
        Assert.Equal(new[] { "Zulu", "Alpha" }, store.Search("", descending: true).Select(r => r.Name));
        var data = JsonNode.Parse(store.Read("one"))!; data["sheetOrder"]!.AsArray().Insert(0, "notes");
        data["sheets"]!["notes"] = new JsonObject { ["id"] = "notes", ["name"] = "Notes", ["cellData"] = new JsonObject() };
        store.Save("one", "Zulu", data.ToJsonString(), 1);
        using var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var reopened = Store(); var saved = Assert.Single(reopened.Search("Zulu"));
        Assert.Equal(2, saved.SheetCount); Assert.Equal("Notes, Armour costs", saved.SheetNames);
        Assert.Empty(reopened.IndexErrors);
    }
    [Fact]
    public void WorkspaceLoadsCachedListAndAppliesLatestSearchAndRefresh()
    {
        var store = Store(); store.Save("one", "Alpha", Snapshot, 0);
        store.Save("two", "Beta", Snapshot.Replace("Moonstone", "Sunstone"), 0);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    var view = new SpreadsheetWorkspace(Path.Combine(root, "app.sqlite3"));
                    var panel = (System.Windows.Controls.DockPanel)view.Content;
                    var search = panel.Children.OfType<System.Windows.Controls.TextBox>().Single();
                    var list = panel.Children.OfType<System.Windows.Controls.ListBox>().Single();
                    var table = Assert.IsType<System.Windows.Controls.ListView>(list);
                    var columns = Assert.IsType<System.Windows.Controls.GridView>(table.View);
                    Assert.Equal(5, columns.Columns.Count);
                    view.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.FrameworkElement.LoadedEvent));
                    await Until(() => list.Items.Count == 2);
                    Assert.Contains(panel.Children.OfType<System.Windows.Controls.TextBlock>(), t => t.Text == "2 workbooks");
                    var nameHeader = (System.Windows.Controls.GridViewColumnHeader)columns.Columns[0].Header;
                    nameHeader.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    await Until(() => list.Items.Count == 2 && ((SpreadsheetEntry)list.Items[0]).Name == "Beta");
                    Assert.Equal("Name ↓", nameHeader.Content);
                    var modifiedHeader = (System.Windows.Controls.GridViewColumnHeader)columns.Columns[1].Header;
                    modifiedHeader.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    await Until(() => list.Items.Count == 2);
                    Assert.Equal("Last modified ↓", modifiedHeader.Content);
                    search.Text = "Alpha"; search.Text = "not present"; search.Text = "Beta";
                    await Until(() => list.Items.Count == 1 && ((SpreadsheetEntry)list.Items[0]).Name == "Beta");
                    Assert.Contains(panel.Children.OfType<System.Windows.Controls.TextBlock>(), t => t.Text == "1 workbook");
                    search.Text = "Moonstone";
                    await Until(() => list.Items.Count == 1 && ((SpreadsheetEntry)list.Items[0]).Name == "Alpha");
                    search.Text = ""; await Until(() => list.Items.Count == 2);
                    File.Delete(Path.Combine(store.Folder, "two.univer.json"));
                    var buttons = panel.Children.OfType<System.Windows.Controls.StackPanel>().Single();
                    buttons.Children.OfType<System.Windows.Controls.Button>().Single(b => (string)b.Content == "Refresh")
                        .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    await Until(() => list.Items.Count == 1);
                    Assert.Equal("Alpha", ((SpreadsheetEntry)list.Items[0]).Name);
                }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Background); }
            }));
            System.Windows.Threading.Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "Spreadsheet UI check timed out.");
        if (failure is not null) throw new InvalidOperationException("Spreadsheet UI check failed.", failure);

        static async Task Until(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                if (DateTime.UtcNow >= deadline) throw new TimeoutException("Spreadsheet results did not update.");
                await Task.Delay(20);
            }
        }
    }
    [Fact]
    public void ImportsXlsxCellsFontsFormulasAndMultipleTabs()
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "import.xlsx");
        using (var book = new XLWorkbook())
        {
            var sheet = book.AddWorksheet("Prices"); sheet.Cell("A1").Value = "Moonstone";
            sheet.Cell("A1").Style.Font.FontName = "Arial"; sheet.Cell("A1").Style.Font.FontSize = 18; sheet.Cell("A1").Style.Font.Bold = true;
            sheet.Cell("A1").Style.Font.FontColor = XLColor.FromArgb(21, 43, 65);
            sheet.Cell("A1").Style.Fill.BackgroundColor = XLColor.FromArgb(76, 87, 98);
            sheet.Cell("B1").FormulaA1 = "2+3"; sheet.Range("A2:B2").Merge(); book.AddWorksheet("Notes"); book.SaveAs(path);
        }
        var data = JsonNode.Parse(SpreadsheetXlsx.Import(path))!;
        var first = data["sheets"]!.AsObject().First().Value!;
        Assert.Equal(2, data["sheetOrder"]!.AsArray().Count);
        Assert.Equal("Moonstone", first["cellData"]!["0"]!["0"]!["v"]!.GetValue<string>());
        Assert.Equal("Arial", first["cellData"]!["0"]!["0"]!["s"]!["ff"]!.GetValue<string>());
        Assert.Equal("rgb(21,43,65)", first["cellData"]!["0"]!["0"]!["s"]!["cl"]!["rgb"]!.GetValue<string>());
        Assert.Equal("rgb(76,87,98)", first["cellData"]!["0"]!["0"]!["s"]!["bg"]!["rgb"]!.GetValue<string>());
        Assert.Equal("=2+3", first["cellData"]!["0"]!["1"]!["f"]!.GetValue<string>());
        Assert.Single(first["mergeData"]!.AsArray());
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
