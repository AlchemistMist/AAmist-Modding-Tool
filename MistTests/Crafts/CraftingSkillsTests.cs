// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Crafts.Services;
using MistModules.Skills.Services;

using MistTests.Helpers;

namespace MistTests.Crafts;

public sealed class CraftingSkillsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistCraftSkills_" + Guid.NewGuid());
    private readonly GameDatabase _db;
    private readonly CraftService _crafts;
    private readonly CraftingSkillsService _skills;

    public CraftingSkillsTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "test.sqlite3"); CreateDatabase(path);
        _db = new(path); _db.Open(); _crafts = new(_db, new MistModules.Items.Services.ItemService(_db));
        _skills = new(_db, new SkillsService(_db).Profile);
    }
    internal static void CreateDatabase(string path)
    {
        CraftServiceTests.CreateDatabase(path);
        using var c = new SqliteConnection($"Data Source={path};Pooling=False"); c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE skills (id INTEGER PRIMARY KEY, name TEXT, desc TEXT, actability_group_id INTEGER, consume_lp INTEGER, cooldown_time INTEGER);
            CREATE TABLE actability_groups (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO actability_groups VALUES (7,'Carpentry'),(8,'Alchemy');
            INSERT INTO skills VALUES (1,'Raw crafting','Raw description',7,5,3000),(2,'100%_Alchemy','Brew',8,10,2000),
                (3,'Unreferenced skill','Other',7,1,1000),(4,'No actability','Other',NULL,0,0);
            UPDATE crafts SET skill_id=1,craft_d_category_id=31 WHERE id=10;
            UPDATE crafts SET skill_id=2,craft_d_category_id=32 WHERE id=20;
            INSERT INTO crafts (id,title,skill_id,craft_d_category_id) VALUES (30,'Shared craft',1,32),(40,'Unlisted craft',4,NULL);
            INSERT INTO localized_texts (id,tbl_name,tbl_column_name,idx,en_us) VALUES
                (800,'skills','name',1,'Build furniture'),(801,'skills','desc',1,'English skill description');
            WITH RECURSIVE n(id) AS (SELECT 1000 UNION ALL SELECT id+1 FROM n WHERE id<2004)
                INSERT INTO skills SELECT id,'Craft skill ' || id,'Description',7,5,0 FROM n;
            INSERT INTO crafts (id,title,skill_id,craft_d_category_id) SELECT id,'Recipe ' || id,id,31 FROM skills WHERE id>=1000;
            """;
        cmd.ExecuteNonQuery();
    }
    private void Sql(string sql)
    {
        using var c = CompactFixture.OpenSeedConnection(_db); using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
    }
    private static List<CraftRecord> Edit(CraftDetail detail, string key, string column, object? value)
        => detail.Records.Select(r => r.Key != key ? r : r with { Values = r.Values.ToDictionary(v => v.Key, v => v.Key == column ? value : v.Value) }).ToList();

    [Fact]
    public void Search_UsesSkillLocalization_DeduplicatesReferences_AndOnlyReturnsCraftSkills()
    {
        Assert.Equal(1008, _skills.Search("").Total);
        Assert.Equal(1, Assert.Single(_skills.Search("furniture").Rows).Id);
        Assert.Empty(_skills.Search("Unreferenced").Rows);
        Assert.Equal(2, Assert.Single(_skills.Search("%_").Rows).Id);
        Assert.Empty(_skills.Search("' OR 1=1 --").Rows);
        Assert.Equal(2, _crafts.Search("", skillId: 1).Total);
        Assert.All(_crafts.Search("", skillId: 1).Rows, r => Assert.Contains(r.Id, new long[] { 10, 30 }));
    }
    [Fact]
    public void GenericSkillTag_MakesUnassignedSkillsSelectableWithoutDummyRecipes()
    {
        Sql("""
            CREATE TABLE tags (id INTEGER PRIMARY KEY,name TEXT);
            CREATE TABLE tagged_skills (id INTEGER PRIMARY KEY,tag_id INTEGER,skill_id INTEGER);
            INSERT INTO tags VALUES(900,'Mist: Generic Craft Skills'),(901,'Other skills');
            INSERT INTO actability_groups VALUES(9,'Exploration');
            INSERT INTO skills VALUES(5,'Crafting: Exploration','Generic',9,250,0);
            INSERT INTO tagged_skills VALUES(900,900,3),(901,900,5),(902,901,4);
            """);
        Assert.Equal(3, Assert.Single(_skills.Search("Unreferenced").Rows).Id);
        var choice = Assert.Single(_crafts.SearchCraftSkills("Exploration"));
        Assert.Equal(5, choice.Id); Assert.Equal(250, choice.Labor); Assert.Contains("250 labor", choice.Display);
        Assert.Contains(_skills.GetActabilities(), a => a.Id == 9);
        _skills.Filter = new(9); Assert.Equal(5, Assert.Single(_skills.Search("").Rows).Id);
        _skills.Filter = new(9, new(A: 1)); Assert.Empty(_skills.Search("").Rows);
        _skills.Filter = new();
        Sql("INSERT INTO tagged_skills VALUES(903,900,1)");
        Assert.Single(_skills.Search("furniture").Rows);
        Assert.Single(_crafts.SearchCraftSkills("furniture"));
        Assert.Empty(_crafts.SearchCraftSkills("Unreferenced", after: 3));
        Assert.Equal(0, _crafts.Search("", skillId: 5).Total);
    }

    [Fact]
    public void Filters_UseSkillsActability_AndCategoriesOnTheSameReferencedRecipe()
    {
        _skills.Filter = new(7, new(A: 2));
        Assert.Equal(1, Assert.Single(_skills.Search("").Rows).Id);
        _skills.Filter = new(8, new(A: 1)); Assert.Empty(_skills.Search("").Rows);
        _skills.Filter = new(null, new(A: 1, D: 32)); Assert.Empty(_skills.Search("").Rows);
        _skills.Filter = new(-1, new(A: -1)); Assert.Equal(4, Assert.Single(_skills.Search("").Rows).Id);
        Assert.Contains(_skills.GetActabilities(), a => a.Id == 7 && a.Name == "Carpentry (#7)");
        Assert.Contains(_skills.GetActabilities(), a => a.Id == -1);
    }
    [Fact]
    public void FilteredSearch_LoadsMoreWithoutDuplicatesOrGaps()
    {
        _skills.Filter = new(7, new(D: 31));
        var first = _skills.Search("");
        var second = _skills.Search("", first.Rows[^1].Id, false);
        var third = _skills.Search("", second.Rows[^1].Id, false);
        Assert.Equal(1006, first.Total); Assert.Equal(500, first.Rows.Count); Assert.Equal(500, second.Rows.Count);
        Assert.Equal(6, third.Rows.Count);
        var ids = first.Rows.Concat(second.Rows).Concat(third.Rows).Select(r => r.Id).ToList();
        Assert.Equal(1006, ids.Distinct().Count()); Assert.Contains(2004, ids);
    }
    [Fact]
    public void CraftInfo_UpdatesSharedSkillAndEnglishText_InOneTransaction_AndLocksSkillId()
    {
        var detail = _crafts.Load(10);
        var info = detail.Records.Single(r => r.Table == "skills");
        Assert.Equal(new[] { "actability_group_id", "consume_lp", "desc", "id", "name" }, info.Columns.Select(c => c.Name).Order().ToArray());
        var edited = Edit(detail, "skills:1", "consume_lp", "25");
        edited = Edit(detail with { Records = edited }, "skill-localized:desc:801", "en_us", "Updated English description");
        _crafts.Apply(detail, edited);
        Assert.Equal(25L, _crafts.Load(30).Records.Single(r => r.Table == "skills").Values["consume_lp"]);
        Assert.Equal("Updated English description", _skills.Load(1).Records.Single(r => r.Table == "localized_texts" && r.Id == 801).Values["en_us"]);
        var now = _crafts.Load(10);
        Assert.Throws<ArgumentException>(() => _crafts.Apply(now, Edit(now, "skills:1", "id", "2")));
        Assert.Equal(1L, _crafts.Load(10).Records.Single(r => r.Table == "skills").Values["id"]);
    }
    [Fact]
    public void SharedSkillChanges_CauseConflict_AndChangingCraftSkillReloadsTheNewInfo()
    {
        var detail = _crafts.Load(10);
        Sql("UPDATE skills SET consume_lp=42 WHERE id=1");
        Assert.Throws<InvalidOperationException>(() => _crafts.Apply(detail, Edit(detail, "skills:1", "consume_lp", "12")));
        var now = _crafts.Load(10);
        _crafts.Apply(now, Edit(now, "crafts:10", "skill_id", "2"));
        Assert.Equal(2L, _crafts.Load(10).Records.Single(r => r.Table == "skills").Values["id"]);
        Assert.Equal(10L, _crafts.Load(10).Records.Single(r => r.Table == "skills").Values["consume_lp"]);
    }
    [Fact]
    public void Clone_KeepsSharedSkillIdentityAndTranslations()
    {
        var clone = _crafts.NewCraft(10);
        Assert.True(clone.Records.Single(r => r.Table == "skills").Exists);
        var id = _crafts.Apply(clone, clone.Records);
        Assert.Equal(1L, _crafts.Load(id).Records.Single(r => r.Table == "skills").Values["id"]);
        Assert.Equal(1L, _crafts.Load(id).Records.Single(r => r.Key == "skill-localized:name:800").Values["idx"]);
    }
    [Fact]
    public void InvalidLabor_RollsBackCraftAndSkillChanges()
    {
        var detail = _crafts.Load(10);
        var edited = Edit(detail, "crafts:10", "title", "Should roll back");
        edited = Edit(detail with { Records = edited }, "skills:1", "consume_lp", "not a number");
        Assert.Throws<ArgumentException>(() => _crafts.Apply(detail, edited));
        Assert.Equal("raw forge", _crafts.Load(10).Records.Single(r => r.Table == "crafts").Values["title"]);
        Assert.Equal(5L, _crafts.Load(10).Records.Single(r => r.Table == "skills").Values["consume_lp"]);
    }
    [Fact]
    public void Clone_DetectsConcurrentSharedSkillChanges()
    {
        var clone = _crafts.NewCraft(10);
        Sql("UPDATE skills SET consume_lp=42 WHERE id=1");
        Assert.Throws<InvalidOperationException>(() => _crafts.Apply(clone, Edit(clone, "skills:1", "consume_lp", "12")));
        Assert.Equal(1009, _crafts.Search("").Total);
    }
    public void Dispose() { _db.Dispose(); Directory.Delete(_folder, true); }
}
