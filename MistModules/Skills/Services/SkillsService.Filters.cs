// Author: AAmistAI
using MistCore.Db.Game.Editing;
using MistCore.Localisation;

namespace MistModules.Skills.Services;

public sealed record SkillSearchFilter(long? AbilityId = null, long? TagId = null);
public sealed record SkillFilterOption(long? Id, string Label);

public sealed partial class SkillsService
{
    public SkillSearchFilter Filter { get; set; } = new();

    public override EntityPage Search(string query, long? afterId = null, bool includeTotal = true)
    {
        var filter = Filter;
        var where = "";
        var parameters = new Dictionary<string, object?>();
        if (filter.AbilityId is { } ability)
        {
            where += " AND p.ability_id=$ability";
            parameters["$ability"] = ability;
        }
        if (filter.TagId is { } tag)
        {
            where += " AND EXISTS (SELECT 1 FROM tagged_skills ts WHERE ts.skill_id=p.id AND ts.tag_id=$tag)";
            parameters["$tag"] = tag;
        }
        return SearchFiltered(query, afterId, includeTotal, where, parameters);
    }

    public (List<SkillFilterOption> Abilities, List<SkillFilterOption> Tags) GetFilterOptions()
    {
        using var c = _database.OpenConnection();
        using var tx = c.BeginTransaction(deferred: true);
        bool HasColumn(string table, string column)
        {
            using var cmd = c.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = $"PRAGMA table_info({table})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) if (r.GetString(1) == column) return true;
            return false;
        }
        List<SkillFilterOption> Read(string table, string source, string all, bool ability)
        {
            var options = new List<SkillFilterOption> { new(null, all) };
            var named = HasColumn(table, "id") && HasColumn(table, "name");
            var localized = HasColumn("localized_texts", "en_us");
            using var cmd = c.CreateCommand(); cmd.Transaction = tx;
            var name = named ? "NULLIF(d.name,'')" : "NULL";
            // Group translations once instead of scanning localized_texts for every option.
            var prefix = "";
            if (localized)
            {
                prefix = "WITH names AS MATERIALIZED (SELECT idx,MAX(NULLIF(en_us,'')) AS name "
                    + "FROM localized_texts WHERE tbl_name=$table AND tbl_column_name='name' GROUP BY idx) ";
                name = $"COALESCE(n.name,{name})";
            }
            cmd.CommandText = prefix + $"SELECT s.id,COALESCE({name},$unnamed) FROM ({source}) s "
                + (named ? $"LEFT JOIN {table} d ON d.id=s.id " : "")
                + (localized ? "LEFT JOIN names n ON n.idx=s.id " : "")
                + "WHERE s.id IS NOT NULL ORDER BY s.id";
            cmd.Parameters.AddWithValue("$table", table);
            cmd.Parameters.AddWithValue("$unnamed", UiText.Get("Entities.UnnamedDefinitionLabel"));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0); var label = r.GetString(1);
                options.Add(new(id, ability ? UiText.Format("Entities.SkillAbilityFilterValue", id, label) : UiText.Format("Entities.SkillTagFilterValue", label, id)));
            }
            return options;
        }
        var abilities = HasColumn("skills", "ability_id")
            ? Read("enum_abilities", "SELECT DISTINCT ability_id AS id FROM skills", UiText.Get("Entities.AllAbilitiesFilterOption"), true)
            : [new SkillFilterOption(null, UiText.Get("Entities.AllAbilitiesFilterOption"))];
        var tags = HasColumn("tagged_skills", "tag_id") && HasColumn("tagged_skills", "skill_id")
            ? Read("tags", "SELECT DISTINCT ts.tag_id AS id FROM tagged_skills ts WHERE EXISTS (SELECT 1 FROM skills s WHERE s.id=ts.skill_id)", UiText.Get("Entities.AllSkillTagsFilterOption"), false)
            : [new SkillFilterOption(null, UiText.Get("Entities.AllSkillTagsFilterOption"))];
        tx.Commit(); return (abilities, tags);
    }
}
