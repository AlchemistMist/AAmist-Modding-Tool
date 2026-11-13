// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.DataWindow;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Buffs;
using MistModules.Buffs.Services;
using MistModules.Contracts;
using MistModules.Doodads;
using MistModules.Skills;
using MistTests.Helpers;

namespace MistTests.Entities;

public sealed class BuffsServiceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"MistBuffs_{Guid.NewGuid()}.sqlite3");
    private readonly GameDatabase _db;
    private readonly BuffsService _service;
    public BuffsServiceTests()
    {
        EntityServiceTests.CreateDatabase(_path); AddBuffs(_path);
        _db = new(_path); _db.Open(); _service = new(_db);
    }
    internal static void AddBuffs(string path)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False"); c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE buffs(id INTEGER PRIMARY KEY,name TEXT,duration INTEGER,icon_id INTEGER);
            CREATE TABLE icons(id INTEGER PRIMARY KEY,filename TEXT);
            CREATE TABLE buff_tick_effects(id INTEGER PRIMARY KEY,buff_id INTEGER,effect_id INTEGER);
            CREATE TABLE buff_triggers(id INTEGER PRIMARY KEY,buff_id INTEGER,effect_id INTEGER,enable BOOLEAN,delay_time INTEGER);
            CREATE TABLE buff_skills(id INTEGER PRIMARY KEY,buff_id INTEGER,skill_id INTEGER,enable BOOLEAN);
            CREATE TABLE buff_swap_skills(id INTEGER PRIMARY KEY,buff_id INTEGER,origin_skill_id INTEGER,new_skill_id INTEGER);
            CREATE TABLE buff_passive_buffs(id INTEGER PRIMARY KEY,buff_id INTEGER,passive_buff_id INTEGER);
            CREATE TABLE unit_modifiers(id INTEGER PRIMARY KEY,owner_id INTEGER,owner_type TEXT,value INTEGER);
            INSERT INTO buffs VALUES(1,'raw buff',1000,9),(2,'100%_buff',2000,NULL);
            INSERT INTO icons VALUES(9,'buff.dds');
            INSERT INTO buff_tick_effects VALUES(10,1,20);
            INSERT INTO buff_triggers VALUES(11,1,20,'f',-3000),(12,2,21,'t',0);
            INSERT INTO buff_skills VALUES(1,1,2,'f');
            INSERT INTO buff_swap_skills VALUES(1,1,1,2);
            INSERT INTO buff_passive_buffs VALUES(1,1,99);
            INSERT INTO unit_modifiers VALUES(1,1,'Buff',10),(2,1,'Item',20),(3,7,'DamageEffect',30);
            INSERT INTO unit_reqs VALUES(5,10,'BuffTickEffect',1),(6,11,'BuffTrigger',2),(7,11,'Skill',3);
            INSERT INTO localized_texts VALUES(5000,'buffs','name',1,'Burning',''),(5001,'buffs','desc',1,'Fire damage','');
            WITH RECURSIVE n(id) AS (SELECT 100 UNION ALL SELECT id+1 FROM n WHERE id<1104)
                INSERT INTO buffs SELECT id,'Buff '||id,1000,NULL FROM n;
            """;
        cmd.ExecuteNonQuery();
    }
    [Fact]
    public void SearchUsesLocalizationLiteralTextAnd500RowCursorBatches()
    {
        Assert.Equal(1, Assert.Single(_service.Search("Burning").Rows).Id);
        Assert.Equal(2, Assert.Single(_service.Search("%_").Rows).Id);
        Assert.Empty(_service.Search("' OR 1=1 --").Rows);
        var a = _service.Search(""); var b = _service.Search("", a.Rows[^1].Id, false);
        var c = _service.Search("", b.Rows[^1].Id, false);
        Assert.Equal(1007, a.Total); Assert.Equal(-1, b.Total);
        Assert.Equal(500, a.Rows.Count); Assert.Equal(500, b.Rows.Count); Assert.Equal(7, c.Rows.Count);
        Assert.Equal(1007, a.Rows.Concat(b.Rows).Concat(c.Rows).Select(r => r.Id).Distinct().Count());
        Assert.Equal("buff.dds", _service.GetIcons([1, 2])[1]);
        Assert.Null(_service.GetIcons([1, 2])[2]);
    }
    [Fact]
    public void LoadKeepsDisabledRowsTypedOwnersAndSharedEffects()
    {
        var d = _service.Load(1); Assert.Equal("Burning", d.Name);
        Assert.Single(d.Records, r => r.Key == "damage_effects:7");
        Assert.Contains(d.Records, r => r.Key == "buff_triggers:11");
        Assert.Contains(d.Records, r => r.Key == "buff_skills:1");
        Assert.Contains(d.Records, r => r.Key == "buff_swap_skills:1");
        Assert.Contains(d.Records, r => r.Key == "buff_passive_buffs:1");
        Assert.Contains(d.Records, r => r.Key == "unit_modifiers:1");
        Assert.Contains(d.Records, r => r.Key == "unit_modifiers:3");
        Assert.Contains(d.Records, r => r.Key == "skill_modifiers:2");
        Assert.Contains(d.Records, r => r.Key == "unit_reqs:5");
        Assert.Contains(d.Records, r => r.Key == "unit_reqs:6");
        Assert.DoesNotContain(d.Records, r => r.Key is "unit_modifiers:2" or "skill_modifiers:1" or "unit_reqs:7" or "buff_triggers:12" || r.Table == "skills" || r.Table == "heal_effects");
    }
    [Fact]
    public void ApplySavesBuffAndTriggerAndRejectsStaleDraftsAndOwnershipChanges()
    {
        var d = _service.Load(1);
        var draft = d.Records.Select(r => r with { Values = r.Values.ToDictionary(v => v.Key,
            v => r.Key == "buffs:1" && v.Key == "duration" ? 5000L :
                r.Key == "buff_triggers:11" && v.Key == "enable" ? (object?)"t" : v.Value) }).ToList();
        var saved = _service.Apply(d, draft);
        Assert.Equal(5000L, saved.Records.Single(r => r.Key == "buffs:1").Values["duration"]);
        Assert.Equal("t", saved.Records.Single(r => r.Key == "buff_triggers:11").Values["enable"]);
        Assert.Throws<InvalidOperationException>(() => _service.Apply(d, draft));
        var changedOwner = saved.Records.Select(r => r with { Values = r.Values.ToDictionary(v => v.Key,
            v => r.Key == "buff_triggers:11" && v.Key == "buff_id" ? 2L : v.Value) }).ToList();
        Assert.Throws<ArgumentException>(() => _service.Apply(saved, changedOwner));
    }
    [Fact]
    public void ModuleBarPlacesBuffsImmediatelyAfterSkills()
    {
        var entries = ModuleBarBuilder.Build(new IModule[] { new DoodadsModule(), new BuffsModule(), new SkillsModule() });
        Assert.Equal(new[] { "skills", "buffs", "doodads" }, entries.Select(e => e!.ModuleId));
    }
    [SkippableFact]
    public void RealDatabaseSearchAndRelationshipsMatchStoredRows()
    {
        var path = Path.Combine(ProjectTestHelper.RepoRoot, "MistBin", "Mist_game_data", "db", "mist_compact.sqlite3");
        Skip.IfNot(File.Exists(path), "Local game database is unavailable.");
        using var db = new GameDatabase(path); db.Open(); var service = new BuffsService(db);
        var page = service.Search(""); Assert.Equal(500, page.Rows.Count);
        using var c = db.OpenConnection(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT buff_id FROM buff_triggers WHERE buff_id IN (SELECT id FROM buffs) LIMIT 1";
        var id = Convert.ToInt64(cmd.ExecuteScalar()); var detail = service.Load(id);
        Assert.Contains(detail.Records, r => r.Table == "buff_triggers");
        Assert.DoesNotContain(detail.Notes, n => n.StartsWith("Unavailable relationship:"));
        Assert.Equal(500, service.GetIcons(page.Rows.Select(r => r.Id).ToArray()).Count);
    }
    public void Dispose() { _db.Dispose(); File.Delete(_path); }
}
