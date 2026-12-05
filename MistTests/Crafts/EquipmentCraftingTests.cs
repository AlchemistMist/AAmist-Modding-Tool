// Author: AAmistAI
using MistCore.Db.Game;
using MistModules.Crafts.Services;
using MistTests.Helpers;

namespace MistTests.Crafts;

[Collection(WpfApplicationTests.Name)]
public sealed class EquipmentCraftingTests : IDisposable
{
    private const string CraftCategoryJoinsForTest = " LEFT JOIN craft_d_categories cat_d ON cat_d.id=c.craft_d_category_id LEFT JOIN craft_c_categories cat_c ON cat_c.id=COALESCE(cat_d.craft_c_category_id,NULLIF(c.craft_c_category_id,0)) LEFT JOIN craft_b_categories cat_b ON cat_b.id=cat_c.craft_b_category_id LEFT JOIN craft_a_categories cat_a ON cat_a.id=cat_b.craft_a_category_id ";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MistEquipmentCrafts_" + Guid.NewGuid().ToString("N"));
    [Fact]
    public void BasicBudgetUsesFractionalLevelExponentAndHigherGradesScaleWholeBudget()
    {
        var basic = EquipmentCraftBudget.Calculate(1, 17, 0);
        var expected = ((10 * Math.Pow(2.11, 26 / 5.0) * 5 * 1.7) + 1) * 2;
        Assert.Equal(expected, basic, 7);
        Assert.Equal(basic * Math.Pow(2.11, 4), EquipmentCraftBudget.Calculate(1, 17, 4), 5);
        Assert.Throws<ArgumentOutOfRangeException>(() => EquipmentCraftBudget.Calculate(1, 0, 0));
        Assert.Equal(4, EquipmentCraftBudget.Scale(10, 100, 31));
        Assert.Equal(1, EquipmentCraftBudget.Scale(1, 100, 1));
    }
    [Fact]
    public void PriceBasisCanToggleWithoutChangingSourcePrices()
    {
        var price = new MistModules.Contracts.AhBotPrice("mats.csv", 1, 0, 2, 6);
        Assert.Equal(2, EquipmentCraftBudget.Select(price, CraftPriceBasis.Floor));
        Assert.Equal(4, EquipmentCraftBudget.Select(price, CraftPriceBasis.Midpoint));
        Assert.Equal(6, EquipmentCraftBudget.Select(price, CraftPriceBasis.Ceiling));
    }
    [Fact]
    public void SqlSetsPersistOnlyItemIdsWithoutSlotOrRecipeConstraints()
    {
        var path=Path.Combine(_root,"sets.sqlite3"); var store=new EquipmentCraftSetStore(path); var set=store.Create("Starter");
        store.AddItem(set.Id,100); store.AddItem(set.Id,101); store.AddItem(set.Id,100);
        Assert.Equal(new long[] {100,101},new EquipmentCraftSetStore(path).LoadItems(set.Id));
        store.RemoveItem(set.Id,100); Assert.Equal(101,Assert.Single(store.LoadItems(set.Id)));
        Assert.Throws<ArgumentException>(()=>store.AddItem(set.Id,0));
        using var c=new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"); c.Open(); using var q=c.CreateCommand(); q.CommandText="SELECT name FROM pragma_table_info('equipment_craft_set_items') ORDER BY cid"; using var r=q.ExecuteReader(); var columns=new List<string>(); while(r.Read())columns.Add(r.GetString(0)); Assert.Equal(new[]{"set_id","item_id"},columns);
    }
    [Fact]
    public void LegacySetSchemaMigratesWithoutLosingItemsAndSupportsVariants()
    {
        Directory.CreateDirectory(_root); var path = Path.Combine(_root, "legacy.sqlite3");
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            connection.Open(); using var q = connection.CreateCommand();
            q.CommandText = "CREATE TABLE equipment_craft_sets(id INTEGER PRIMARY KEY,name TEXT NOT NULL UNIQUE); CREATE TABLE equipment_craft_set_slots(set_id INTEGER,slot TEXT,item_id INTEGER,craft_id INTEGER,PRIMARY KEY(set_id,slot)); INSERT INTO equipment_craft_sets VALUES(1,'Legacy'); INSERT INTO equipment_craft_set_slots VALUES(1,'chest',60001,NULL);"; q.ExecuteNonQuery();
        }
        var store = new EquipmentCraftSetStore(path); Assert.Equal(60001, Assert.Single(store.LoadItems(1)));
        store.AddItem(1,60006); Assert.Equal(2,store.LoadItems(1).Count);
        Assert.NotEmpty(Directory.GetFiles(_root,"legacy.sqlite3.before-item-membership-*.sqlite3"));
        Assert.Equal(2, new EquipmentCraftSetStore(path).LoadItems(1).Count);
    }
    [SkippableFact]
    public void ActualSetLibraryMigratesOnACopyWithoutLosingMembership()
    {
        var sourcePath=Path.Combine(ProjectTestHelper.RepoRoot,"MistBin","data","app.sqlite3"); Skip.IfNot(File.Exists(sourcePath),"App library absent.");
        Directory.CreateDirectory(_root); var target=Path.Combine(_root,"library-copy.sqlite3");
        using(var source=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource=sourcePath,Mode=Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly }.ToString()))
        using(var dest=new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={target}")) { source.Open(); dest.Open(); source.BackupDatabase(dest); }
        List<(long,long)> ReadPairs()
        {
            using var c=new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={target}"); c.Open(); using var q=c.CreateCommand(); q.CommandText="SELECT COUNT(*) FROM sqlite_master WHERE name='equipment_craft_set_slots'";
            var table=Convert.ToInt64(q.ExecuteScalar())>0 ? "equipment_craft_set_slots" : "equipment_craft_set_items";
            q.CommandText=$"SELECT DISTINCT set_id,item_id FROM {table} ORDER BY set_id,item_id"; using var r=q.ExecuteReader(); var result=new List<(long,long)>(); while(r.Read())result.Add((r.GetInt64(0),r.GetInt64(1))); return result;
        }
        var before=ReadPairs(); var store=new EquipmentCraftSetStore(target); Assert.Equal(before,ReadPairs()); Assert.NotEmpty(store.List());
    }
    [SkippableFact]
    public void EquipmentSearchUsesActualSlotCostsAndKeysetBatches()
    {
        var path = Path.Combine(ProjectTestHelper.RepoRoot, "MistBin", "Mist_game_data", "db", "mist_compact.sqlite3");
        Skip.IfNot(File.Exists(path), "Real game database absent.");
        using var db = new GameDatabase(path); db.Open(); var service = new CraftService(db, new MistModules.Items.Services.ItemService(db));
        var first = service.SearchEquipment(""); Assert.NotEmpty(first); Assert.True(first.Count <= 500);
        Assert.All(first.Where(row => row.IsEquipment), row => Assert.True(row.SlotCost > 0));
        var next = service.SearchEquipment("", first.Last().ProductRowId);
        Assert.All(next, row => Assert.True(row.ProductRowId > first.Last().ProductRowId));
        Assert.DoesNotContain(next, row => first.Any(p => p.ProductRowId == row.ProductRowId));
    }
    private sealed class ItemContext : System.Windows.Controls.UserControl, MistModules.Contracts.IItemContextContent
    {
        public long? SelectedItemId { get; private set; }
        public event Action<long>? ItemActivated;
        public void Select(long id) { SelectedItemId = id; SelectedItemChanged?.Invoke(id); }
        public void Activate(long id) { Select(id); ItemActivated?.Invoke(id); }
        public bool DetailsVisible => false;
        public event Action<long?>? SelectedItemChanged;
        public event Action<bool>? DetailsVisibilityChanged { add { } remove { } }
        public string CaptureState() => "{}";
        public void RestoreState(string state) { }
        public bool CanClose() => true;
    }
    [SkippableFact]
    public void EditorConstructsLaysOutAndRestoresMaterialDraftsWithoutWritingGameData()
    {
        var path = Path.Combine(ProjectTestHelper.RepoRoot, "MistBin", "Mist_game_data", "db", "mist_compact.sqlite3");
        Skip.IfNot(File.Exists(path), "Real game database absent.");
        Exception? failure = null;
        WpfTestHost.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(_root);
                var snapshot = Path.Combine(_root, "game-snapshot.sqlite3");
                using (var source = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly }.ToString()))
                using (var destination = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={snapshot}"))
                { source.Open(); destination.Open(); source.BackupDatabase(destination); }
                using var db = new GameDatabase(snapshot); db.Open(); var service = new CraftService(db, new MistModules.Items.Services.ItemService(db));
                var catalog = service.GetCategories(ensureIndexes: false);
                var equipment = service.SearchEquipment("", categories: new CraftCategoryFilter(A: 1));
                Assert.NotEmpty(equipment);
                using (var connection = db.OpenConnection())
                using (var query = connection.CreateCommand())
                {
                    query.CommandText = "SELECT p.id,i.id FROM craft_products p JOIN crafts c ON c.id=p.craft_id JOIN items i ON i.id=p.item_id " + CraftCategoryJoinsForTest + " WHERE cat_a.id=1 AND NOT EXISTS (SELECT 1 FROM item_armors a WHERE a.item_id=i.id) AND NOT EXISTS (SELECT 1 FROM item_weapons w WHERE w.item_id=i.id) AND NOT EXISTS (SELECT 1 FROM item_accessories a WHERE a.item_id=i.id) LIMIT 1";
                    using var reader = query.ExecuteReader(); Assert.True(reader.Read());
                    var output = reader.GetInt64(0); var itemId = reader.GetInt64(1);
                    var match = service.SearchEquipment(itemId.ToString()).Single(p => p.ProductRowId == output);
                    Assert.False(match.IsEquipment);
                    Assert.Contains(service.SearchEquipment(itemId.ToString(), slotId: -1), p => p.ProductRowId == output);
                    Assert.DoesNotContain(service.SearchEquipment(itemId.ToString(), slotId: 3), p => p.ProductRowId == output);
                }
                using (var connection = db.OpenConnection())
                using (var query = connection.CreateCommand())
                {
                    query.CommandText = "SELECT p.id,a.item_id FROM craft_products p JOIN crafts c ON c.id=p.craft_id JOIN item_armors a ON a.item_id=p.item_id " + CraftCategoryJoinsForTest + " WHERE cat_a.id IS NULL OR cat_a.id<>1 LIMIT 1";
                    using var reader = query.ExecuteReader(); Assert.True(reader.Read());
                    var output = reader.GetInt64(0); var itemId = reader.GetInt64(1);
                    Assert.Contains(service.SearchEquipment(itemId.ToString()), p => p.ProductRowId == output && p.IsEquipment);
                    Assert.DoesNotContain(service.SearchEquipment(itemId.ToString(), categories: new CraftCategoryFilter(A: 1)), p => p.ProductRowId == output);
                }
                var chosen = equipment.First();
                using (var connection = db.OpenConnection())
                using (var query = connection.CreateCommand())
                {
                    query.CommandText = "SELECT b.id,c.id,d.id FROM crafts r LEFT JOIN craft_d_categories d ON d.id=r.craft_d_category_id LEFT JOIN craft_c_categories c ON c.id=COALESCE(d.craft_c_category_id,NULLIF(r.craft_c_category_id,0)) LEFT JOIN craft_b_categories b ON b.id=c.craft_b_category_id WHERE r.id=$id";
                    query.Parameters.AddWithValue("$id", chosen.CraftId);
                    using var reader = query.ExecuteReader(); Assert.True(reader.Read());
                    var filter = new CraftCategoryFilter(1, reader.IsDBNull(0) ? -1 : reader.GetInt64(0), reader.IsDBNull(1) ? -1 : reader.GetInt64(1), reader.IsDBNull(2) ? -1 : reader.GetInt64(2));
                    Assert.Contains(service.SearchEquipment(chosen.ItemId.ToString(), categories: filter), p => p.ProductRowId == chosen.ProductRowId);
                    var option = new CraftCategoryFilter(A: 2);
                    Assert.DoesNotContain(service.SearchEquipment("", categories: option), p => p.ProductRowId == chosen.ProductRowId);
                }
                var product = service.SearchEquipment("").First(); var original = service.Load(product.CraftId);
                var records = original.Records.Select(r => r.Table == "craft_materials"
                    ? r with { Values = new(r.Values) { ["amount"] = 7L } } : r).ToList();
                var draft = new MistModules.Crafts.Layout.EquipmentCraftingView.Draft(product, original, records);
                var workspace = new MistModules.Crafts.Layout.EquipmentCraftingView.Workspace("{}", "", [draft], [], product.CraftId, 2, 0, 0, EquipmentSlot: 3);
                var rendering = Environment.GetEnvironmentVariable("MIST_EQUIPMENT_RENDER") == "1";
                var view = new MistModules.Crafts.Layout.EquipmentCraftingView(service, new ItemContext(), _ => null,
                    new EquipmentCraftSetStore(Path.Combine(_root, "editor.sqlite3")));
                view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary { Source = new Uri("/MistApp;component/Themes/DarkTheme.xaml", UriKind.Relative) });
                view.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Theme.Background");
                view.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "Theme.Text");
                System.Windows.Window? renderHost = null;
                if (rendering)
                {
                    renderHost = new System.Windows.Window { Content = view, Width = 1395, Height = 760, WindowStyle = System.Windows.WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000 };
                    renderHost.Show();
                }
                var reviewFolder = Path.Combine(ProjectTestHelper.RepoRoot, "artifacts", "equipment-ui-review");
                Directory.CreateDirectory(reviewFolder);
                void Render(string name, System.Windows.FrameworkElement? target = null)
                {
                    var rendered = target ?? view;
                    rendered.Measure(new System.Windows.Size(1395, 760)); rendered.Arrange(new System.Windows.Rect(0, 0, 1395, 760)); rendered.UpdateLayout();
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(1395, 760, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
                    bitmap.Render(rendered); var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var output = File.Create(Path.Combine(reviewFolder, name + ".png")); encoder.Save(output);
                }
                if (rendering) Render("empty");
                view.RestoreState(System.Text.Json.JsonSerializer.Serialize(workspace));
                if (rendering) Render("recipe");
                view.Measure(new System.Windows.Size(1550, 850)); view.Arrange(new System.Windows.Rect(0, 0, 1550, 850)); view.UpdateLayout();
                IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject parent)
                {
                    for (var n = 0; n < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); n++)
                    {
                        var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, n); yield return child;
                        foreach (var nested in Descendants(child)) yield return nested;
                    }
                }
                var searchInput = Descendants(view).OfType<System.Windows.Controls.TextBox>().First(t => t.ToolTip as string == "Item name, item ID or recipe ID");
                Assert.Equal(30, searchInput.Height); Assert.False(searchInput.AcceptsReturn);
                Assert.Equal(System.Windows.TextWrapping.NoWrap, searchInput.TextWrapping);
                var recipeGrid = Descendants(view).OfType<System.Windows.Controls.DataGrid>().Single(g => g.Columns.Any(c => c.Header as string == "Item ID"));
                Assert.IsType<System.Windows.Controls.DataGridTemplateColumn>(recipeGrid.Columns[0]);
                Assert.DoesNotContain(recipeGrid.Columns, c => c.Header as string == "Grade");
                Assert.Equal(40, recipeGrid.RowHeight);
                var quantity = Descendants(view).OfType<System.Windows.Controls.TextBox>().First(t => t.DataContext is MistModules.Crafts.Layout.EquipmentCraftingView.Material);
                quantity.Text = "9";
                var changed = System.Text.Json.JsonSerializer.Deserialize<MistModules.Crafts.Layout.EquipmentCraftingView.Workspace>(view.CaptureState())!;
                Assert.Contains(changed.Drafts.Single().Records, r => r.Table == "craft_materials" && CraftField.Format(r.Values["amount"]) == "9");
                quantity.Text = "0";
                Assert.Throws<InvalidOperationException>(() => view.CaptureState());
                quantity.Text = "7";
                var saved = System.Text.Json.JsonSerializer.Deserialize<MistModules.Crafts.Layout.EquipmentCraftingView.Workspace>(view.CaptureState())!;
                Assert.Equal(product.CraftId, saved.Current);
                Assert.Equal(3, saved.EquipmentSlot);
                Assert.True(CraftService.SameSnapshot(original with { Records = records }, original with { Records = Assert.Single(saved.Drafts).Records }));
                Assert.True(CraftService.SameSnapshot(original, service.Load(product.CraftId)));
                var armour = new List<EquipmentCraftRow>();
                foreach (var slotId in new[] { 3, 1, 4, 5, 6, 7, 8 })
                {
                    using var c = db.OpenConnection(); using var q = c.CreateCommand();
                    q.CommandText = "SELECT a.item_id FROM item_armors a JOIN craft_products p ON p.item_id=a.item_id WHERE a.slot_type_id=$slot AND ($type IS NULL OR a.type_id=$type) ORDER BY p.id LIMIT 1";
                    q.Parameters.AddWithValue("$slot", slotId); q.Parameters.AddWithValue("$type", (object?)armour.FirstOrDefault()?.ArmorType ?? DBNull.Value);
                    if (q.ExecuteScalar() is long itemId)
                    {
                        var recipe = service.SearchEquipment(itemId.ToString()).First(p => p.ItemId == itemId); armour.Add(recipe);
                    }
                }
                var chest = armour.FirstOrDefault(p => p.Slot == "chest");
                Assert.NotNull(chest);
                Assert.Contains(service.GetEquipmentSlotFilters(), s => s.Id == 3);
                Assert.Contains(service.SearchEquipment(chest.ItemId.ToString(), slotId: 3), p => p.ProductRowId == chest.ProductRowId);
                Assert.DoesNotContain(service.SearchEquipment(chest.ItemId.ToString(), slotId: 1), p => p.ProductRowId == chest.ProductRowId);
                if (chest is not null)
                {
                    var setStore = new EquipmentCraftSetStore(Path.Combine(_root, "sets-editor.sqlite3"));
                    var set = setStore.Create("Review armour set");
                    foreach (var member in armour.Where(p => p.ArmorType == chest.ArmorType && new[] { "head", "chest", "waist", "legs", "hands", "feet", "arms" }.Contains(p.Slot)).GroupBy(p => p.Slot).Select(g => g.First()))
                        setStore.AddItem(set.Id,member.ItemId);
                    var detail = service.Load(chest.CraftId);
                    var setState = workspace with { Drafts = [new(chest, detail, detail.Records)], SetId = set.Id, Current = chest.CraftId };
                    var setItemContext = new ItemContext();
                    view = new MistModules.Crafts.Layout.EquipmentCraftingView(service, setItemContext, _ => null, setStore);
                    view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary { Source = new Uri("/MistApp;component/Themes/DarkTheme.xaml", UriKind.Relative) });
                view.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Theme.Background");
                    view.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "Theme.Text");
                    if (renderHost is not null) renderHost.Content = view;
                    view.RestoreState(System.Text.Json.JsonSerializer.Serialize(setState));
                    view.Measure(new System.Windows.Size(1395, 760)); view.Arrange(new System.Windows.Rect(0, 0, 1395, 760)); view.UpdateLayout();
                    var navigation = Descendants(view).OfType<System.Windows.Controls.TabControl>().First(t => t.Items.OfType<System.Windows.Controls.TabItem>().Any(i => i.Header as string == "Armour sets")); navigation.SelectedIndex = 1;
                    view.Measure(new System.Windows.Size(1395, 760)); view.Arrange(new System.Windows.Rect(0, 0, 1395, 760)); view.UpdateLayout();
                    if (rendering) Render("set");
                    var setResults = Descendants(view).OfType<System.Windows.Controls.ListBox>().First(l => l.DisplayMemberPath == "Name" && l.ItemsSource is System.Collections.ObjectModel.ObservableCollection<EquipmentSet>);
                    setResults.SelectedItem = setResults.Items.Cast<EquipmentSet>().First(s => s.Id == set.Id); view.UpdateLayout();
                    Assert.Empty(System.Text.Json.JsonSerializer.Deserialize<MistModules.Crafts.Layout.EquipmentCraftingView.Workspace>(view.CaptureState())!.Boards!);
                    var mini = Descendants(view).OfType<System.Windows.Controls.DataGrid>().Single(g => g.Columns.Any(c => c.Header as string == "iLvl"));
                    Assert.Equal(setStore.LoadItems(set.Id).Count, mini.Items.Count);
                    Assert.All(mini.Items.Cast<MistModules.Crafts.Layout.EquipmentCraftingView.SetPreviewRow>(), item => Assert.False(string.IsNullOrWhiteSpace(item.Name)));
                    if (rendering) Render("set-preview");
                    var openSet = Descendants(view).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "Open set");
                    Assert.True(openSet.IsEnabled); openSet.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); view.UpdateLayout();
                    Assert.Single(System.Text.Json.JsonSerializer.Deserialize<MistModules.Crafts.Layout.EquipmentCraftingView.Workspace>(view.CaptureState())!.Boards!);
                    var workspaceTab = Descendants(view).OfType<System.Windows.Controls.TabItem>().First(t => t.Tag is long id && id == set.Id);
                    var openBoard = (MistModules.Crafts.Layout.EquipmentSetEditor)workspaceTab.Content;
                    var resize = Descendants(view).OfType<System.Windows.Controls.GridSplitter>().First(g => g.Margin.Top == 32);
                    ((System.Windows.Controls.Grid)resize.Parent).ColumnDefinitions[0].Width = new System.Windows.GridLength(380); view.UpdateLayout();
                    Assert.Equal(392, view.WorkspaceHeaderInset.Left, 1);
                    var tabX = workspaceTab.TranslatePoint(new System.Windows.Point(), view).X;
                    var contentWidth = openBoard.ActualWidth;
                    if (rendering) Render("set-workspace-expanded");
                    var toggle = Descendants(view).OfType<System.Windows.Controls.Button>().First(b => b.ToolTip as string == "Hide search");
                    toggle.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); view.UpdateLayout();
                    Assert.Equal(tabX, workspaceTab.TranslatePoint(new System.Windows.Point(), view).X, 1);
                    Assert.Equal(0, view.WorkspaceContentInset.Left); Assert.True(openBoard.ActualWidth > contentWidth + 300);
                    Assert.Equal(System.Windows.Visibility.Visible, navigation.Visibility);
                    Assert.Equal(System.Windows.Visibility.Collapsed, view.NavigatorContentVisibility);
                    Assert.Contains(navigation.Items.OfType<System.Windows.Controls.TabItem>(), tab => tab.Header as string == "Items");
                    if (rendering) Render("set-workspace-hidden");
                    toggle.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); view.UpdateLayout();
                    var headTarget = openBoard.Capture().Entries.First(e => e.Slot.Slot == "head");
                    var beforeCounts = openBoard.Capture().Entries.ToDictionary(e => e.RecipeKey, e => e.Records.Count(r => r.Table == "craft_materials"));
                    openBoard.SelectItem(headTarget.Slot.ItemId);
                    navigation.SelectedItem = navigation.Items.OfType<System.Windows.Controls.TabItem>().First(tab => tab.Header as string == "Items"); view.UpdateLayout();
                    var selectedMaterial = long.Parse(CraftField.Format(records.First(r => r.Table == "craft_materials").Values["item_id"]));
                    setItemContext.Activate(selectedMaterial); view.UpdateLayout();
                    Assert.Equal(beforeCounts[headTarget.RecipeKey] + 1, openBoard.Capture().Entries.Single(e => e.RecipeKey == headTarget.RecipeKey).Records.Count(r => r.Table == "craft_materials"));
                    foreach (var entry in openBoard.Capture().Entries.Where(e => e.RecipeKey != headTarget.RecipeKey)) Assert.Equal(beforeCounts[entry.RecipeKey], entry.Records.Count(r => r.Table == "craft_materials"));
                    var addSelected = Descendants(view).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "Add material");
                    Assert.True(addSelected.IsEnabled); addSelected.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    Assert.Equal(beforeCounts[headTarget.RecipeKey] + 2, openBoard.Capture().Entries.Single(e => e.RecipeKey == headTarget.RecipeKey).Records.Count(r => r.Table == "craft_materials"));
                }
                var boardStore = new EquipmentCraftSetStore(Path.Combine(_root, "new-recipe-sets.sqlite3"));
                var boardSet = boardStore.Create("New recipe board");
                boardStore.AddItem(boardSet.Id,60000);
                boardStore.AddItem(boardSet.Id,60001);
                boardStore.AddItem(boardSet.Id,60006);
                Action<long>? pick = null;
                var board = new MistModules.Crafts.Layout.EquipmentSetEditor(boardSet, boardStore, service, _ => null, (_, callback) => pick = callback);
                if(rendering) renderHost!.Content=board;
                board.Measure(new System.Windows.Size(1200, 900)); board.Arrange(new System.Windows.Rect(0, 0, 1200, 900)); board.UpdateLayout();
                Assert.Equal(3, board.Capture().Entries.Count);
                Assert.All(board.Capture().Entries, entry => { Assert.True(entry.Original.IsNew); Assert.DoesNotContain(entry.Records, r => r.Table == "craft_materials"); });
                var materialId = long.Parse(CraftField.Format(records.First(r => r.Table == "craft_materials").Values["item_id"]));
                var addMaterial = Descendants(board).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "+ Material" && b.DataContext is long item && item == 60000);
                addMaterial.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Assert.NotNull(pick); pick!(materialId);
                board.UpdateLayout(); Assert.True(board.HasChanges);
                var revertNew = Descendants(board).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "Revert" && b.DataContext is long item && item == 60000);
                revertNew.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); board.UpdateLayout();
                Assert.False(board.HasChanges); Assert.Contains(60000L,boardStore.LoadItems(boardSet.Id));
                Assert.DoesNotContain(service.SearchEquipment("60000"), p => p.ItemId == 60000);
                addMaterial = Descendants(board).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "+ Material" && b.DataContext is long item && item == 60000);
                addMaterial.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); pick!(materialId); board.UpdateLayout();
                if (rendering) { board.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "Theme.Text"); renderHost!.Content = board; Render("set-board", board); }

                var serializedBoard = System.Text.Json.JsonSerializer.Serialize(board.Capture());
                var restoredBoard = new MistModules.Crafts.Layout.EquipmentSetEditor(boardSet, boardStore, service, _ => null, (_, _) => { }, System.Text.Json.JsonSerializer.Deserialize<MistModules.Crafts.Layout.EquipmentSetEditor.SavedBoard>(serializedBoard));
                Assert.True(restoredBoard.HasChanges);
                Assert.Single(restoredBoard.Capture().Entries.Single(e => e.Slot.ItemId == 60000).Records, r => r.Table == "craft_materials");
                var applyNew = Descendants(board).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "Apply" && b.DataContext is long item && item == 60000);
                Assert.True(applyNew.IsEnabled); applyNew.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                var linked = Assert.Single(service.GetItemRecipes(60000));
                Assert.Contains(service.Load(linked.CraftId).Records, r => r.Table == "craft_products" && CraftField.Format(r.Values["item_id"]) == "60000");
                Assert.False(board.HasChanges);
                board.AddCraft(60000); board.UpdateLayout();
                var newRecipe = board.Capture().Entries.Last(e => e.Slot.ItemId == 60000);
                var newCraft = Assert.Single(newRecipe.Records, r => r.Table == "crafts");
                Assert.Equal("1000", CraftField.Format(newCraft.Values["cast_delay"]));
                Assert.Equal("0", CraftField.Format(newCraft.Values["skill_id"]));
                Assert.Equal("0", CraftField.Format(newCraft.Values["cost"]));
                Assert.Equal("t", CraftField.Format(newCraft.Values["enable"]));
                var newProduct = Assert.Single(newRecipe.Records, r => r.Table == "craft_products");
                Assert.Equal("60000", CraftField.Format(newProduct.Values["item_id"]));
                Assert.Equal("1", CraftField.Format(newProduct.Values["amount"]));
                Assert.Equal("100", CraftField.Format(newProduct.Values["rate"]));
                Assert.Equal(2,board.Capture().Entries.Count(e=>e.Slot.ItemId==60000));
                if(rendering) { renderHost!.Content=board; Render("item-craft-tabs",board); }
                board.SelectItem(60000); board.AddMaterialToSelected(materialId); board.UpdateLayout();
                var secondApply=Descendants(board).OfType<System.Windows.Controls.Button>().First(b=>b.Content as string=="Apply" && b.DataContext is long id && id==60000);
                secondApply.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Assert.Equal(2,service.GetItemRecipes(60000).Count);
                var created = service.Load(service.GetItemRecipes(60000).Max(p => p.CraftId));
                var savedProduct = Assert.Single(created.Records, r => r.Table == "craft_products");
                var firstProduct=Assert.Single(service.Load(linked.CraftId).Records,r=>r.Table=="craft_products");
                Assert.NotEqual(CraftField.Format(firstProduct.Values["id"]),CraftField.Format(savedProduct.Values["id"]));
                Assert.Equal("1",CraftField.Format(firstProduct.Values["amount"]));
                Assert.Equal(created.Id.ToString(), CraftField.Format(savedProduct.Values["craft_id"]));
                Assert.Equal("60000", CraftField.Format(savedProduct.Values["item_id"]));
                Assert.Equal("1", CraftField.Format(savedProduct.Values["amount"]));
                Assert.Equal("100", CraftField.Format(savedProduct.Values["rate"]));
                var reopenedBoard=new MistModules.Crafts.Layout.EquipmentSetEditor(boardSet,boardStore,service,_=>null,(_,_)=>{});
                Assert.Equal(2,reopenedBoard.Capture().Entries.Count(e=>e.Slot.ItemId==60000));
                Assert.Equal(3,boardStore.LoadItems(boardSet.Id).Count);
                board.AddCraft(60000); board.UpdateLayout();
                var emptyApply = Descendants(board).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "Apply" && b.DataContext is long id && id == 60000);
                Assert.True(emptyApply.IsEnabled);
                var feeBox = Descendants(board).OfType<System.Windows.Controls.TextBox>().First(t => t.ToolTip as string == "Craft fee in gold. Saved in the database as copper." && t.DataContext is long id && id == 60000);
                feeBox.Text = "0.0001";
                var enabledBox = Descendants(board).OfType<System.Windows.Controls.CheckBox>().First(c => c.Content as string == "Enabled" && c.DataContext is long id && id == 60000);
                enabledBox.IsChecked = false; enabledBox.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); board.UpdateLayout();
                var categoryChoice = service.GetRecipeCategories().First(c => c.D is not null);
                var categoryPath = service.GetRecipeCategoryPaths().First(p => p.D == categoryChoice.D);
                Exception? pickerFailure = null;
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
                {
                    var dialog = System.Windows.PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>()
                        .Select(s => s.RootVisual).OfType<System.Windows.Window>().First(w => w.Title == "Edit recipe categories");
                    try
                    {
                        for (int level = 0; level < 4; level++)
                        {
                            var categoryLevel = "ABCD"[level];
                            var id = categoryPath.At(level);
                            var query = Assert.Single(Descendants(dialog).OfType<System.Windows.Controls.TextBox>(), box => box.Name == $"Category{categoryLevel}Search");
                            query.Text = id!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        }
                        // Refresh the ID searches before selecting from the virtualised lists.
                        Descendants(dialog).OfType<System.Windows.Controls.Button>()
                            .First(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "CategoryEditorSelectAllProfessions").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        for (int level = 0; level < 4; level++)
                        {
                            var categoryLevel = "ABCD"[level];
                            var id = categoryPath.At(level);
                            var list = Assert.Single(Descendants(dialog).OfType<System.Windows.Controls.ListBox>(), view => view.Name == $"Category{categoryLevel}Results");
                            var row = Assert.Single(list.Items.Cast<MistModules.Crafts.Layout.CategoryEditorRow>(), candidate => candidate.Id == id);
                            list.SelectedItem = row;
                        }
                        foreach(var controlId in new[]{"CategoryEditorUseCategory","CategoryEditorApply","CategoryEditorClose"})
                            Descendants(dialog).OfType<System.Windows.Controls.Button>()
                            .First(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)==controlId)
                            .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    }
                    catch (Exception ex) { pickerFailure = ex; dialog.Close(); }
                }));
                Descendants(board).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "Edit category" && b.DataContext is long id && id == 60000)
                    .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                if (pickerFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(pickerFailure).Throw();
                board.UpdateLayout();
                emptyApply = Descendants(board).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "Apply" && b.DataContext is long id && id == 60000);
                emptyApply.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Assert.Equal(3, service.GetItemRecipes(60000).Count);
                var emptySaved = service.Load(service.GetItemRecipes(60000).Max(p => p.CraftId));
                Assert.DoesNotContain(emptySaved.Records, r => r.Table == "craft_materials");
                Assert.Single(emptySaved.Records, r => r.Table == "craft_products");
                var emptyCraft = emptySaved.Records.Single(r => r.Table == "crafts");
                Assert.Equal("1", CraftField.Format(emptyCraft.Values["cost"]));
                Assert.Equal("f", CraftField.Format(emptyCraft.Values["enable"]));
                Assert.Equal(categoryChoice.C.ToString(), CraftField.Format(emptyCraft.Values["craft_c_category_id"]));
                Assert.Equal(categoryChoice.D.ToString(), CraftField.Format(emptyCraft.Values["craft_d_category_id"]));
                board.UpdateLayout();
                feeBox = Descendants(board).OfType<System.Windows.Controls.TextBox>().First(t => t.ToolTip as string == "Craft fee in gold. Saved in the database as copper." && t.DataContext is long id && id == 60000);
                Assert.Equal("0.0001", feeBox.Text);
                feeBox.Text = "0.01";
                var feeDraft = board.Capture().Entries.Single(e => !e.Original.IsNew && e.Original.Id == emptySaved.Id);
                Assert.Equal("1", CraftField.Format(feeDraft.Original.Records.Single(r => r.Table == "crafts").Values["cost"]));
                Assert.Equal("100", CraftField.Format(feeDraft.Records.Single(r => r.Table == "crafts").Values["cost"]));
                var existingApply = Descendants(board).OfType<System.Windows.Controls.Button>().First(b => b.Content as string == "Apply" && b.DataContext is long id && id == 60000);
                Assert.True(existingApply.IsEnabled); existingApply.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Assert.Equal("100", CraftField.Format(service.Load(emptySaved.Id).Records.Single(r => r.Table == "crafts").Values["cost"]));
                Assert.NotEmpty(service.SearchCraftSkills(""));
                var skillOption = service.SearchCraftSkills("").First();
                Assert.Contains(service.SearchCraftSkills(skillOption.Id.ToString()), s => s.Id == skillOption.Id);
                Assert.Contains(service.GetRecipeSkillInfo(skillOption.Id), r => r.Table == "skills");
                var fastPicker = new MistModules.Items.Layout.ItemsView(new MistModules.Items.Services.ItemService(db), detailsVisible: false, selectionOnly: true);
                var pickerHost = new System.Windows.Window
                {
                    Content = fastPicker, Width = 450, Height = 600,
                    ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000
                };
                try
                {
                    pickerHost.Show();
                    var searchButton = (System.Windows.Controls.Button)fastPicker.FindName("SearchButton");
                    WaitForPicker(() => searchButton.IsEnabled);
                    var fastResults = (System.Windows.Controls.DataGrid)fastPicker.FindName("Results");
                    ((System.Windows.Controls.TextBox)fastPicker.FindName("SearchText")).Text = materialId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    searchButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    WaitForPicker(() => !fastPicker.IsBusy && fastResults.Items.Count == 1);
                    var fastSlot = Assert.Single(fastResults.Items.Cast<object>());
                    fastResults.SelectedItem = fastSlot;
                    Assert.Equal(materialId, fastPicker.SelectedItemId);
                    Assert.False(fastPicker.IsBusy);
                    fastPicker.UpdateLayout();
                    var fastContainer = (System.Windows.Controls.DataGridRow)fastResults.ItemContainerGenerator.ContainerFromItem(fastSlot);
                    Assert.NotNull(fastContainer);
                    long? activatedItem = null;
                    fastPicker.ItemActivated += id => activatedItem = id;
                    fastResults.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.Controls.Control.MouseDoubleClickEvent, Source = fastContainer });
                    Assert.Equal(materialId, activatedItem);
                    Assert.True(((System.Windows.Controls.Button)fastPicker.FindName("PinButton")).IsEnabled);
                }
                finally { pickerHost.Close(); }
                var clone = service.NewCraft(product.CraftId);
                var cloneId = service.Apply(clone, clone.Records);
                var alternatives = service.SearchEquipment(product.ItemId.ToString());
                Assert.Contains(alternatives, r => r.ItemId == product.ItemId && r.CraftId == product.CraftId);
                Assert.Contains(alternatives, r => r.ItemId == product.ItemId && r.CraftId == cloneId);
                renderHost?.Close();
            }
            catch (Exception ex) { failure = ex; }
        }, 45);
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private static void WaitForPicker(Func<bool> condition)
    {
        if (condition()) return;
        var frame = new System.Windows.Threading.DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (condition() || DateTime.UtcNow >= deadline)
                frame.Continue = false;
        };
        timer.Start();
        try { System.Windows.Threading.Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Assert.True(condition(), "The item picker did not finish loading.");
    }

    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
