// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;

namespace MistModules.Crafts.Services;

public sealed record CraftSkillOption(long Id, string Name, long Labor = 0)
{
    public string Display => UiText.Format("Crafts.RecipeSkillOptionWithLaborAndId", Name, Labor, Id);
}
public sealed record RecipeCategoryOption(long? C, long? D, string Name);

public sealed partial class CraftService
{
    public const string GenericCraftSkillTagName = "Mist: Generic Craft Skills";

    internal static string GenericCraftSkillPredicate(Microsoft.Data.Sqlite.SqliteConnection connection, string alias, Microsoft.Data.Sqlite.SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('tags','tagged_skills')";
        if (Convert.ToInt64(command.ExecuteScalar()) != 2) return "0";
        return $"{alias}.id IN (SELECT ts.skill_id FROM tagged_skills ts JOIN tags t ON t.id=ts.tag_id WHERE t.name='{GenericCraftSkillTagName}')";
    }

    public List<CraftSkillOption> SearchCraftSkills(string query, long after = 0)
    {
        using var connection = database.OpenConnection(); using var command = connection.CreateCommand();
        var generic = GenericCraftSkillPredicate(connection, "s");
        command.CommandText = $"""
            WITH names AS (SELECT idx,MAX(NULLIF(en_us,'')) name FROM localized_texts
                WHERE tbl_name='skills' AND tbl_column_name='name' GROUP BY idx)
            SELECT s.id,COALESCE(n.name,s.name,''),COALESCE(s.consume_lp,0) FROM skills s LEFT JOIN names n ON n.idx=s.id
            WHERE s.id>$after AND (s.id IN (SELECT skill_id FROM crafts) OR {generic})
            AND ($query='' OR CAST(s.id AS TEXT)=$query OR instr(lower(COALESCE(n.name,s.name,'')),lower($query))>0)
            ORDER BY s.id LIMIT 500
            """;
        command.Parameters.AddWithValue("$after", after); command.Parameters.AddWithValue("$query", query.Trim());
        using var reader = command.ExecuteReader(); var result = new List<CraftSkillOption>();
        while (reader.Read()) result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        return result;
    }
    public List<CraftRecord> GetRecipeSkillInfo(long skillId)
    {
        using var connection = database.OpenConnection(); using var transaction = connection.BeginTransaction(deferred: true);
        var result = new List<CraftRecord>();
        AddSkillInfo(connection, transaction, new("", "crafts", "", [], new() { ["skill_id"] = skillId }), result);
        return result;
    }
    public decimal? GetRecipeSkillCastTime(long skillId)
    {
        using var connection = database.OpenConnection(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT casting_time FROM skills WHERE id=$id"; command.Parameters.AddWithValue("$id",skillId);
        var value = command.ExecuteScalar(); return value is null or DBNull ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
    }
    public List<RecipeCategoryOption> GetRecipeCategories()
    {
        var catalog = GetCategories(false);
        string Name(int level, long id) => catalog.Levels[level].FirstOrDefault(c => c.Id == id)?.Name ?? id.ToString(CultureInfo.InvariantCulture);
        using var connection = database.OpenConnection(); using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.id,NULL,b.id,a.id FROM craft_c_categories c
            LEFT JOIN craft_b_categories b ON b.id=c.craft_b_category_id LEFT JOIN craft_a_categories a ON a.id=b.craft_a_category_id
            UNION ALL SELECT c.id,d.id,b.id,a.id FROM craft_d_categories d
            JOIN craft_c_categories c ON c.id=d.craft_c_category_id
            LEFT JOIN craft_b_categories b ON b.id=c.craft_b_category_id LEFT JOIN craft_a_categories a ON a.id=b.craft_a_category_id
            """;
        var result = new List<RecipeCategoryOption> { new(null, null, UiText.Get("Crafts.NoRecipeCategory")) }; using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            long c = reader.GetInt64(0); long? d = reader.IsDBNull(1) ? null : reader.GetInt64(1);
            var parts = new List<string>();
            if (!reader.IsDBNull(3)) parts.Add(Name(0, reader.GetInt64(3)));
            if (!reader.IsDBNull(2)) parts.Add(Name(1, reader.GetInt64(2)));
            parts.Add(Name(2,c)); if (d is { } id) parts.Add(Name(3,id));
            result.Add(new(c,d,string.Join(" / ",parts)));
        }
        return result.OrderBy(r => r.Name).ToList();
    }
}
