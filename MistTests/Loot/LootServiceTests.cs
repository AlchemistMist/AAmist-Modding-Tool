// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Loot.Services;
using MistTests.Items;

using MistTests.Helpers;

namespace MistTests.Loot;

public sealed class LootServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistLoot_" + Guid.NewGuid());
    private readonly GameDatabase _db;
    private readonly LootService _service;
    public LootServiceTests()
    {
        Directory.CreateDirectory(_folder); var path = Path.Combine(_folder, "loot.sqlite3"); CreateDatabase(path);
        _db = new(path); _db.Open(); _service = new(_db, new MistModules.Items.Services.ItemService(_db));
    }
    internal static void CreateDatabase(string path)
    {
        ItemServiceTests.CreateDatabase(path);
        using var c = new SqliteConnection($"Data Source={path};Pooling=False"); c.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE items ADD COLUMN use_skill_id INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE items ADD COLUMN loot_quest_id INTEGER NOT NULL DEFAULT 0;
            UPDATE items SET use_skill_id=100 WHERE id=3;
            UPDATE items SET icon_id=100 WHERE id=1;
            CREATE TABLE skills(id INTEGER PRIMARY KEY);
            INSERT INTO skills VALUES(100),(101);
            CREATE TABLE loot_packs(id INTEGER PRIMARY KEY,name TEXT,war_drop BOOLEAN DEFAULT 'f',extra_gain_act_group_id INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE loots(id INTEGER PRIMARY KEY,"group" INTEGER NOT NULL DEFAULT 0,item_id INTEGER NOT NULL,
                drop_rate INTEGER NOT NULL DEFAULT 10000000,min_amount INTEGER NOT NULL DEFAULT 1,max_amount INTEGER NOT NULL DEFAULT 1,
                loot_pack_id INTEGER NOT NULL DEFAULT 0,grade_id INTEGER NOT NULL DEFAULT 0,always_drop BOOLEAN NOT NULL DEFAULT 'f',msg_to_world BOOLEAN NOT NULL DEFAULT 'f');
            CREATE TABLE loot_groups(id INTEGER PRIMARY KEY,pack_id INTEGER NOT NULL,group_no INTEGER NOT NULL,
                drop_rate INTEGER NOT NULL DEFAULT 10000000,item_grade_distribution_id INTEGER NOT NULL DEFAULT 0,zone_group_id INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE loot_actability_groups(id INTEGER PRIMARY KEY,loot_pack_id INTEGER NOT NULL,loot_group_id INTEGER NOT NULL DEFAULT 0,max_dice INTEGER DEFAULT 0,min_dice INTEGER DEFAULT 0);
            CREATE TABLE selective_item_effects(id INTEGER PRIMARY KEY,skill_id INTEGER NOT NULL DEFAULT 0,select_count INTEGER NOT NULL DEFAULT 1,
                consume_item_count INTEGER NOT NULL DEFAULT 1,is_multi BOOLEAN NOT NULL DEFAULT 'f',"desc" TEXT NOT NULL DEFAULT '',popup_text TEXT NOT NULL DEFAULT 'confirm_using_selective_item');
            CREATE TABLE selective_item_effect_elems(id INTEGER PRIMARY KEY,selective_item_effect_id INTEGER NOT NULL DEFAULT 0,item_id INTEGER NOT NULL DEFAULT 0,
                grade_id INTEGER NOT NULL DEFAULT 0,count INTEGER NOT NULL DEFAULT 1);
            CREATE TABLE skill_effects(id INTEGER PRIMARY KEY,skill_id INTEGER,effect_id INTEGER);
            CREATE TABLE effects(id INTEGER PRIMARY KEY,actual_id INTEGER,actual_type TEXT);
            CREATE TABLE gain_loot_pack_item_effects(id INTEGER PRIMARY KEY,loot_pack_id INTEGER);
            CREATE TABLE loot_pack_dropping_npcs(id INTEGER PRIMARY KEY,loot_pack_id INTEGER,npc_id INTEGER);
            CREATE TABLE doodad_func_loot_packs(id INTEGER PRIMARY KEY,loot_pack_id INTEGER);
            CREATE TABLE drop_rule_loot_packs(id INTEGER PRIMARY KEY,loot_pack_id INTEGER,drop_rule_id INTEGER);
            INSERT INTO loot_packs(id,name) VALUES(10,'Mixed treasure'),(20,'100%_pack');
            INSERT INTO loots(id,"group",item_id,drop_rate,loot_pack_id) VALUES(1,0,1,5000000,10),(2,1,1,1,10),(3,1,2,1,10);
            INSERT INTO loot_groups(id,pack_id,group_no,drop_rate) VALUES(1,10,1,5000000);
            INSERT INTO selective_item_effects(id,skill_id,"desc") VALUES(5,100,'Choice box');
            INSERT INTO selective_item_effect_elems VALUES(1,5,1,0,1),(2,5,2,2,5);
            INSERT INTO gain_loot_pack_item_effects VALUES(7,10);
            INSERT INTO effects VALUES(1,7,'GainLootPackItemEffect'),(2,7,'DamageEffect');
            INSERT INTO skill_effects VALUES(1,100,1),(2,101,2);
            INSERT INTO loot_pack_dropping_npcs VALUES(1,10,777);
            INSERT INTO doodad_func_loot_packs VALUES(1,10);
            INSERT INTO drop_rule_loot_packs VALUES(1,10,888);
            """;
        cmd.ExecuteNonQuery();
    }
    private static List<LootRecord> Edit(LootDetail detail, string table, string column, object? value, long? rowId = null)
        => detail.Records.Select(r => r with { Values = r.Values.ToDictionary(v => v.Key,
            v => r.Table == table && (rowId is null || LootService.Number(r, "id") == rowId) && v.Key == column ? value : v.Value) }).ToList();
    private List<LootPreview> Preview(LootDetail detail, List<LootRecord>? rows = null)
    {
        rows ??= detail.Records;
        return LootRates.Preview(detail, rows, _service.ItemInfo(rows.Where(r => r.Values.ContainsKey("item_id")).Select(r => LootService.Number(r, "item_id"))));
    }

    [Fact]
    public void ItemLookupKeepsQuestDataAcrossBatchesAndSkipsUnknownIds()
    {
        using (var connection = CompactFixture.OpenSeedConnection(_db))
        using (var seed = connection.CreateCommand())
        {
            seed.CommandText = """
                UPDATE items SET loot_quest_id=123 WHERE id=1;
                WITH RECURSIVE ids(id) AS (VALUES(4) UNION ALL SELECT id+1 FROM ids WHERE id<205)
                INSERT INTO items(id,name,impl_id,category_id,level,sellable) SELECT id,'Item '||id,0,20,1,'f' FROM ids;
                """;
            seed.ExecuteNonQuery();
        }
        var info = _service.ItemInfo(Enumerable.Range(1, 205).Select(id => (long)id).Concat([1L, 999L]));
        Assert.Equal(205, info.Count);
        Assert.Equal(new LootItemInfo("Iron Sword", "icon_item_0384.dds", 123), info[1]);
        Assert.Equal("Item 205", info[205].Name);
        Assert.False(info.ContainsKey(999));
    }
    [Fact]
    public void Search_UsesLocalizationLiteralTextAndTypedSkillChain()
    {
        Assert.Equal(10, Assert.Single(_service.Search(false, "Sword").Rows).Id);
        Assert.Equal(20, Assert.Single(_service.Search(false, "%_").Rows).Id);
        Assert.Empty(_service.Search(false, "' OR 1=1 --").Rows);
        Assert.Equal(10, Assert.Single(_service.Search(false, "", 3, true).Rows).Id);
        Assert.Empty(_service.Search(false, "", 1, true).Rows);
        Assert.Equal(5, Assert.Single(_service.Search(true, "", 3, true).Rows).Id);
        Assert.Equal(5, Assert.Single(_service.Search(true, "Potion").Rows).Id);
        Assert.Equal(2, _service.Search(false, "").Total);
        Assert.Empty(_service.Search(false, "", page: 2).Rows);
    }
    [Fact]
    public void CursorSearch_AppendsWithoutRepeatingRowsForBothModes()
    {
        AddSearchRows(_db);
        foreach (var select in new[] { false, true })
        {
            var first = _service.Search(select, "");
            Assert.Equal(1007, first.Total);
            Assert.Equal(500, first.Rows.Count);
            var second = _service.Search(select, "", afterId: first.Rows[^1].Id, includeTotal: false);
            Assert.Equal(-1, second.Total);
            Assert.Equal(500, second.Rows.Count);
            var last = _service.Search(select, "", afterId: second.Rows[^1].Id, includeTotal: false);
            Assert.Equal(7, last.Rows.Count);
            Assert.Equal(1007, first.Rows.Concat(second.Rows).Concat(last.Rows).Select(r => r.Id).Distinct().Count());
            Assert.Empty(_service.Search(select, "Sword", afterId: 1000, includeTotal: false).Rows);
            Assert.Empty(_service.Search(select, "", 3, true, afterId: 1000, includeTotal: false).Rows);
        }
    }
    internal static void AddSearchRows(GameDatabase database)
    {
        using var c = database.OpenConnection(false); using var cmd = c.CreateCommand();
        cmd.CommandText = """
            WITH RECURSIVE ids(n) AS (SELECT 1000 UNION ALL SELECT n+1 FROM ids WHERE n<2004)
                INSERT INTO loot_packs(id,name) SELECT n,'Search pack ' || n FROM ids;
            WITH RECURSIVE ids(n) AS (SELECT 1000 UNION ALL SELECT n+1 FROM ids WHERE n<2005)
                INSERT INTO selective_item_effects(id,"desc") SELECT n,'Search selection ' || n FROM ids;
            """;
        cmd.ExecuteNonQuery();
    }
    [Fact]
    public void Preview_IndependentWeightedGatedAndQuestItems()
    {
        var detail = _service.Load(false, 10); var preview = Preview(detail);
        Assert.Equal(new[] { "50%", "25%", "25%" }, preview.Select(p => p.Chance));
        Assert.Equal("Iron Sword", preview[0].Name); Assert.NotNull(preview[0].IconFilename);
        var noGate = detail.Records.Where(r => r.Table != "loot_groups").ToList();
        Assert.Equal(new[] { "50%", "50%", "50%" }, Preview(detail, noGate).Select(p => p.Chance));
        using var c = _db.OpenConnection(false); using var cmd = c.CreateCommand(); cmd.CommandText = "UPDATE items SET loot_quest_id=7 WHERE id=2"; cmd.ExecuteNonQuery();
        preview = Preview(detail); Assert.Equal("50%", preview[1].Chance); Assert.Equal("0.00001%", preview[2].Chance);
        Assert.Contains("Requires quest", preview[2].Notes);
    }
    [Fact]
    public void Proficiency_PreviewUsesBaseDiceAndFlagsUnknownCombinationAndDeadDecorators()
    {
        var detail = _service.Load(false, 10); var rows = detail.Records.ToList();
        var act = _service.NewRow(false, "loot_actability_groups", 10, -1);
        act.Values["loot_group_id"] = 1L; act.Values["min_dice"] = act.Values["max_dice"] = 366L; rows.Add(act);
        var preview = Preview(detail, rows);
        Assert.Equal("3.66%", preview[1].Chance); Assert.Contains("unresolved", preview[1].Notes);
        var noGate = rows.Where(r => r.Table != "loot_groups").ToList();
        Assert.Equal("50%", Preview(detail, noGate)[1].Chance);
        Assert.Contains("ignored", Preview(detail, noGate)[1].Notes);
        act.Values["min_dice"] = 20L; Assert.Equal("Unresolved", Preview(detail, rows)[1].Chance);
    }
    [Fact]
    public void Selection_ShowsChoicesAndSourcesAndSavesBothTables()
    {
        var detail = _service.Load(true, 5);
        Assert.All(Preview(detail), p => Assert.Equal("Player choice", p.Chance));
        Assert.Contains(_service.Usage(detail), s => s.Contains("Item #3"));
        var rows = Edit(detail, "selective_item_effects", "select_count", "2");
        rows.Single(r => r.Table == "selective_item_effect_elems" && LootService.Number(r, "id") == 2).Values["count"] = "8";
        _service.Apply(detail, rows); var saved = _service.Load(true, 5);
        Assert.Equal(2, LootService.Number(saved.Records[0], "select_count"));
        Assert.Contains(Preview(saved), p => p.Amount == "8x");
        Assert.Throws<ArgumentException>(() => _service.Apply(saved, Edit(saved, "selective_item_effects", "skill_id", 999)));
    }
    [Fact]
    public void Apply_IsAtomicRejectsInvalidReferencesAndStaleDrafts()
    {
        var original = _service.Load(false, 10);
        var bad = Edit(original, "loot_packs", "name", "Should rollback");
        bad.Single(r => r.Key == "loots:1").Values["item_id"] = 999L;
        Assert.Throws<ArgumentException>(() => _service.Apply(original, bad));
        Assert.True(LootService.SameSnapshot(original, _service.Load(false, 10)));
        _service.Apply(original, Edit(original, "loots", "drop_rate", "2500000", 1));
        Assert.Equal("25%", Preview(_service.Load(false, 10))[0].Chance);
        Assert.Throws<InvalidOperationException>(() => _service.Apply(original, original.Records));
    }
    [Fact]
    public void NewCloneAndRemoveRows_PreserveGroupsAndConsumers()
    {
        var clone = _service.NewPack(false, 10);
        var id = _service.Apply(clone, clone.Records);
        Assert.True(id >= 9000000); var saved = _service.Load(false, id);
        Assert.Equal(3, saved.Records.Count(r => r.Table == "loots"));
        Assert.Equal(new[] { "50%", "25%", "25%" }, Preview(saved).Select(p => p.Chance));
        Assert.All(saved.Records.Where(r => r.Table == "loots"), r => Assert.Equal(id, LootService.Number(r, "loot_pack_id")));
        Assert.DoesNotContain(_service.Usage(saved), s => s.Contains("Item #3"));
        Assert.Equal(4, _service.Usage(_service.Load(false, 10)).Count);
        _service.Apply(saved, saved.Records.Where(r => r.Key != saved.Records.First(r => r.Table == "loots").Key).ToList());
        Assert.Equal(2, _service.Load(false, id).Records.Count(r => r.Table == "loots"));
        var selectionClone = _service.NewPack(true, 5);
        Assert.Equal(0, LootService.Number(selectionClone.Records[0], "skill_id"));
        Assert.Throws<ArgumentException>(() => _service.Apply(selectionClone, Edit(selectionClone, "selective_item_effects", "skill_id", 100)));
        var selectionCloneId = _service.Apply(selectionClone, selectionClone.Records);
        Assert.Empty(_service.Usage(_service.Load(true, selectionCloneId)));
        Assert.Equal(2, Preview(_service.Load(true, selectionCloneId)).Count);
        var fresh = _service.NewPack(true); var freshId = _service.Apply(fresh, fresh.Records);
        Assert.Empty(Preview(_service.Load(true, freshId)));
    }
    [Fact]
    public void IdentityAndNumericValidationCannotReparentOrReplaceHeader()
    {
        var detail = _service.Load(false, 10);
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, Edit(detail, "loots", "loot_pack_id", 20)));
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, Edit(detail, "loots", "min_amount", 10)));
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, Edit(detail, "loot_groups", "group_no", 0)));
        var bad = detail.Records.ToList(); bad.RemoveAt(0); bad.Add(_service.NewRow(false, "loot_packs", 10, -1));
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, bad));
        Assert.Equal("Mixed treasure", _service.Load(false, 10).Title);
    }
    public void Dispose() { _db.Dispose(); Directory.Delete(_folder, true); }
}
