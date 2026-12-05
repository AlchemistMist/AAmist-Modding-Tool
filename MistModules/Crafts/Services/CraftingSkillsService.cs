// Author: AAmistAI
using MistCore.Localisation;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;

namespace MistModules.Crafts.Services;

public sealed record CraftingSkillFilter(long? Actability = null, CraftCategoryFilter? Categories = null);
public sealed record CraftingActability(long? Id, string Name);

/// <summary>The Skills editor graph with search restricted to skills referenced by recipes.</summary>
public sealed class CraftingSkillsService : EntityService
{
    private readonly GameDatabase _database;
    public CraftingSkillsService(GameDatabase database, EntityProfile skillsProfile) : base(database, skillsProfile)
        => _database = database;
    public CraftingSkillFilter Filter { get; set; } = new();

    public override EntityPage Search(string query, long? afterId = null, bool includeTotal = true)
    {
        var selected = Filter;
        var parameters = new Dictionary<string, object?>();
        var where = " AND p.id IN (SELECT c.skill_id FROM crafts c " + CraftService.CategoryJoins + " WHERE c.skill_id IS NOT NULL";
        for (var level = 0; level < 4; level++)
        {
            if (selected.Categories?.At(level) is not { } category) continue;
            var column = $"cat_{"abcd"[level]}.id";
            where += category == -1 ? $" AND {column} IS NULL" : $" AND {column}=$category{level}";
            if (category != -1) parameters[$"$category{level}"] = category;
        }
        where += ")";
        // Unassigned generic craft skills have no recipe category yet. Keep category filters recipe-based.
        if (!Enumerable.Range(0, 4).Any(level => selected.Categories?.At(level) is not null))
        {
            using var connection = _database.OpenConnection();
            where = " AND (" + where[5..] + " OR " + CraftService.GenericCraftSkillPredicate(connection, "p") + ")";
        }
        if (selected.Actability is { } actability)
        {
            where += actability == -1 ? " AND p.actability_group_id IS NULL" : " AND p.actability_group_id=$actability";
            if (actability != -1) parameters["$actability"] = actability;
        }
        return SearchFiltered(query, afterId, includeTotal, where, parameters);
    }

    public List<CraftingActability> GetActabilities()
    {
        using var c = _database.OpenConnection();
        using var tx = c.BeginTransaction(deferred: true);
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "PRAGMA table_info(actability_groups)";
        bool hasNames;
        using (var r = cmd.ExecuteReader())
        {
            hasNames = false;
            while (r.Read()) if (r.GetString(1) == "name") hasNames = true;
        }
        var generic = CraftService.GenericCraftSkillPredicate(c, "s", tx);
        cmd.CommandText = hasNames ? $"""
            WITH names AS MATERIALIZED (SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE tbl_name='actability_groups' AND tbl_column_name='name' GROUP BY idx)
            SELECT DISTINCT s.actability_group_id,COALESCE(n.name,a.name,'')
            FROM skills s LEFT JOIN actability_groups a ON a.id=s.actability_group_id LEFT JOIN names n ON n.idx=a.id
            WHERE (s.id IN (SELECT skill_id FROM crafts) OR {generic}) ORDER BY s.actability_group_id
            """ : $"SELECT DISTINCT s.actability_group_id,'' FROM skills s WHERE s.id IN (SELECT skill_id FROM crafts) OR {generic} ORDER BY s.actability_group_id";
        var options = new List<CraftingActability> { new(null, UiText.Get("Crafts.AllCraftingActabilitiesFilter")) };
        using (var reader = cmd.ExecuteReader())
        while (reader.Read())
        {
            if (reader.IsDBNull(0)) { options.Add(new(-1, UiText.Get("Crafts.NoCraftingActabilityFilter"))); continue; }
            var id = reader.GetInt64(0); var name = reader.GetString(1);
            options.Add(new(id, name.Length == 0 ? UiText.Format("Crafts.CraftingActabilityNumberLabel", id) : $"{name} (#{id})"));
        }
        tx.Commit(); return options;
    }
}
