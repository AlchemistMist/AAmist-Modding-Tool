// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Npcs.Services;
using MistModules.Vendors.Services;
using MistTests.Items;
using MistTests.Helpers;

namespace MistTests.Vendors;

public sealed class VendorsServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistVendors_" + Guid.NewGuid());
    private readonly GameDatabase _db;
    private readonly VendorsService _service;
    public VendorsServiceTests()
    {
        Directory.CreateDirectory(_folder); var path = Path.Combine(_folder, "vendors.sqlite3"); CreateDatabase(path);
        _db = new(path); _db.Open(); _service = new(_db);
    }
    internal static void CreateDatabase(string path)
    {
        ItemServiceTests.CreateDatabase(path);
        using var c = new SqliteConnection($"Data Source={path};Pooling=False"); c.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE item_prices(id INTEGER PRIMARY KEY,currency_id INTEGER,item_id INTEGER,price INTEGER,refund INTEGER);
            INSERT INTO item_prices VALUES(1,0,1,7392,369),(2,1,1,100,10),(3,2,1,200,20),(4,5,1,300,30),(5,0,2,10000,500);
            CREATE TABLE npcs(id INTEGER PRIMARY KEY,name TEXT NOT NULL,level INTEGER DEFAULT 1,merchant BOOLEAN DEFAULT 'f',npc_ai_param_id INTEGER);
            CREATE TABLE npc_ai_params(id INTEGER PRIMARY KEY,ai_param TEXT);
            CREATE TABLE npc_initial_buffs(id INTEGER PRIMARY KEY,npc_id INTEGER,buff_id INTEGER);
            CREATE TABLE npc_doodad_bindings(id INTEGER PRIMARY KEY,owner_id INTEGER,owner_type TEXT,doodad_id INTEGER);
            CREATE TABLE merchant_packs(id INTEGER PRIMARY KEY,name TEXT NOT NULL,owner_npc_id INTEGER,kind_id INTEGER DEFAULT 0,item_point_id INTEGER DEFAULT 0);
            CREATE TABLE merchants(id INTEGER PRIMARY KEY,npc_id INTEGER,merchant_pack_id INTEGER);
            CREATE TABLE merchant_goods(id INTEGER PRIMARY KEY,merchant_pack_id INTEGER NOT NULL,item_id INTEGER NOT NULL,
                grade_id INTEGER DEFAULT 0,enable BOOLEAN DEFAULT 't',view_order INTEGER DEFAULT 0,cost INTEGER DEFAULT 0,
                purchase_type_id INTEGER DEFAULT 1,purchase_limit INTEGER DEFAULT 0);
            INSERT INTO npcs VALUES(1,'raw smith',20,'t',7),(2,'raw alchemist',10,'t',NULL);
            INSERT INTO npc_ai_params VALUES(7,'alertDuration = 0');
            INSERT INTO npc_initial_buffs VALUES(1,1,10),(2,2,20);
            INSERT INTO npc_doodad_bindings VALUES(1,1,'Npc',99),(2,1,'Doodad',88);
            INSERT INTO merchant_packs(id,name,owner_npc_id) VALUES(1,'npc.1',1),(2,'100%_shop',2);
            INSERT INTO merchants VALUES(1,1,1),(2,2,1);
            INSERT INTO merchant_goods VALUES(10,1,1,0,'t',0,100,1,0),(11,1,1,0,'t',1,200,1,0),(12,2,2,0,'f',0,300,1,5);
            INSERT INTO localized_texts(id,tbl_name,tbl_column_name,idx,en_us) VALUES(100,'npcs','name',1,'Mist Smith'),(101,'merchant_packs','name',1,'Weapon Shop');
            WITH RECURSIVE n(id) AS (SELECT 100 UNION ALL SELECT id+1 FROM n WHERE id<1104)
                INSERT INTO merchant_packs(id,name) SELECT id,'Shop ' || id FROM n;
            WITH RECURSIVE n(id) AS (SELECT 100 UNION ALL SELECT id+1 FROM n WHERE id<304)
                INSERT INTO npcs(id,name) SELECT id,'NPC ' || id FROM n;
            """;
        cmd.ExecuteNonQuery();
    }
    private static EntityRecord Change(EntityRecord row, string field, object value) => row with
    { Values = row.Values.ToDictionary(v => v.Key, v => v.Key == field ? value : v.Value) };
    [Fact]
    public void SearchFindsPackNpcAndStockWithoutDuplicateResultsOrWildcardInjection()
    {
        foreach (var query in new[] { "Weapon Shop", "Mist Smith", "Iron Sword", "npc.1" })
            Assert.Equal(1, Assert.Single(_service.Search(query).Rows).Id);
        Assert.Equal(2, Assert.Single(_service.Search("%_").Rows).Id);
        Assert.Empty(_service.Search("' OR 1=1 --").Rows);
        var first = _service.Search(""); var next = _service.Search("", first.Rows[^1].Id, false);
        var last = _service.Search("", next.Rows[^1].Id, false);
        Assert.Equal(500, first.Rows.Count); Assert.Equal(500, next.Rows.Count); Assert.Equal(7, last.Rows.Count);
        Assert.Equal(1007, first.Total); Assert.Equal(-1, next.Total);
        Assert.Equal(1007, first.Rows.Concat(next.Rows).Concat(last.Rows).Select(r => r.Id).Distinct().Count());
    }
    [Fact]
    public void VendorSearchDisplaysPackCurrencyIncludingLocalizedItemCurrency()
    {
        using var c = _db.OpenConnection(false); using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE merchant_packs SET kind_id=1 WHERE id=100; UPDATE merchant_packs SET kind_id=3 WHERE id=101; UPDATE merchant_packs SET kind_id=6 WHERE id=102; UPDATE merchant_packs SET kind_id=7,item_point_id=2 WHERE id=103";
        cmd.ExecuteNonQuery();
        var rows = _service.SearchVendors("").Rows;
        Assert.Equal("Gold", rows.Single(r => r.Id == 1).Currency);
        Assert.Equal("Honor", rows.Single(r => r.Id == 100).Currency);
        Assert.Equal("Vocation badges", rows.Single(r => r.Id == 101).Currency);
        Assert.Equal("Contribution points", rows.Single(r => r.Id == 102).Currency);
        Assert.Equal("Healing Potion", rows.Single(r => r.Id == 103).Currency);
    }
    [Fact]
    public void NpcsLoadLocalizedNamesAndTypedRelatedRowsAndSaveStats()
    {
        var service = new NpcsService(_db); var detail = service.Load(1);
        Assert.Equal("Mist Smith", detail.Name);
        Assert.Contains(detail.Records, r => r.Key == "npc_ai_params:7");
        Assert.Contains(detail.Records, r => r.Key == "npc_initial_buffs:1");
        Assert.DoesNotContain(detail.Records, r => r.Key == "npc_doodad_bindings:2" || r.Key == "npc_initial_buffs:2");
        Assert.Equal(207, service.Search("").Total);
        var saved = service.Apply(detail, detail.Records.Select(r => r.Table == "npcs" ? Change(r, "level", 30L) : r).ToList());
        Assert.Equal(30L, saved.Records.Single(r => r.Table == "npcs").Values["level"]);
    }
    [Fact]
    public void SaveEditsPackAndGoodsAddsRemovesAndAllocatesIdsTogether()
    {
        var original = _service.Load(1); var untouched = _service.Load(2);
        var draft = original.Records.Where(r => r.Id != 11 || r.Table != "merchant_goods")
            .Select(r => r.Table == "merchant_goods" ? Change(r, "cost", 500L) : r.Table == "merchant_packs" ? Change(r, "kind_id", 2L) : r).ToList();
        draft.Add(_service.NewGood(original, 2, -1)); draft.Add(_service.NewGood(original, 3, -2));
        var saved = _service.Save(original, draft);
        Assert.Equal(3, saved.Records.Count(r => r.Table == "merchant_goods"));
        Assert.DoesNotContain(saved.Records, r => r.Key == "merchant_goods:11");
        Assert.Equal(500L, saved.Records.Single(r => r.Key == "merchant_goods:10").Values["cost"]);
        Assert.Equal(2L, saved.Records.Single(r => r.Table == "merchant_packs").Values["kind_id"]);
        Assert.Contains(saved.Records, r => r.Key == "merchant_goods:13"); Assert.Contains(saved.Records, r => r.Key == "merchant_goods:14");
        Assert.True(EntityService.SameSnapshot(untouched, _service.Load(2)));
    }
    [Theory]
    [InlineData("item_id", 999)]
    [InlineData("cost", -1)]
    [InlineData("merchant_pack_id", 2)]
    public void InvalidInventoryRollsBackPackEdits(string column, long value)
    {
        var original = _service.Load(1);
        var draft = original.Records.Select(r => r.Table == "merchant_packs" ? Change(r, "kind_id", 3L) : r.Key == "merchant_goods:10" ? Change(r, column, value) : r).ToList();
        Assert.Throws<ArgumentException>(() => _service.Save(original, draft));
        Assert.True(EntityService.SameSnapshot(original, _service.Load(1)));
    }
    [Fact]
    public void StaleDraftAndForgedNewRowCannotOverwriteOtherData()
    {
        var original = _service.Load(1);
        using (var c = _db.OpenConnection(false)) using (var cmd = c.CreateCommand())
        { cmd.CommandText = "UPDATE merchant_goods SET cost=777 WHERE id=10"; cmd.ExecuteNonQuery(); }
        Assert.Throws<InvalidOperationException>(() => _service.Save(original, original.Records));
        var current = _service.Load(1); var draft = current.Records.ToList();
        draft.Add(_service.NewGood(current, 2, -1) with { Table = "npcs" });
        Assert.Throws<ArgumentException>(() => _service.Save(current, draft));
        Assert.True(EntityService.SameSnapshot(current, _service.Load(1)));
    }
    [Fact]
    public void ExistingOrphanOwnerDoesNotPreventInventoryEditing()
    {
        using (var c = _db.OpenConnection(false)) using (var cmd = c.CreateCommand())
        { cmd.CommandText = "UPDATE merchant_packs SET owner_npc_id=999 WHERE id=1"; cmd.ExecuteNonQuery(); }
        var original = _service.Load(1);
        var saved = _service.Save(original, original.Records.Select(r => r.Key == "merchant_goods:10" ? Change(r, "cost", 321L) : r).ToList());
        Assert.Equal(321L, saved.Records.Single(r => r.Key == "merchant_goods:10").Values["cost"]);
        Assert.Equal(999L, saved.Records.Single(r => r.Table == "merchant_packs").Values["owner_npc_id"]);
    }
    [Theory]
    [InlineData("owner_npc_id")]
    [InlineData("item_point_id")]
    public void ChangedPackReferencesMustExist(string column)
    {
        var original = _service.Load(1);
        var draft = original.Records.Select(r => r.Table == "merchant_packs" ? Change(r, column, 999L) : r).ToList();
        Assert.Throws<ArgumentException>(() => _service.Save(original, draft));
        Assert.True(EntityService.SameSnapshot(original, _service.Load(1)));
    }
    [Fact]
    public void BatchedItemNamesKeepLocalizationFallbacksAndMissingItems()
    {
        using (var c = CompactFixture.OpenSeedConnection(_db)) using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO localized_texts(id,tbl_name,tbl_column_name,idx,en_us) VALUES
                    (200,'items','name',1,''),(201,'items','name',1,'Iron Sword'),
                    (202,'items','description',3,'Not an item name');
                """;
            cmd.ExecuteNonQuery();
        }
        var detail = _service.Load(1);
        detail = detail with { Records = detail.Records.Concat(new[] {
            _service.NewGood(detail, 3, -1), _service.NewGood(detail, 999, -2) }).ToList() };
        var names = _service.ItemNames(detail);
        Assert.Equal(3, names.Count);
        Assert.Equal("Iron Sword", names[1]); Assert.Equal("100%_name", names[3]); Assert.Equal("Missing item", names[999]);
        Assert.Empty(_service.ItemNames(detail with { Records = [] }));
    }
    [Fact]
    public void BatchedItemNamesHandleMoreThanOneParameterBatch()
    {
        using (var c = CompactFixture.OpenSeedConnection(_db)) using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                WITH RECURSIVE n(id) AS (SELECT 1000 UNION ALL SELECT id+1 FROM n WHERE id<1504)
                    INSERT INTO items(id,name,impl_id,category_id,level,sellable)
                    SELECT id,'Bulk item ' || id,0,20,1,'t' FROM n;
                """;
            cmd.ExecuteNonQuery();
        }
        var detail = _service.Load(1); var template = _service.NewGood(detail, 1, -1);
        detail = detail with { Records = Enumerable.Range(1000, 505).Select(id => Change(template, "item_id", (long)id)).ToList() };
        var names = _service.ItemNames(detail);
        Assert.Equal(505, names.Count); Assert.Equal("Bulk item 1000", names[1000]); Assert.Equal("Bulk item 1504", names[1504]);
    }
    [Fact]
    public void BatchedNpcNamesDeduplicateOwnerAndMerchantsAndUseRawFallback()
    {
        using (var c = CompactFixture.OpenSeedConnection(_db)) using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO merchants VALUES(3,1,1),(4,999,1);
                INSERT INTO localized_texts(id,tbl_name,tbl_column_name,idx,en_us) VALUES
                    (200,'npcs','name',1,''),(201,'npcs','name',1,'Mist Smith');
                """;
            cmd.ExecuteNonQuery();
        }
        Assert.Equal("NPCs: #1 - Mist Smith, #2 - raw alchemist", _service.NpcNames(1));
        Assert.Equal("No NPC assigned to this pack.", _service.NpcNames(100));
    }
    [Fact]
    public void InventoryMetadataResolvesIconsAndCurrencyPrices()
    {
        var info = _service.ItemInfo(_service.Load(1));
        Assert.Equal("Iron Sword", info[1].Name); Assert.Equal("icon_item_0384.dds", info[1].IconFilename);
        Assert.Equal(7392, info[1].Prices[0]);
        var price = VendorPrice.Resolve(0, 0, 0, info[1], null);
        Assert.Equal("0.7392", price.Amount); Assert.Equal("Gold", price.Currency);
        Assert.Contains("Item price", price.Source);
        Assert.Equal("0.05", VendorPrice.Resolve(0, 0, 500, info[1], null).Amount);
        Assert.Equal("100", VendorPrice.Resolve(1, 0, 0, info[1], null).Amount);
        Assert.Equal("200", VendorPrice.Resolve(3, 0, 0, info[1], null).Amount);
        Assert.Equal("300", VendorPrice.Resolve(6, 0, 0, info[1], null).Amount);
        Assert.Equal("0", VendorPrice.Resolve(7, 2, 0, info[1], "Healing Potion").Amount);
        Assert.Equal("Healing Potion", VendorPrice.Resolve(7, 2, 10, info[1], "Healing Potion").Currency);
        Assert.Equal("No price", VendorPrice.Resolve(0, 0, 0, new("Missing", null, []), null).Amount);
        Assert.Equal("Unavailable", VendorPrice.Resolve(2, 0, 10, info[1], null).Amount);
    }
    [Fact]
    public void NewVendorAndNpcAssignmentSaveTogetherAndEnableMerchant()
    {
        var original = _service.NewVendor();
        var draft = original.Records.ToList(); draft.Add(_service.NewGood(original, 1, -2));
        draft.Add(_service.NewMerchant(original, 100, -3));
        var saved = _service.Save(original, draft);
        Assert.True(saved.Id > 0);
        Assert.Equal(saved.Id, saved.Records.Single(r => r.Table == "merchant_goods").Values["merchant_pack_id"]);
        Assert.Equal(saved.Id, saved.Records.Single(r => r.Table == "merchants").Values["merchant_pack_id"]);
        Assert.Equal(100, Assert.Single(_service.LinkedNpcs(saved)).Id);
        using var c = _db.OpenConnection(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT merchant FROM npcs WHERE id=100"; Assert.Equal("t", cmd.ExecuteScalar());
    }
    [Fact]
    public void ClonePreservesStockAndLocalizationWithoutNpcAssignments()
    {
        var source = _service.Load(1); var clone = _service.NewVendor(1);
        Assert.Equal("Weapon Shop (copy)", clone.Name);
        Assert.DoesNotContain(clone.Records, r => r.Table == "merchants");
        Assert.Equal(0L, clone.Records.Single(r => r.Table == "merchant_packs").Values["owner_npc_id"]);
        var saved = _service.Save(clone, clone.Records);
        Assert.NotEqual(source.Id, saved.Id); Assert.Equal("Weapon Shop (copy)", saved.Name);
        Assert.Equal(2, saved.Records.Count(r => r.Table == "merchant_goods"));
        Assert.All(saved.Records.Where(r => r.Table == "merchant_goods"), r => Assert.True(r.Id > 12));
        Assert.True(EntityService.SameSnapshot(source, _service.Load(1)));
        Assert.Empty(_service.LinkedNpcs(saved));
    }
    [Fact]
    public void InvalidNewPackRollsBackCreationAndNpcChanges()
    {
        var original = _service.NewVendor(); var total = _service.Search("").Total;
        var draft = original.Records.ToList(); draft.Add(_service.NewMerchant(original, 100, -2));
        draft.Add(_service.NewGood(original, 999, -3));
        Assert.Throws<ArgumentException>(() => _service.Save(original, draft));
        Assert.Equal(total, _service.Search("").Total);
        using var c = _db.OpenConnection(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT merchant FROM npcs WHERE id=100"; Assert.Equal("f", cmd.ExecuteScalar());
    }
    [Fact]
    public void NpcAssignmentDraftRejectsDuplicatesMissingNpcsAndConcurrentLinks()
    {
        var original = _service.Load(1); var draft = original.Records.ToList();
        draft.Add(_service.NewMerchant(original, 1, -1));
        Assert.Throws<ArgumentException>(() => _service.Save(original, draft));
        draft[^1] = _service.NewMerchant(original, 999, -1);
        Assert.Throws<ArgumentException>(() => _service.Save(original, draft));
        using (var c = _db.OpenConnection(false)) using (var cmd = c.CreateCommand())
        { cmd.CommandText = "INSERT INTO merchants VALUES(99,100,1)"; cmd.ExecuteNonQuery(); }
        Assert.Throws<InvalidOperationException>(() => _service.Save(original, original.Records));
    }
    public void Dispose() { _db.Dispose(); Directory.Delete(_folder, true); }
}
