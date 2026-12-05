// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Trade.Services;

using MistTests.Helpers;

namespace MistTests.Trade;

public sealed class TradeServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistTrade_" + Guid.NewGuid());
    private readonly GameDatabase _db;
    private readonly TradeService _service;
    public TradeServiceTests()
    {
        Directory.CreateDirectory(_folder); var path = Path.Combine(_folder, "trade.sqlite3"); CreateDatabase(path);
        _db = new(path); _db.Open(); _service = new(_db);
    }
    internal static void CreateDatabase(string path)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False"); c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE localized_texts(id INTEGER PRIMARY KEY,tbl_name TEXT,tbl_column_name TEXT,idx INTEGER,en_us TEXT);
            CREATE TABLE items(id INTEGER PRIMARY KEY,name TEXT,icon_id INTEGER,specialty_zone_id INTEGER);
            CREATE TABLE icons(id INTEGER PRIMARY KEY,filename TEXT);
            CREATE TABLE zone_groups(id INTEGER PRIMARY KEY,name TEXT,display_text TEXT);
            CREATE TABLE crafts(id INTEGER PRIMARY KEY,title TEXT,enable TEXT,cost INTEGER);
            CREATE TABLE craft_products(id INTEGER PRIMARY KEY,craft_id INTEGER,item_id INTEGER,amount INTEGER,rate INTEGER);
            CREATE TABLE craft_materials(id INTEGER PRIMARY KEY,craft_id INTEGER,item_id INTEGER,amount INTEGER);
            CREATE TABLE specialty_npcs(id INTEGER PRIMARY KEY,name TEXT,npc_id INTEGER,specialty_bundle_id INTEGER,zone_group_id INTEGER);
            CREATE TABLE specialty_bundle_items(id INTEGER PRIMARY KEY,item_id INTEGER,specialty_bundle_id INTEGER,profit INTEGER,ratio INTEGER);
            CREATE TABLE npcs(id INTEGER PRIMARY KEY,name TEXT,specialty TEXT,tradegood_buy TEXT,specialty_coin_id INTEGER);
            CREATE TABLE tradegoods(id INTEGER PRIMARY KEY,item_id INTEGER,count INTEGER,ratio INTEGER,profit INTEGER,tradegood_category_id INTEGER,disp_order INTEGER);
            CREATE TABLE tradegood_categories(id INTEGER PRIMARY KEY,name TEXT);
            CREATE TABLE tradegood_materials(id INTEGER PRIMARY KEY,tradegood_id INTEGER,tag_id INTEGER,count INTEGER,icon_id INTEGER NOT NULL DEFAULT 0,text TEXT NOT NULL DEFAULT '');
            CREATE TABLE tradegood_priceindices(stock INTEGER,price_index INTEGER,charge INTEGER,stock_label TEXT);
            CREATE TABLE tagged_items(id INTEGER PRIMARY KEY,tag_id INTEGER,item_id INTEGER);
            CREATE TABLE tags(id INTEGER PRIMARY KEY,name TEXT);
            CREATE TABLE item_prices(id INTEGER PRIMARY KEY,item_id INTEGER,currency_id INTEGER,refund INTEGER);
            CREATE TABLE item_backpacks(id INTEGER PRIMARY KEY,item_id INTEGER,freshness_group_id INTEGER);
            CREATE TABLE freshness_group_items(id INTEGER PRIMARY KEY,freshness_group_id INTEGER,time INTEGER,reward_rate INTEGER,seller_share_ratio INTEGER);
            CREATE TABLE content_configs(id INTEGER PRIMARY KEY,value INTEGER);
            CREATE TABLE enum_content_configs(id INTEGER PRIMARY KEY,name TEXT);
            INSERT INTO icons VALUES(1,'pack.dds');
            INSERT INTO items VALUES(1,'raw pack',1,10),(2,'Cargo',1,20),(3,'Reward coin',1,0),(4,'100%_ingredient',1,0),(5,'Other pack',1,10);
            INSERT INTO localized_texts VALUES(1,'items','name',1,'Strawberry pack'),(2,'npcs','name',100,'Harbor buyer'),(3,'crafts','title',200,'Jam recipe');
            INSERT INTO zone_groups VALUES(10,'origin','Origin'),(20,'destination','Destination');
            INSERT INTO crafts VALUES(200,'raw recipe','t',10);
            INSERT INTO craft_products VALUES(1,200,1,1,100);
            INSERT INTO craft_materials VALUES(1,200,4,3);
            INSERT INTO npcs VALUES(100,'raw buyer','t','f',0),(101,'coin buyer','t','f',3),(102,'inactive','f','f',0);
            INSERT INTO specialty_npcs VALUES(1,'outlet',100,1,20),(2,'coin outlet',101,2,0),(3,'inactive outlet',102,1,20);
            INSERT INTO specialty_bundle_items VALUES(1,1,1,1001,500),(2,1,2,1001,500),(3,2,1,1000,1000),(4,5,1,0,1000);
            INSERT INTO item_prices VALUES(1,1,0,100),(2,2,0,10000),(3,5,0,1);
            INSERT INTO tradegood_categories VALUES(1,'Nuia'),(2,'Haranya');
            INSERT INTO tradegoods VALUES(12,2,5,1000,1000,1,100),(13,2,5,1000,1000,2,100);
            INSERT INTO tags VALUES(10,'Commercial'),(20,'Luxury'),(30,'New supply'),(40,'Overlapping supply');
            INSERT INTO tagged_items VALUES(1,10,1),(2,20,5),(3,30,4),(4,40,1);
            INSERT INTO tradegood_materials VALUES(41,12,10,2,1,'Commercial'),(42,12,20,3,1,'Luxury'),(43,13,10,2,1,'Commercial');
            INSERT INTO tradegood_priceindices VALUES(-1,700,1000,'Abundant'),(30,1300,1000,'Limited'),(80,1100,1000,'Insufficient');
            INSERT INTO item_backpacks VALUES(1,1,1),(2,2,0);
            INSERT INTO freshness_group_items VALUES(1,1,1800,1150,9),(2,1,7200,900,NULL);
            INSERT INTO enum_content_configs VALUES(1,'max_specialty_price_ratio'),(2,'specialty_mail_interest'),(3,'tradegoods_mail_interest'),(4,'seller_share_ratio'),(5,'tradegoods_coin_per_gold_ratio'),(6,'tradegoods_stock_limit');
            INSERT INTO content_configs VALUES(1,130),(2,20),(3,30),(4,8),(5,25000),(6,200);
            """;
        cmd.ExecuteNonQuery();
    }
    [Fact]
    public void Search_ResolvesNamesRecipesZonesAndIcons()
    {
        Assert.Equal(1, Assert.Single(_service.Search(TradeMode.Packs, "Strawberry").Rows).ItemId);
        Assert.Equal("pack.dds", Assert.Single(_service.Search(TradeMode.Packs, "Jam recipe").Rows).IconFilename);
        Assert.Equal(2, _service.Search(TradeMode.Packs, "Origin").Rows.Count);
        Assert.Equal(3, _service.Search(TradeMode.TurnIns, "Strawberry").Rows.Count);
        Assert.Equal("Harbor buyer", Assert.Single(_service.Search(TradeMode.TurnIns, "Harbor").Rows).Name);
        Assert.Equal(12, Assert.Single(_service.Search(TradeMode.Cargo, "Nuia").Rows).Id);
        Assert.Empty(_service.Search(TradeMode.Packs, "%_").Rows);
    }
    [Fact]
    public void Search_Streams500WithoutDuplicates()
    {
        Execute("WITH RECURSIVE n(id) AS (SELECT 1000 UNION ALL SELECT id+1 FROM n WHERE id<2001) INSERT INTO items SELECT id,'Bulk',1,10 FROM n;");
        var first = _service.Search(TradeMode.Packs, "Bulk");
        Assert.Equal(1002, first.Total); Assert.Equal(500, first.Rows.Count);
        var second = _service.Search(TradeMode.Packs, "Bulk", first.Rows[^1].Id, false);
        Assert.Equal(-1, second.Total); Assert.Equal(500, second.Rows.Count);
        var last = _service.Search(TradeMode.Packs, "Bulk", second.Rows[^1].Id, false);
        Assert.Equal(2, last.Rows.Count);
        Assert.Equal(1002, first.Rows.Concat(second.Rows).Concat(last.Rows).Select(r => r.Id).Distinct().Count());
    }
    [Fact]
    public void Detail_ContainsRecipeIngredientsBuyersCurrencyFreshnessAndSettings()
    {
        var detail = _service.Load(TradeMode.Packs, Assert.Single(_service.Search(TradeMode.Packs, "Strawberry").Rows));
        var recipe = Assert.Single(detail.Recipes); Assert.Equal(4, recipe.ItemId); Assert.Equal(200, recipe.CraftId); Assert.Contains("Craft #200", recipe.Context);
        Assert.Equal(3, detail.Buyers.Count); Assert.Contains(detail.Buyers, b => b.Currency == "Reward coin" && b.ZoneId == 0);
        Assert.Contains(detail.Buyers, b => !b.Enabled);
        Assert.Equal(1150u, detail.Freshness[0].Rate); Assert.Equal(9, detail.Freshness[0].SellerShare);
        Assert.Equal(2, detail.Settings.Interest); Assert.Equal(100, detail.Refund);
        var cargo = _service.Load(TradeMode.Cargo, Assert.Single(_service.Search(TradeMode.Cargo, "Nuia").Rows));
        Assert.Equal(3, cargo.Settings.Interest); Assert.Equal(2, cargo.Supply.Count); Assert.Equal(1000, cargo.Profit);
    }
    [Fact]
    public void TurnInDetail_LoadsAcceptanceBundleAndNpc()
    {
        var detail = _service.Load(TradeMode.TurnIns, Assert.Single(_service.Search(TradeMode.TurnIns, "Harbor").Rows));
        Assert.Equal(new long[] { 1, 2, 5 }, detail.Supply.Select(r => r.ItemId));
        Assert.Equal(100, Assert.Single(detail.Buyers).NpcId);
    }
    [Fact]
    public void CargoSave_UpdatesRulesAndLeavesOtherCargoUntouched()
    {
        var service = new CargoRulesService(_db); var original = service.Load(12);
        var saved = service.Save(original, original with { Count = 7, Profit = 1200, Ratio = 1100,
            Materials = [original.Materials[0] with { TagId = 30, Count = 4 }, original.Materials[1]] });
        Assert.Equal(7, saved.Count); Assert.Equal(30, saved.Materials[0].TagId); Assert.Equal(4, saved.Materials[0].Count);
        Assert.Equal(10, Assert.Single(service.Load(13).Materials).TagId);
        Assert.Throws<InvalidOperationException>(() => service.Save(original, original with { Count = 2 }));
        Assert.Equal(7, service.Load(12).Count);
    }
    [Fact]
    public void CargoSave_AddsRemovesSupplyAndRejectsOverlapAtomically()
    {
        var service = new CargoRulesService(_db); var original = service.Load(12);
        var saved = service.Save(original, original with { Materials = [original.Materials[0], new(-1, 30, 4)] });
        Assert.DoesNotContain(saved.Materials, m => m.Id == 42); Assert.Contains(saved.Materials, m => m.Id > 0 && m.TagId == 30);
        Assert.Throws<ArgumentException>(() => service.Save(saved, saved with { Count = 9, Materials = [saved.Materials[0], saved.Materials[1] with { TagId = 40 }] }));
        Assert.Equal(5, service.Load(12).Count);
        Assert.Throws<ArgumentException>(() => service.Save(saved, saved with { Materials = [saved.Materials[0] with { TagId = 999 }] }));
    }
    [Fact]
    public void CargoSave_RejectsAnotherRecipeUsingTheSameSupplyTagInCategory()
    {
        Execute("INSERT INTO tradegoods VALUES(14,2,5,1000,0,1,100); INSERT INTO tradegood_materials VALUES(44,14,30,2,0,'');");
        var service = new CargoRulesService(_db); var original = service.Load(12);
        Assert.Throws<ArgumentException>(() => service.Save(original, original with { Materials = [original.Materials[0] with { TagId = 30 }, original.Materials[1]] }));
        Assert.Equal(10, service.Load(12).Materials[0].TagId);
    }
    private void Execute(string sql) { using var c = CompactFixture.OpenSeedConnection(_db); using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
    public void Dispose() { _db.Dispose(); Directory.Delete(_folder, true); }
}
