// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Items.Services;
using MistTests.Helpers;

namespace MistTests.Items;

public sealed class ItemServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistItems_" + Guid.NewGuid());
    private readonly GameDatabase _database;
    private readonly ItemService _service;

    public ItemServiceTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "test.sqlite3");
        CreateDatabase(path);
        _database = new GameDatabase(path);
        _database.Open();
        _service = new ItemService(_database);
    }

    internal static void CreateDatabase(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE items (id INTEGER PRIMARY KEY, name TEXT NOT NULL, impl_id INTEGER NOT NULL,
                category_id INTEGER NOT NULL, level INTEGER NOT NULL, sellable boolean NOT NULL,
                description TEXT, max_stack_size INTEGER NOT NULL DEFAULT 1, icon_id INTEGER DEFAULT 100);
            CREATE TABLE item_weapons (id INTEGER PRIMARY KEY, item_id INTEGER NOT NULL,
                drawn_scale FLOAT NOT NULL, asset_id INTEGER NOT NULL);
            CREATE TABLE localized_texts (id INTEGER PRIMARY KEY, tbl_name TEXT NOT NULL,
                tbl_column_name TEXT NOT NULL, idx INTEGER NOT NULL, en_us TEXT, ko TEXT DEFAULT '');
            CREATE TABLE icons (id INTEGER PRIMARY KEY, filename TEXT NOT NULL);
            INSERT INTO icons VALUES (100,'icon_item_0384.dds');
            CREATE TABLE item_categories (id INTEGER PRIMARY KEY, name TEXT NOT NULL);
            INSERT INTO item_categories VALUES (10,'raw weapons'),(20,'Consumables');
            INSERT INTO items (id,name,impl_id,category_id,level,sellable,description,max_stack_size) VALUES (1,'raw sword',1,10,5,'t',NULL,1),
                (2,'raw potion',0,20,1,'f','description',50), (3,'100%_name',0,20,1,'t','',1);
            INSERT INTO item_weapons VALUES (100,1,1.0,25);
            INSERT INTO localized_texts VALUES (10,'items','name',1,'Iron Sword','sword ko'),
                (11,'items','description',1,'A sturdy sword.',''), (12,'items','name',2,'Healing Potion',''),
                (13,'item_categories','name',10,'Weapons','');
            """;
        command.ExecuteNonQuery();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public void RenameSynchronizesBaseAndEnglish(long id, bool editBase)
    {
        _service.Apply(_service.Load(id), [new(editBase ? "items" : "localized:name",
            editBase ? "name" : "en_us", "Docker's Hood")]);
        var saved = _service.Load(id);
        Assert.Equal("Docker's Hood", saved.Records.Single(r => r.Key == "items").Values["name"]);
        Assert.Equal("Docker's Hood", saved.Records.Single(r => r.Key == "localized:name").Values["en_us"]);
        if (id == 1) Assert.Equal("sword ko", saved.Records.Single(r => r.Key == "localized:name").Values["ko"]);
    }

    [Fact]
    public void NonEnglishEditDoesNotRenameItem()
    {
        _service.Apply(_service.Load(1), [new("localized:name", "ko", "Changed Korean")]);
        var saved = _service.Load(1);
        Assert.Equal("raw sword", saved.Records.Single(r => r.Key == "items").Values["name"]);
        Assert.Equal("Iron Sword", saved.Name);
    }

    [Fact]
    public void ConflictingNamesRollBackAllChanges()
    {
        Assert.Throws<ArgumentException>(() => _service.Apply(_service.Load(1),
            [new("items", "level", "9"), new("items", "name", "Base"), new("localized:name", "en_us", "English")]));
        var saved = _service.Load(1);
        Assert.Equal(5L, saved.Records.Single(r => r.Key == "items").Values["level"]);
        Assert.Equal("raw sword", saved.Records.Single(r => r.Key == "items").Values["name"]);
        Assert.Equal("Iron Sword", saved.Name);
    }

    [Fact]
    public void Search_LocalizedNameIdTypeAndPaging()
    {
        Assert.Equal(1, Assert.Single(_service.Search("Sword", null, 1).Rows).Id);
        Assert.Equal(2, Assert.Single(_service.Search("2", null, 1).Rows).Id);
        Assert.Equal(1, _service.Search("", 1, 1).Total);
        Assert.Equal(2, Assert.Single(_service.Search("", null, 2, 1).Rows).Id);
        Assert.Equal(3, _service.Search("", null, 2, 1).Total);
        Assert.Equal(3, Assert.Single(_service.Search("%_", null, 1).Rows).Id);
        Assert.Empty(_service.Search("' OR 1=1 --", null, 1).Rows);
        Assert.Empty(_service.Search("sword ko", null, 1).Rows);
        Assert.Equal("icon_item_0384.dds", _service.Search("1", null, 1).Rows[0].IconFilename);
        Assert.Contains(_service.Load(1).References!, r => r.Table == "item_categories" && r.Title.Contains("Weapons"));
    }

    [Fact]
    public void CategoriesCursorSearchAndPinnedLookups()
    {
        Assert.Contains(_service.GetCategories(), c => c.Id == 10 && c.Name == "Weapons");
        Assert.Equal(2, _service.Search("", null, 1, categoryId: 20).Total);
        Assert.Empty(_service.Search("", 1, 1, categoryId: 20).Rows);
        var next = _service.Search("", null, 1, pageSize: 1, afterId: 1, includeTotal: false);
        Assert.Equal(2, Assert.Single(next.Rows).Id);
        Assert.Equal(-1, next.Total);
        var pins = _service.GetItemsByIds([2, 1, 2, 999]);
        Assert.Equal(new long[] { 2, 1 }, pins.Select(p => p.Id));
        Assert.Equal("Iron Sword", pins[1].Name);
    }

    [Fact]
    public void FilterCatalog_CountsAllItemsAndConstrainsTheOtherDropdown()
    {
        var catalog = _service.GetFilterCatalog();
        Assert.Equal(3, catalog.Count());
        Assert.Equal(2, catalog.Count(0, 20));
        Assert.Equal(0, catalog.Count(1, 20));
        Assert.Equal(new[] { -1, 1 }, catalog.GetTypes(10).Select(t => t.Id));
        Assert.Equal(new long[] { -1, 20 }, catalog.GetCategories(0).Select(c => c.Id));
        Assert.Contains(catalog.GetCategories(null), c => c.Name == "Weapons (1)");
        Assert.Contains(catalog.GetCategories(0), c => c.Name == "Consumables (2)");
        Assert.Equal(1, _service.GetFilterCatalog("Sword").Count());
        Assert.Equal(1, _service.GetFilterCatalog("%_").Count());
        Assert.Equal(0, _service.GetFilterCatalog("' OR 1=1 --").Count());
    }

    [Fact]
    public void AssetLookup_FollowsSharedArmorDefaultsVariantsAndChainedAssets()
    {
        using (var connection = _database.OpenConnection(readOnly: false))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE item_assets (id INTEGER PRIMARY KEY, path TEXT, more_asset_id INTEGER);
                CREATE TABLE armor_assets (id INTEGER PRIMARY KEY, default_asset_id INTEGER);
                CREATE TABLE item_armor_assets (id INTEGER PRIMARY KEY, armor_asset_id INTEGER, asset_id INTEGER);
                CREATE TABLE item_armors (id INTEGER PRIMARY KEY, item_id INTEGER, asset_id INTEGER, asset2_id INTEGER);
                INSERT INTO item_assets VALUES (25,'objects/hm_cloth252/nu_m_hm_cloth252.cdf',26),
                    (26,'objects/other.cdf',25), (27,'objects/hmXcloth252.cdf',NULL);
                INSERT INTO armor_assets VALUES (50,25),(51,0),(52,27);
                INSERT INTO item_armor_assets VALUES (1,51,25),(2,51,26),(3,51,25);
                INSERT INTO item_armors VALUES (1,2,50,51),(2,3,52,51);
                """;
            command.ExecuteNonQuery();
        }
        var results = _service.Search("HM_CLOTH252", null, 1, assetLookup: true);
        Assert.Equal(3, results.Total);
        Assert.Equal(new long[] { 1, 2, 3 }, results.Rows.Select(r => r.Id));
        Assert.Empty(_service.Search("hm_cloth252", null, 1).Rows);
        Assert.Equal(2, _service.Search("hm_cloth252", null, 1, categoryId: 20, assetLookup: true).Total);
        Assert.Single(_service.Search("hm_cloth252", 1, 1, assetLookup: true).Rows);
        Assert.Equal(2, Assert.Single(_service.Search("hm_cloth252", null, 1, 1,
            afterId: 1, includeTotal: false, assetLookup: true).Rows).Id);
        Assert.Equal(3, _service.GetFilterCatalog("hm_cloth252", assetLookup: true).Count());
        Assert.Equal(3, _service.Search(@"objects\hm_cloth252\nu_m_hm_cloth252.cdf", null, 1, assetLookup: true).Total);
        Assert.Equal(3, _service.Search("other.cdf", null, 1, assetLookup: true).Total);
        Assert.Empty(_service.Search("' OR 1=1 --", null, 1, assetLookup: true).Rows);
        Assert.Empty(_service.Search("%_", null, 1, assetLookup: true).Rows);
        Assert.Empty(_service.Search("", null, 1, assetLookup: true).Rows);
        using (var connection = _database.OpenConnection(readOnly: false))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                UPDATE items SET impl_id=2 WHERE id=2;
                WITH RECURSIVE ids(n) AS (SELECT 30 UNION ALL SELECT n+1 FROM ids WHERE n<54)
                INSERT INTO item_assets SELECT n,'objects/variants/variant_' || n || '.cdf',NULL FROM ids;
                INSERT INTO item_armor_assets SELECT id+100,51,id FROM item_assets WHERE id>=30;
                INSERT INTO item_armor_assets VALUES (999,51,999);
                UPDATE item_assets SET path='objects\windows.cdf' WHERE id=26;
                """;
            command.ExecuteNonQuery();
        }
        var detail = _service.Load(2);
        var summary = Assert.IsType<ItemAssetSummary>(detail.Assets);
        Assert.Equal(new long[] { 50, 51 }, summary.ArmorAssetIds);
        Assert.Equal(28, summary.Assets.Count);
        Assert.Equal(summary.Assets.Count, summary.Assets.Select(a => a.Id).Distinct().Count());
        Assert.Contains(summary.Assets, a => a.Id == 25 && a.Filename == "nu_m_hm_cloth252.cdf");
        Assert.Contains(summary.Assets, a => a.Id == 26 && a.Filename == "windows.cdf");
        Assert.Contains(summary.Assets, a => a.Id == 999 && a.Filename == "(missing asset)");
        Assert.All(summary.Assets, a => { Assert.DoesNotContain("/", a.Filename); Assert.DoesNotContain("\\", a.Filename); });
        Assert.DoesNotContain(detail.References!, r => r.Table is "item_armor_assets" or "item_assets" or "armor_assets");
        var weaponAssets = _service.Load(1).Assets!;
        Assert.Empty(weaponAssets.ArmorAssetIds);
        Assert.Equal(new long[] { 25, 26 }, weaponAssets.Assets.Select(a => a.Id));

    }

    [SkippableFact]
    public void RealDatabase_AssetLookupFindsCloth252Items()
    {
        var path = Path.Combine(ProjectTestHelper.RepoRoot, "MistBin", "Mist_game_data", "db", "mist_compact.sqlite3");
        Skip.IfNot(File.Exists(path), "Real game database is absent.");
        using var database = new GameDatabase(path);
        database.Open();
        var service = new ItemService(database);
        var result = service.Search("hm_cloth252", null, 1, assetLookup: true);
        Assert.NotEmpty(result.Rows);
        Assert.Equal(result.Rows.Count, result.Rows.Select(r => r.Id).Distinct().Count());
        Assert.Equal(result.Total, service.GetFilterCatalog("hm_cloth252", assetLookup: true).Count());
        foreach (var row in result.Rows)
        {
            var detail = service.Load(row.Id);
            Assert.NotEmpty(detail.Assets!.ArmorAssetIds);
            Assert.Contains(detail.Assets.Assets, a => a.Filename.Contains("hm_cloth252", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(detail.Assets.Assets.Count, detail.Assets.Assets.Select(a => a.Id).Distinct().Count());
            Assert.DoesNotContain(detail.References!, r => r.Table == "item_armor_assets");
        }
    }

    [Fact]
    public void Apply_BaseSideAndLocalizationAreSavedTogether()
    {
        var detail = _service.Load(1);
        _service.Apply(detail, [new("items", "level", "9"), new("items", "sellable", "false"),
            new("item_weapons", "drawn_scale", "1.25"), new("localized:name", "en_us", "Mist Sword")]);
        var saved = _service.Load(1);
        Assert.Equal("Mist Sword", saved.Name);
        Assert.Equal(9L, saved.Records[0].Values["level"]);
        Assert.Equal("f", saved.Records[0].Values["sellable"]);
        Assert.Equal(1.25, saved.Records.Single(r => r.Key == "item_weapons").Values["drawn_scale"]);
    }

    [Fact]
    public void Apply_InvalidSideValueRollsBackEarlierBaseUpdate()
    {
        Assert.Throws<ArgumentException>(() => _service.Apply(_service.Load(1),
            [new("items", "level", "9"), new("item_weapons", "drawn_scale", "bad")]));
        Assert.Equal(5L, _service.Load(1).Records[0].Values["level"]);
    }

    [Fact]
    public void Apply_RejectsConcurrentChangesAndIdentityChanges()
    {
        var first = _service.Load(1);
        var second = _service.Load(1);
        _service.Apply(first, [new("items", "level", "7")]);
        Assert.Throws<InvalidOperationException>(() => _service.Apply(second, [new("items", "level", "8")]));
        Assert.Throws<InvalidOperationException>(() => _service.Apply(_service.Load(1), [new("items", "id", "9")]));
        Assert.Throws<InvalidOperationException>(() => _service.Apply(_service.Load(1), [new("items", "impl_id", "2")]));
        Assert.Equal(7L, _service.Load(1).Records[0].Values["level"]);
    }

    [Fact]
    public void Apply_NullValidationAndMissingLocalization()
    {
        Assert.Throws<ArgumentException>(() => _service.Apply(_service.Load(2), [new("items", "level", null)]));
        _service.Apply(_service.Load(2), [new("items", "description", null),
            new("localized:description", "en_us", "Heals you.")]);
        var saved = _service.Load(2);
        Assert.Null(saved.Records[0].Values["description"]);
        Assert.True(saved.Records.Single(r => r.Key == "localized:description").Exists);
        Assert.Equal("Heals you.", saved.Records.Single(r => r.Key == "localized:description").Values["en_us"]);
    }

    [Fact]
    public void Queries_RespectDatabaseCloseAndReopen()
    {
        _database.Close();
        Assert.Throws<InvalidOperationException>(() => _service.Search("", null, 1));
        _database.Open();
        Assert.Equal(3, _service.Search("", null, 1).Total);
    }

    [SkippableFact]
    public void RealDatabase_SearchAndWeaponDetailsAreReadable()
    {
        var path = Path.Combine(ProjectTestHelper.RepoRoot, "MistBin", "Mist_game_data", "db", "mist_compact.sqlite3");
        Skip.IfNot(File.Exists(path), "Real game database is absent.");
        using var database = new GameDatabase(path);
        database.Open();
        var service = new ItemService(database);
        var page = service.Search("", 1, 1);
        Assert.True(page.Total > 1000);
        Assert.Equal(500, page.Rows.Count);
        var detail = service.Load(page.Rows[0].Id);
        Assert.Contains(detail.Records, r => r.Table == "item_weapons");
        Assert.Contains(detail.Records, r => r.Key == "localized:name");
    }

    public void Dispose()
    {
        _database.Dispose();
        Directory.Delete(_folder, true);
    }
}
