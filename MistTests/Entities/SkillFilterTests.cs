// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Skills.Services;

using MistTests.Helpers;

namespace MistTests.Entities;

public sealed class SkillFilterTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"MistSkillFilters_{Guid.NewGuid()}.sqlite3");
    private readonly GameDatabase _db;
    public SkillFilterTests()
    {
        EntityServiceTests.CreateDatabase(_path);
        _db = new(_path); _db.Open();
        using var c = CompactFixture.OpenSeedConnection(_db); using var cmd = c.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE skills ADD COLUMN ability_id INTEGER;
            UPDATE skills SET ability_id=1;
            UPDATE skills SET ability_id=0 WHERE id=2;
            UPDATE skills SET ability_id=99 WHERE id=1;
            CREATE TABLE enum_abilities(id INTEGER PRIMARY KEY,name TEXT);
            INSERT INTO enum_abilities VALUES(0,'general'),(1,'fight');
            CREATE TABLE tags(id INTEGER PRIMARY KEY,name TEXT);
            INSERT INTO tags VALUES(7,'Potion'),(8,'Heal');
            CREATE TABLE tagged_skills(id INTEGER PRIMARY KEY,skill_id INTEGER,tag_id INTEGER);
            INSERT INTO tagged_skills VALUES(1,1,7),(2,1,7),(3,2,7),(4,1,8),(5,1,999),(6,99999,8);
            WITH RECURSIVE n(id) AS (SELECT 100 UNION ALL SELECT id+1 FROM n WHERE id<1104)
                INSERT INTO tagged_skills SELECT id,id,7 FROM n;
            INSERT INTO localized_texts VALUES(99,'tags','name',7,'Potions','');
            """;
        cmd.ExecuteNonQuery();
    }
    [Fact]
    public void CombinedFiltersKeepTotalsAndCursorPagesUnique()
    {
        var s = new SkillsService(_db) { Filter = new(1, 7) };
        var first = s.Search(""); var second = s.Search("", first.Rows[^1].Id, false);
        var third = s.Search("", second.Rows[^1].Id, false);
        Assert.Equal(1005, first.Total);
        Assert.Equal(500, first.Rows.Count); Assert.Equal(500, second.Rows.Count); Assert.Equal(5, third.Rows.Count);
        Assert.Equal(1005, first.Rows.Concat(second.Rows).Concat(third.Rows).Select(r => r.Id).Distinct().Count());
        Assert.Empty(s.Search("Fireball").Rows);
        s.Filter = new(null, 7);
        Assert.Equal(1007, s.Search("").Total);
        Assert.Equal(1, Assert.Single(s.Search("Fireball").Rows).Id);
        s.Filter = new(0);
        Assert.Equal(2, Assert.Single(s.Search("").Rows).Id);
        s.Filter = new(99, 8);
        Assert.Equal(1, Assert.Single(s.Search("").Rows).Id);
        s.Filter = new();
        Assert.Equal(1007, s.Search("").Total);
    }
    [Fact]
    public void OptionsUseEnumNamesLocalizedTagsAndKeepUnknownIds()
    {
        var options = new SkillsService(_db).GetFilterOptions();
        Assert.Equal("All abilities", options.Abilities[0].Label);
        Assert.Contains(options.Abilities, o => o.Id == 0 && o.Label == "0 - general");
        Assert.Contains(options.Abilities, o => o.Id == 1 && o.Label == "1 - fight");
        Assert.Contains(options.Abilities, o => o.Id == 99 && o.Label == "99 - Unnamed");
        Assert.Contains(options.Tags, o => o.Id == 7 && o.Label == "Potions (#7)");
        Assert.Contains(options.Tags, o => o.Id == 999 && o.Label == "Unnamed (#999)");
        Assert.Equal(options.Tags.Count, options.Tags.Select(o => o.Id).Distinct().Count());
    }
    [Fact]
    public void OptionsGroupDuplicateTranslationsAndFallBackForBlankNames()
    {
        using (var c = CompactFixture.OpenSeedConnection(_db))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO localized_texts VALUES(100,'tags','name',7,'Z Potions',''),
                    (101,'tags','name',7,'',''),(102,'tags','name',8,'',''),
                    (103,'tags','desc',8,'Not a name',''),(104,'items','name',8,'Wrong table','');
                """;
            cmd.ExecuteNonQuery();
        }
        var options = new SkillsService(_db).GetFilterOptions();
        Assert.Equal("Z Potions (#7)", Assert.Single(options.Tags, o => o.Id == 7).Label);
        Assert.Equal("Heal (#8)", Assert.Single(options.Tags, o => o.Id == 8).Label);
    }
    public void Dispose()
    {
        _db.Dispose();
        File.Delete(_path); File.Delete(_path + "-wal"); File.Delete(_path + "-shm");
    }
}
