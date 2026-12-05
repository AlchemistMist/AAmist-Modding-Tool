// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Crafts.Services;
using MistModules.Doodads.Services;
using MistModules.Skills.Services;
using MistTests.Helpers;

namespace MistTests.Crafts;

public sealed class WorkbenchTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistBenches_" + Guid.NewGuid());
    private readonly GameDatabase _db;
    private readonly WorkbenchService _benches;
    private readonly CraftService _crafts;
    public WorkbenchTests()
    {
        Directory.CreateDirectory(_folder); var path = Path.Combine(_folder, "test.sqlite3"); CreateDatabase(path);
        _db = new(path); _db.Open(); _benches = new(_db, new DoodadsService(_db).Profile); _crafts = new(_db, new MistModules.Items.Services.ItemService(_db));
    }
    internal static void CreateDatabase(string path)
    {
        CraftingSkillsTests.CreateDatabase(path);
        using var c = new SqliteConnection($"Data Source={path};Pooling=False"); c.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE crafts ADD COLUMN req_doodad_id INTEGER;
            CREATE TABLE doodad_almighties (id INTEGER PRIMARY KEY,name TEXT,model TEXT);
            CREATE TABLE doodad_func_groups (id INTEGER PRIMARY KEY,doodad_almighty_id INTEGER,name TEXT);
            CREATE TABLE doodad_funcs (id INTEGER PRIMARY KEY,doodad_func_group_id INTEGER,actual_func_type TEXT,actual_func_id INTEGER);
            CREATE TABLE doodad_func_craft_packs (id INTEGER PRIMARY KEY,craft_pack_id INTEGER);
            CREATE TABLE craft_packs (id INTEGER PRIMARY KEY,name TEXT);
            CREATE TABLE craft_pack_crafts (id INTEGER PRIMARY KEY,craft_pack_id INTEGER,craft_id INTEGER);
            CREATE TABLE doodad_func_craft_starts (id INTEGER PRIMARY KEY,name TEXT);
            CREATE TABLE doodad_func_craft_start_crafts (id INTEGER PRIMARY KEY,doodad_func_craft_start_id INTEGER,craft_id INTEGER);
            INSERT INTO doodad_almighties VALUES(1,'raw bench','bench.cgf'),(2,'Pack bench','pack.cgf'),(3,'Start bench','start.cgf'),
                (4,'Unrelated tree','tree.cgf'),(5,'Empty crafting bench','empty.cgf'),(6,'100%_bench','odd.cgf');
            INSERT INTO localized_texts(id,tbl_name,tbl_column_name,idx,en_us) VALUES(900,'doodad_almighties','name',1,'Carpentry Workbench');
            UPDATE crafts SET req_doodad_id=1 WHERE id=10;
            UPDATE crafts SET req_doodad_id=id WHERE id>=1000;
            INSERT INTO doodad_almighties SELECT id,'Bench ' || id,'bench.cgf' FROM crafts WHERE id>=1000;
            INSERT INTO doodad_func_groups VALUES(11,1,'Use'),(12,2,'Use'),(13,3,'Use'),(14,4,'Unrelated'),(15,5,'Use'),(16,6,'Use');
            INSERT INTO doodad_funcs VALUES(1,11,'DoodadFuncCraftPack',7),(2,12,'DoodadFuncCraftPack',7),
                (3,13,'DoodadFuncCraftStart',8),(4,14,'DoodadFuncLootPack',7),
                (5,15,'DoodadFuncCraftPack',99),(6,16,'DoodadFuncCraftInfo',999);
            INSERT INTO doodad_func_craft_packs VALUES(7,70),(99,999);
            INSERT INTO craft_packs VALUES(70,'Pack'),(999,'Empty pack');
            INSERT INTO craft_pack_crafts VALUES(1,70,10),(2,70,20),(3,70,20);
            INSERT INTO doodad_func_craft_starts VALUES(8,'Start');
            INSERT INTO doodad_func_craft_start_crafts VALUES(1,8,30);
            """;
        cmd.ExecuteNonQuery();
    }
    [Fact]
    public void CraftOverview_ListsLocalizedWorkbenchesWithoutDuplicatesAndHonorsDraftRequirement()
    {
        var benches = _crafts.GetOverviewWorkbenches(10, 1);
        Assert.Equal(new long[] { 1, 2 }, benches.Select(b => b.Id));
        Assert.Equal("Carpentry Workbench", benches[0].Name);
        Assert.Equal(new long[] { 1, 2, 3 }, _crafts.GetOverviewWorkbenches(20, 3).Select(b => b.Id));
        Assert.Equal(3, Assert.Single(_crafts.GetOverviewWorkbenches(30, null)).Id);
        Assert.Empty(_crafts.GetOverviewWorkbenches(-1, null));
    }

    [Fact]
    public void BenchSearch_CoversDirectRequirementsPacksAndStarts_WithTypedDispatchAndLocalization()
    {
        Assert.Equal(1010, _benches.Search("").Total);
        Assert.Equal(1, Assert.Single(_benches.Search("Carpentry").Rows).Id);
        Assert.Empty(_benches.Search("Unrelated tree").Rows);
        Assert.Equal(6, Assert.Single(_benches.Search("%_").Rows).Id);
        Assert.Equal(2, _crafts.Search("", workbenchId: 1).Total);
        Assert.Equal(2, _crafts.Search("", workbenchId: 2).Total);
        Assert.Equal(30, Assert.Single(_crafts.Search("", workbenchId: 3).Rows).Id);
        Assert.Empty(_crafts.Search("", workbenchId: 4).Rows);
        Assert.Empty(_crafts.Search("", workbenchId: 5).Rows);
        Assert.Equal(20, Assert.Single(_crafts.Search("potion", workbenchId: 2).Rows).Id);
    }
    [Fact]
    public void SelectedCraft_FiltersBenchesAndKeepsPaginationDistinct()
    {
        _benches.CraftId = 10; Assert.Equal(new long[] { 1, 2 }, _benches.Search("").Rows.Select(r => r.Id));
        _benches.CraftId = 30; Assert.Equal(3, Assert.Single(_benches.Search("").Rows).Id);
        _benches.CraftId = 40; Assert.Empty(_benches.Search("").Rows);
        _benches.CraftId = null;
        var a = _benches.Search(""); var b = _benches.Search("", a.Rows[^1].Id, false); var c = _benches.Search("", b.Rows[^1].Id, false);
        Assert.Equal(500, a.Rows.Count); Assert.Equal(500, b.Rows.Count); Assert.Equal(10, c.Rows.Count);
        Assert.Equal(1010, a.Rows.Concat(b.Rows).Concat(c.Rows).Select(r => r.Id).Distinct().Count());
    }
    [Fact]
    public void WorkbenchEditor_ReusesDoodadGraphAndLocksIdentity()
    {
        var d = _benches.Load(2);
        Assert.Contains(d.Records, r => r.Table == "doodad_func_craft_packs");
        var root = d.Records.Single(r => r.Table == "doodad_almighties");
        Assert.True(_benches.IsReadOnly(root, root.Columns.Single(c => c.Name == "id")));
        var edited = d.Records.Select(r => r.Key != root.Key ? r : r with { Values = r.Values.ToDictionary(v => v.Key, v => v.Key == "model" ? (object?)"updated.cgf" : v.Value) }).ToList();
        _benches.Apply(d, edited);
        Assert.Equal("updated.cgf", _benches.Load(2).Records.Single(r => r.Table == "doodad_almighties").Values["model"]);
    }
    [Fact]
    public void CraftPacks_SearchByPackOrMemberCraft_AndResolveOnlyTypedWorkbenchPacks()
    {
        var packs = new CraftPackService(_db);
        Assert.Equal(2, packs.Search("").Total);
        Assert.Equal(70, Assert.Single(packs.Search("70").Rows).Id);
        Assert.Equal(70, Assert.Single(packs.Search("Forge Sword").Rows).Id);
        Assert.Equal(70, Assert.Single(packs.Search("20").Rows).Id);
        Assert.Equal(70, Assert.Single(packs.Search("", workbenchId: 2).Rows).Id);
        Assert.Empty(packs.Search("", workbenchId: 3).Rows);
        Assert.Empty(packs.Search("", workbenchId: 4).Rows);
        var empty = Assert.Single(packs.Search("", workbenchId: 5).Rows);
        Assert.Equal(999, empty.Id); Assert.Equal(0, empty.CraftCount);
        Assert.Empty(packs.Members(999).Rows);
        _benches.PackId = 70;
        Assert.Equal(new long[] { 1, 2 }, _benches.Search("").Rows.Select(r => r.Id));
        _benches.PackId = 999; Assert.Equal(5, Assert.Single(_benches.Search("").Rows).Id);
    }
    [Fact]
    public void CraftPackMembers_PreserveMembershipIdentityDuplicatesAndMissingCrafts()
    {
        using (var c = CompactFixture.OpenSeedConnection(_db))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO craft_pack_crafts VALUES(4,70,99999); INSERT INTO craft_packs VALUES(777,'100%_pack');"
                + "INSERT INTO localized_texts(id,tbl_name,tbl_column_name,idx,en_us) VALUES(950,'craft_packs','name',70,'Furniture pack');";
            cmd.ExecuteNonQuery();
        }
        var packs = new CraftPackService(_db);
        Assert.Equal(70, Assert.Single(packs.Search("Furniture").Rows).Id);
        Assert.Equal(777, Assert.Single(packs.Search("100%_pack").Rows).Id);
        Assert.Equal(new long[] { 70, 777 }, packs.Search("%_").Rows.Select(r => r.Id));
        Assert.Empty(packs.Search("' OR 1=1 --").Rows);
        var members = packs.Members(70);
        Assert.Equal(4, members.Total); Assert.All(members.Rows, r => Assert.Equal(70, r.PackId));
        Assert.Equal(2, members.Rows.Count(r => r.CraftId == 20));
        Assert.Equal(4, members.Rows.Select(r => r.MembershipId).Distinct().Count());
        Assert.Contains(members.Rows, r => r.Title == "Forge Sword");
        Assert.Contains(members.Rows, r => r.Title == "Missing craft #99999");
    }
    [Fact]
    public void CraftPackAndMembershipSearch_AppendByTheirOwnIdsWithoutGaps()
    {
        using (var c = _db.OpenConnection(false))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                WITH RECURSIVE n(id) AS (SELECT 1000 UNION ALL SELECT id+1 FROM n WHERE id<2004)
                    INSERT INTO craft_packs SELECT id,'Cursor pack ' || id FROM n;
                INSERT INTO craft_pack_crafts SELECT id+10000,1000,id FROM crafts WHERE id>=1000;
                """;
            cmd.ExecuteNonQuery();
        }
        var packs = new CraftPackService(_db);
        var a = packs.Search("Cursor"); var b = packs.Search("Cursor", afterId: a.Rows[^1].Id, includeTotal: false);
        var cPage = packs.Search("Cursor", afterId: b.Rows[^1].Id, includeTotal: false);
        Assert.Equal(1005, a.Total); Assert.Equal(1005, a.Rows.Concat(b.Rows).Concat(cPage.Rows).Select(r => r.Id).Distinct().Count());
        var m = packs.Members(1000); var n = packs.Members(1000, m.Rows[^1].MembershipId, false); var o = packs.Members(1000, n.Rows[^1].MembershipId, false);
        Assert.Equal(1005, m.Total); Assert.Equal(1005, m.Rows.Concat(n.Rows).Concat(o.Rows).Select(r => r.MembershipId).Distinct().Count());
    }
    [SkippableFact]
    public void RealDatabase_ReadOnly_CraftingModesResolveSkillsAndBenches()
    {
        var path = Path.Combine(ProjectTestHelper.RepoRoot, "MistBin", "Mist_game_data", "db", "mist_compact.sqlite3");
        Skip.IfNot(File.Exists(path), "Local game database is unavailable.");
        using var db = new GameDatabase(path); db.Open();
        var benches = new WorkbenchService(db, new DoodadsService(db).Profile);
        var skills = new CraftingSkillsService(db, new SkillsService(db).Profile); var crafts = new CraftService(db, new MistModules.Items.Services.ItemService(db));
        var page = benches.Search("Carpentry"); Assert.NotEmpty(page.Rows);
        Assert.NotEmpty(crafts.Search("", workbenchId: page.Rows[0].Id).Rows);
        var skillPage = skills.Search(""); Assert.True(skillPage.Total > 100); Assert.True(skills.GetActabilities().Count > 5);
        var recipe = crafts.Search("", skillId: skillPage.Rows[0].Id).Rows[0];
        Assert.Contains(crafts.Load(recipe.Id).Records, r => r.Table == "skills");
        var packs = new CraftPackService(db);
        var pack = packs.Search("").Rows.First(p => p.CraftCount > 0);
        Assert.All(packs.Members(pack.Id).Rows, member => Assert.Equal(pack.Id, member.PackId));
        Assert.NotEmpty(packs.Members(pack.Id).Rows);
    }
    public void Dispose() { _db.Dispose(); Directory.Delete(_folder, true); }
}
