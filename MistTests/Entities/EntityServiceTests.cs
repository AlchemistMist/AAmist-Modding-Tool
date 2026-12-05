// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.App;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Doodads.Services;
using MistModules.Skills.Services;

using MistTests.Helpers;

namespace MistTests.Entities;

public sealed class EntityServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistEntities_" + Guid.NewGuid());
    private readonly GameDatabase _db;
    private readonly AppDatabase _app;
    public EntityServiceTests()
    {
        Directory.CreateDirectory(_folder);
        _app = new AppDatabase(Path.Combine(_folder, "app.sqlite3"));
        _app.Open();
        var path = Path.Combine(_folder, "entities.sqlite3"); CreateDatabase(path);
        _db = new(path, appDatabase: _app); _db.Open();
    }
    internal static void CreateDatabase(string path)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False"); c.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE skills(id INTEGER PRIMARY KEY,name TEXT NOT NULL,cooldown_time INTEGER NOT NULL DEFAULT 0,mana_cost INTEGER NOT NULL DEFAULT 0,show BOOLEAN NOT NULL DEFAULT 't',plot_id INTEGER,skill_controller_id INTEGER);
            CREATE TABLE skill_effects(id INTEGER PRIMARY KEY,skill_id INTEGER NOT NULL,effect_id INTEGER NOT NULL,chance INTEGER NOT NULL DEFAULT 100);
            CREATE TABLE effects(id INTEGER PRIMARY KEY,actual_type TEXT,actual_id INTEGER NOT NULL);
            CREATE TABLE damage_effects(id INTEGER PRIMARY KEY,damage REAL NOT NULL);
            CREATE TABLE heal_effects(id INTEGER PRIMARY KEY,amount REAL NOT NULL);
            CREATE TABLE skill_reagents(id INTEGER PRIMARY KEY,skill_id INTEGER NOT NULL,item_id INTEGER,amount INTEGER NOT NULL);
            CREATE TABLE skill_modifiers(id INTEGER PRIMARY KEY,owner_id INTEGER,owner_type TEXT,value REAL);
            CREATE TABLE plots(id INTEGER PRIMARY KEY,name TEXT);
            CREATE TABLE plot_events(id INTEGER PRIMARY KEY,plot_id INTEGER,name TEXT);
            CREATE TABLE plot_effects(id INTEGER PRIMARY KEY,event_id INTEGER,actual_type TEXT,actual_id INTEGER);
            CREATE TABLE plot_conditions(id INTEGER PRIMARY KEY,kind_id INTEGER);
            CREATE TABLE plot_event_conditions(id INTEGER PRIMARY KEY,event_id INTEGER,condition_id INTEGER);
            CREATE TABLE skill_controllers(id INTEGER PRIMARY KEY,value1 REAL);
            CREATE TABLE items(id INTEGER PRIMARY KEY,use_skill_id INTEGER);
            CREATE TABLE doodad_almighties(id INTEGER PRIMARY KEY,name TEXT NOT NULL,model TEXT,min_time INTEGER,growth_time INTEGER,group_id INTEGER,show_name BOOLEAN);
            CREATE TABLE doodad_func_groups(id INTEGER PRIMARY KEY,doodad_almighty_id INTEGER NOT NULL,name TEXT);
            CREATE TABLE doodad_funcs(id INTEGER PRIMARY KEY,doodad_func_group_id INTEGER,actual_func_type TEXT,actual_func_id INTEGER,next_phase INTEGER,func_skill_id INTEGER);
            CREATE TABLE doodad_phase_funcs(id INTEGER PRIMARY KEY,doodad_func_group_id INTEGER,actual_func_type TEXT,actual_func_id INTEGER);
            CREATE TABLE doodad_func_loot_packs(id INTEGER PRIMARY KEY,loot_pack_id INTEGER NOT NULL);
            CREATE TABLE doodad_func_growths(id INTEGER PRIMARY KEY,delay INTEGER NOT NULL);
            CREATE TABLE doodad_groups(id INTEGER PRIMARY KEY,name TEXT);
            CREATE TABLE unit_reqs(id INTEGER PRIMARY KEY,owner_id INTEGER,owner_type TEXT,value1 INTEGER);
            CREATE TABLE item_spawn_doodads(id INTEGER PRIMARY KEY,doodad_id INTEGER);
            CREATE TABLE localized_texts(id INTEGER PRIMARY KEY,tbl_name TEXT NOT NULL,tbl_column_name TEXT NOT NULL,idx INTEGER NOT NULL,en_us TEXT,ko TEXT);
            INSERT INTO skills VALUES(1,'raw skill',500,10,'t',8,9),(2,'100%_skill',0,0,'f',NULL,NULL);
            INSERT INTO skill_effects VALUES(10,1,20,100),(11,1,20,50);
            INSERT INTO effects VALUES(20,'DamageEffect',7),(21,'HealEffect',7);
            INSERT INTO damage_effects VALUES(7,120.5);
            INSERT INTO heal_effects VALUES(7,900);
            INSERT INTO skill_reagents VALUES(1,1,3,2);
            INSERT INTO skill_modifiers VALUES(1,1,'Skill',2),(2,1,'Buff',999);
            INSERT INTO plots VALUES(8,'Shared plot');
            INSERT INTO plot_events VALUES(80,8,'Fire');
            INSERT INTO plot_effects VALUES(800,80,'DamageEffect',7);
            INSERT INTO plot_conditions VALUES(88,1);
            INSERT INTO plot_event_conditions VALUES(89,80,88);
            INSERT INTO skill_controllers VALUES(9,2.0);
            INSERT INTO items VALUES(3,1);
            INSERT INTO doodad_almighties VALUES(1,'raw tree','tree.cgf',100,NULL,5,'t'),(2,'100%_doodad','rock.cgf',0,0,NULL,'f');
            INSERT INTO doodad_groups VALUES(5,'Trees');
            INSERT INTO doodad_func_groups VALUES(30,1,'Sapling'),(31,1,'Mature'),(32,2,'Other doodad');
            INSERT INTO doodad_funcs VALUES(40,30,'DoodadFuncLootPack',6,31,1);
            INSERT INTO doodad_phase_funcs VALUES(41,30,'DoodadFuncGrowth',6);
            INSERT INTO doodad_func_loot_packs VALUES(6,100);
            INSERT INTO doodad_func_growths VALUES(6,500);
            INSERT INTO unit_reqs VALUES(1,1,'DoodadAlmighty',2),(2,1,'Skill',3),(3,1,'Buff',999),(4,88,'PlotCondition',4);
            INSERT INTO item_spawn_doodads VALUES(1,1);
            INSERT INTO localized_texts VALUES(1,'skills','name',1,'Fireball','raw skill'),(2,'skills','desc',1,'Burn things',''),
                (3,'doodad_almighties','name',1,'Oak tree','raw tree'),(4,'skills','name',1,'','duplicate');
            WITH RECURSIVE n(id) AS (SELECT 100 UNION ALL SELECT id+1 FROM n WHERE id<1104)
                INSERT INTO skills(id,name) SELECT id,'Skill ' || id FROM n;
            WITH RECURSIVE n(id) AS (SELECT 100 UNION ALL SELECT id+1 FROM n WHERE id<1104)
                INSERT INTO doodad_almighties(id,name) SELECT id,'Doodad ' || id FROM n;
            """;
        cmd.ExecuteNonQuery();
    }
    private void Execute(string sql)
    {
        using var c = CompactFixture.OpenSeedConnection(_db); using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
    }
    private static List<EntityRecord> Edit(EntityDetail original, string key, string column, object? value) => original.Records
        .Select(row => row with { Values = row.Values.ToDictionary(v => v.Key, v => row.Key == key && v.Key == column ? value : v.Value) }).ToList();
    [Fact]
    public void SharedEntityEditorProtectsSourceRowsAndUsesTheCommonNameWriter()
    {
        using var translationDb = new GameDatabase(_db.FilePath, "ko", appDatabase: _app);
        translationDb.Open();
        var service = new SkillsService(translationDb);
        var original = service.Load(1);
        var root = original.Records.Single(r => r.Key == "skills:1");
        Assert.True(service.IsReadOnly(root, root.Columns.Single(c => c.Name == "mana_cost")));
        Assert.Throws<InvalidOperationException>(() => service.Apply(original, Edit(original, "skills:1", "mana_cost", 25L)));

        new SkillsService(_db).Apply(original, Edit(original, "skills:1", "name", "New base skill"));
        original = service.Load(1);
        var saved = service.Apply(original, Edit(original, "localized_texts:1", "ko", "New translated skill"));
        Assert.Equal("New base skill", saved.Records.Single(r => r.Key == "skills:1").Values["name"]);
        var flags = new MistModules.Localisation.TranslationService(translationDb).Load("skills", 1, "ko");
        Assert.False(Assert.Single(flags, r => r.Id == 1).NeedsReview);
        Assert.True(Assert.Single(flags, r => r.Id == 4).NeedsReview);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void SkillRenameSynchronizesBaseAndEnglish(long id, bool editBase)
    {
        var service = new SkillsService(_db);
        var original = service.Load(id);
        var key = editBase ? $"skills:{id}" : "localized_texts:1";
        var saved = service.Apply(original, Edit(original, key, editBase ? "name" : "en_us", "Alchemist's Skill"));
        Assert.Equal("Alchemist's Skill", saved.Name);
        Assert.Equal("Alchemist's Skill", saved.Records.Single(r => r.Key == $"skills:{id}").Values["name"]);
        var names = saved.Records.Where(r => r.Table == "localized_texts"
            && EntityValue.Format(r.Values["tbl_column_name"]) == "name").ToList();
        Assert.NotEmpty(names);
        Assert.All(names, row => Assert.Equal("Alchemist's Skill", row.Values["en_us"]));
        if (id == 1) Assert.Equal("raw skill", names.Single(r => r.Id == 1).Values["ko"]);
    }

    [Fact]
    public void NonNameSkillEditDoesNotSynchronizeExistingMismatch()
    {
        var service = new SkillsService(_db);
        var original = service.Load(1);
        var saved = service.Apply(original, Edit(original, "skills:1", "mana_cost", 25L));
        Assert.Equal("raw skill", saved.Records.Single(r => r.Key == "skills:1").Values["name"]);
        Assert.Equal("Fireball", saved.Name);
    }

    [Fact]
    public void ConflictingSkillNamesRollBack()
    {
        var service = new SkillsService(_db);
        var original = service.Load(1);
        var edited = Edit(original, "skills:1", "name", "Base");
        edited.Single(r => r.Key == "localized_texts:1").Values["en_us"] = "English";
        Assert.Throws<ArgumentException>(() => service.Apply(original, edited));
        Assert.Equal("Fireball", service.Load(1).Name);
        Assert.Equal("raw skill", service.Load(1).Records.Single(r => r.Key == "skills:1").Values["name"]);
    }

    [Theory]
    [InlineData(false, "Fireball", "100%_skill")]
    [InlineData(true, "Oak tree", "100%_doodad")]
    public void SearchUsesNamesIdsLiteralTextAndUniqueCursorResults(bool doodads, string name, string raw)
    {
        EntityService s = doodads ? new DoodadsService(_db) : new SkillsService(_db);
        Assert.Equal(1, Assert.Single(s.Search(name).Rows).Id);
        Assert.Equal(1, Assert.Single(s.Search("1").Rows, r => r.Id == 1).Id);
        Assert.Equal(raw, Assert.Single(s.Search("%_").Rows).Name);
        Assert.Empty(s.Search("' OR 1=1 --").Rows);
        var first = s.Search(""); var second = s.Search("", first.Rows[^1].Id, false); var third = s.Search("", second.Rows[^1].Id, false);
        Assert.Equal(1007, first.Total); Assert.Equal(-1, second.Total); Assert.Equal(500, first.Rows.Count);
        Assert.Equal(500, second.Rows.Count); Assert.Equal(7, third.Rows.Count);
        Assert.Equal(1007, first.Rows.Concat(second.Rows).Concat(third.Rows).Select(r => r.Id).Distinct().Count());
    }
    [Fact]
    public void SkillsTraverseTypedEffectsPlotAndTypedOwnersWithoutDuplicatingSharedRows()
    {
        var detail = new SkillsService(_db).Load(1);
        Assert.Single(detail.Records, r => r.Key == "damage_effects:7");
        Assert.DoesNotContain(detail.Records, r => r.Table == "heal_effects" || r.Key == "effects:21" || r.Key == "skill_modifiers:2" || r.Key == "unit_reqs:3");
        Assert.Contains(detail.Records, r => r.Key == "plot_effects:800");
        Assert.Contains(detail.Records, r => r.Key == "unit_reqs:4");
        Assert.Contains(detail.Notes, n => n.Contains("items.use_skill_id"));
        Assert.Equal("Fireball", detail.Name);
    }
    [Fact]
    public void DoodadsKeepInteractionAndPhaseDispatchSeparateAndTypedOwners()
    {
        var detail = new DoodadsService(_db).Load(1);
        Assert.Contains(detail.Records, r => r.Key == "doodad_func_loot_packs:6");
        Assert.Contains(detail.Records, r => r.Key == "doodad_func_growths:6");
        Assert.Contains(detail.Records, r => r.Key == "unit_reqs:1");
        Assert.DoesNotContain(detail.Records, r => r.Key == "unit_reqs:2" || r.Key == "doodad_func_groups:32");
        Assert.Contains(detail.Notes, n => n.Contains("item_spawn_doodads.doodad_id"));
    }
    [Fact]
    public void ApplySavesTypedValuesNullAndLocalizationTogether()
    {
        var s = new SkillsService(_db); var detail = s.Load(1);
        var rows = Edit(detail, "skills:1", "cooldown_time", "250");
        rows = Edit(detail with { Records = rows }, "damage_effects:7", "damage", "42.75");
        rows = Edit(detail with { Records = rows }, "skills:1", "show", "false");
        rows = Edit(detail with { Records = rows }, "skills:1", "plot_id", null);
        rows = Edit(detail with { Records = rows }, "localized_texts:1", "en_us", "New Fireball");
        var saved = s.Apply(detail, rows);
        Assert.Equal("New Fireball", saved.Name);
        Assert.Equal(250L, saved.Records[0].Values["cooldown_time"]);
        Assert.Equal("f", saved.Records[0].Values["show"]);
        Assert.Null(saved.Records[0].Values["plot_id"]);
        Assert.Equal(42.75, saved.Records.Single(r => r.Key == "damage_effects:7").Values["damage"]);
        Assert.DoesNotContain(saved.Records, r => r.Table == "plots");
    }
    [Theory]
    [InlineData("mana_cost", "oops")]
    [InlineData("mana_cost", null)]
    [InlineData("show", "maybe")]
    [InlineData("plot_id", "777")]
    public void InvalidChangesRollBackEarlierUpdates(string column, string? value)
    {
        var s = new SkillsService(_db); var original = s.Load(1);
        var rows = Edit(original, "skills:1", "name", "Should roll back");
        rows = Edit(original with { Records = rows }, "skills:1", column, value);
        Assert.Throws<ArgumentException>(() => s.Apply(original, rows));
        Assert.True(EntityService.SameSnapshot(original, s.Load(1)));
    }
    [Fact]
    public void LateInvalidRelatedRowRollsBackParentWrite()
    {
        var s = new SkillsService(_db); var original = s.Load(1);
        var rows = Edit(original, "skills:1", "mana_cost", "30");
        rows = Edit(original with { Records = rows }, "damage_effects:7", "damage", "NaN");
        Assert.Throws<ArgumentException>(() => s.Apply(original, rows));
        Assert.True(EntityService.SameSnapshot(original, s.Load(1)));
    }
    [Theory]
    [InlineData("UPDATE damage_effects SET damage=999 WHERE id=7")]
    [InlineData("INSERT INTO skill_effects VALUES(12,1,21,100)")]
    [InlineData("UPDATE localized_texts SET en_us='Other name' WHERE id=1")]
    public void ApplyRejectsConcurrentGraphChanges(string mutation)
    {
        var s = new SkillsService(_db); var original = s.Load(1); Execute(mutation);
        Assert.Throws<InvalidOperationException>(() => s.Apply(original, Edit(original, "skills:1", "mana_cost", 90)));
        Assert.Equal(10L, s.Load(1).Records[0].Values["mana_cost"]);
    }
    [Fact]
    public void IdentityAndBehaviorOwnershipCannotBeEditedOrInjected()
    {
        var s = new SkillsService(_db); var original = s.Load(1);
        Assert.Throws<ArgumentException>(() => s.Apply(original, Edit(original, "skill_effects:10", "skill_id", 2)));
        Assert.Throws<ArgumentException>(() => s.Apply(original, Edit(original, "effects:20", "actual_type", "HealEffect")));
        var forged = original.Records.ToList(); forged.Add(forged[0] with { Table = "heal_effects", Id = 7 });
        Assert.Throws<ArgumentException>(() => s.Apply(original, forged));
    }
    [Fact]
    public void DoodadPhaseReferencesStayWithinSelectedDefinition()
    {
        var s = new DoodadsService(_db); var original = s.Load(1);
        Assert.Throws<ArgumentException>(() => s.Apply(original, Edit(original, "doodad_funcs:40", "next_phase", 32)));
        Assert.Equal(-1L, s.Apply(original, Edit(original, "doodad_funcs:40", "next_phase", -1)).Records.Single(r => r.Key == "doodad_funcs:40").Values["next_phase"]);
    }
    [Fact]
    public void UnknownOrMissingBehaviorIsVisibleWithoutGuessingTables()
    {
        Execute("UPDATE effects SET actual_type='UnknownEffect' WHERE id=20");
        var s = new SkillsService(_db); Assert.Contains(s.Load(1).Notes, n => n.Contains("Unmapped behavior"));
        Execute("UPDATE effects SET actual_type='DamageEffect',actual_id=999 WHERE id=20");
        Assert.Contains(s.Load(1).Notes, n => n.Contains("Missing behavior"));
    }
    public void Dispose() { _db.Dispose();
        _app.Dispose(); Directory.Delete(_folder, true); }
}
