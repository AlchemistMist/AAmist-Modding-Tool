// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Skills.Services;

namespace MistTests.Entities;

public sealed class SkillSimulationSourceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"MistSimulation_{Guid.NewGuid()}.sqlite3");
    private readonly GameDatabase _db;
    private readonly SkillsService _service;
    public SkillSimulationSourceTests()
    {
        using (var c = new SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            c.Open(); using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE skills(id INTEGER PRIMARY KEY,name TEXT,ability_id INTEGER,ability_level INTEGER DEFAULT 1,
                    level_step INTEGER DEFAULT 1,casting_time INTEGER DEFAULT 1000,cooldown_time INTEGER DEFAULT 2000,plot_id INTEGER,plot_only TEXT DEFAULT 'f');
                CREATE TABLE enum_abilities(id INTEGER PRIMARY KEY,name TEXT);
                INSERT INTO enum_abilities VALUES(7,'magic'),(10,'love');
                CREATE TABLE np_skills(id INTEGER PRIMARY KEY,owner_id INTEGER,skill_id INTEGER);
                CREATE TABLE skill_effects(id INTEGER PRIMARY KEY,skill_id INTEGER,effect_id INTEGER,start_level INTEGER,end_level INTEGER,enable TEXT);
                CREATE TABLE effects(id INTEGER PRIMARY KEY,actual_type TEXT,actual_id INTEGER);
                CREATE TABLE damage_effects(id INTEGER PRIMARY KEY,damage_type_id INTEGER);
                CREATE TABLE heal_effects(id INTEGER PRIMARY KEY,use_fixed_heal TEXT,fixed_min INTEGER,fixed_max INTEGER);
                CREATE TABLE plots(id INTEGER PRIMARY KEY);
                CREATE TABLE plot_events(id INTEGER PRIMARY KEY,plot_id INTEGER);
                CREATE TABLE plot_effects(id INTEGER PRIMARY KEY,event_id INTEGER,position INTEGER,actual_type TEXT,actual_id INTEGER);
                CREATE TABLE unit_formulas(id INTEGER PRIMARY KEY,kind_id INTEGER,owner_type_id INTEGER,formula TEXT);
                INSERT INTO skills(id,name,ability_id,plot_id) VALUES(1,'Flamebolt',7,10),(2,'Antithesis',10,NULL);
                INSERT INTO np_skills VALUES(1,100,1),(2,200,1),(3,200,2);
                INSERT INTO effects VALUES(1,'DamageEffect',1),(2,'HealEffect',1),(3,'DamageEffect',999);
                INSERT INTO damage_effects VALUES(1,2);
                INSERT INTO heal_effects VALUES(1,'t',50,50);
                INSERT INTO skill_effects VALUES(1,1,1,1,99,'t'),(2,1,3,1,99,'t'),(3,2,2,1,99,'t');
                INSERT INTO plots VALUES(10);
                INSERT INTO plot_events VALUES(11,10),(12,10);
                INSERT INTO plot_effects VALUES(1,11,1,'DamageEffect',1),(2,12,1,'DamageEffect',1);
                INSERT INTO unit_formulas VALUES(12,12,0,'(ab_level * 1.6 + 8) * 3');
                WITH RECURSIVE n(id) AS (SELECT 100 UNION ALL SELECT id+1 FROM n WHERE id<1104)
                    INSERT INTO skills(id,name,ability_id) SELECT id,'NPC skill '||id,7 FROM n;
                INSERT INTO np_skills SELECT id,id,id FROM skills WHERE id>=100;
                """;
            cmd.ExecuteNonQuery();
        }
        _db = new(_path); _db.Open(); _service = new(_db);
    }

    [Fact]
    public void NpcAssignmentsDoNotDuplicateSkillsAndCursorPagesStayFiltered()
    {
        var first = _service.SearchSimulationSkills("", 7, true);
        var second = _service.SearchSimulationSkills("", 7, true, first.Rows[^1].Id, false);
        var third = _service.SearchSimulationSkills("", 7, true, second.Rows[^1].Id, false);
        Assert.Equal(1006, first.Total);
        Assert.Equal(500, first.Rows.Count); Assert.Equal(500, second.Rows.Count); Assert.Equal(6, third.Rows.Count);
        Assert.Equal(1006, first.Rows.Concat(second.Rows).Concat(third.Rows).Select(r => r.Id).Distinct().Count());
        Assert.Single(_service.SearchSimulationSkills("Antithesis", 10, true).Rows);
        Assert.Empty(_service.SearchSimulationSkills("Antithesis", 7, true).Rows);
    }

    [Fact]
    public void SimulationRequestsDoNotMutateEditorFilters()
    {
        _service.Filter = new(10);
        Assert.Equal(1006, _service.SearchSimulationSkills("", 7, false).Total);
        Assert.Equal(new SkillSearchFilter(10), _service.Filter);
        Assert.Single(_service.Search("").Rows);
    }

    [Fact]
    public void LoaderPreservesPlotOccurrencesAndReportsMissingDefinitions()
    {
        var skill = _service.LoadSimulationSkill(1);
        Assert.Equal("Flamebolt", skill.Name);
        Assert.Equal(1000, skill.CastingMilliseconds);
        Assert.Equal(4, skill.Effects.Count);
        Assert.Equal(2, skill.Effects.Count(e => e.Origin.StartsWith("Plot event")));
        Assert.Contains(skill.Effects, e => e.DefinitionId == 999 && e.Definition is null);
        Assert.Equal("(ab_level * 1.6 + 8) * 3", skill.LevelDpsFormula);
        Assert.Equal(1007, _service.SearchSimulationSkills("", null, false).Total);
    }

    [Fact]
    public void LoaderReadsCastingGrowthAndSelectedWeaponSlot()
    {
        using var c = _db.OpenConnection(false); using var cmd = c.CreateCommand();
        cmd.CommandText = "ALTER TABLE skills ADD COLUMN casting_inc INTEGER; ALTER TABLE skills ADD COLUMN weapon_gcd_id INTEGER; UPDATE skills SET casting_inc=125,weapon_gcd_id=18 WHERE id=1";
        cmd.ExecuteNonQuery();
        var skill = _service.LoadSimulationSkill(1);
        Assert.Equal(125, skill.CastingIncrement);
        Assert.Equal(18, skill.WeaponGcdId);
    }

    [Fact]
    public void AbilitiesComeFromSkillDataAndHealingIsTyped()
    {
        Assert.Contains(_service.GetSimulationAbilities(), a => a.Id == 7 && a.Label.Contains("magic"));
        Assert.Equal("HealEffect", Assert.Single(_service.LoadSimulationSkill(2).Effects).Kind);
    }

    [Fact]
    public void IconLookupUsesSkillIconIdAndAllowsMissingIcons()
    {
        using var c = _db.OpenConnection(false); using var cmd = c.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE skills ADD COLUMN icon_id INTEGER;
            CREATE TABLE icons(id INTEGER PRIMARY KEY,filename TEXT);
            INSERT INTO icons VALUES(1377,'icon_skill_magic01.dds');
            UPDATE skills SET icon_id=1377 WHERE id=1;
            UPDATE skills SET icon_id=999 WHERE id=2;
            """;
        cmd.ExecuteNonQuery();
        var icons = _service.GetSimulationSkillIcons([1, 2, 1, 999999]);
        Assert.Equal("icon_skill_magic01.dds", icons[1]);
        Assert.Null(icons[2]);
        Assert.Equal(2, icons.Count);
    }

    [Fact]
    public void DatabasesWithoutIconMetadataStillSupportSearch()
    {
        Assert.Empty(_service.GetSimulationSkillIcons([1, 2]));
        Assert.Single(_service.SearchSimulationSkills("Flamebolt", 7, false).Rows);
    }

    public void Dispose()
    {
        _db.Dispose();
        foreach (var suffix in new[] { "", "-wal", "-shm" }) if (File.Exists(_path + suffix)) File.Delete(_path + suffix);
    }
}
