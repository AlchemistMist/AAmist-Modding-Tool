// Author: AAmistAI
using MistCore.Db.Game.Editing;

namespace MistModules.Quests.Services;

public sealed record QuestSearchFilter(long? CategoryId = null, long? KindId = null, string[]? Tags = null, bool MatchAllTags = true);
public sealed record QuestFilterOption(long? Id, string Label);

public sealed partial class QuestsService
{
    public QuestSearchFilter Filter { get; set; } = new();

    public override EntityPage Search(string query, long? afterId = null, bool includeTotal = true)
    {
        var filter = Filter;
        var where = "";
        var parameters = new Dictionary<string, object?>();
        if (filter.CategoryId is { } category)
        {
            where += " AND p.category_id=$category";
            parameters["$category"] = category;
        }
        if (filter.KindId is { } kind)
        {
            where += " AND p.detail_id=$kind";
            parameters["$kind"] = kind;
        }
        if (filter.Tags is { Length: > 0 } tags)
        {
            var ids = GetTagIndex().Where(pair => filter.MatchAllTags ? tags.All(pair.Value.Contains) : tags.Any(pair.Value.Contains)).Select(pair => pair.Key);
            where += " AND p.id IN (SELECT CAST(value AS INTEGER) FROM json_each($tagIds))";
            parameters["$tagIds"] = System.Text.Json.JsonSerializer.Serialize(ids);
        }
        var page = SearchFiltered(query, afterId, includeTotal, where, parameters);
        var checks = DiagnoseBatch(page.Rows);
        return page with { Rows = page.Rows.Select(row => {
            var issues = checks[row.Id];
            var state = issues.Any(i => i.Severity == "Broken") ? "Broken" : issues.Any(i => i.Severity == "Disabled") ? "Disabled" : "";
            return row with { DiagnosticState = state, DiagnosticText = string.Join("\n", issues.Select(i => i.Severity + ": " + i.Message)) };
        }).ToList() };
    }

    public (List<QuestFilterOption> Categories, List<QuestFilterOption> Kinds) GetFilterOptions()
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
        List<QuestFilterOption> Read(string table, string source, string all)
        {
            var options = new List<QuestFilterOption> { new(null, all) };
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
            cmd.CommandText = prefix + $"SELECT s.id,COALESCE({name},'Unnamed') FROM ({source}) s "
                + (named ? $"LEFT JOIN {table} d ON d.id=s.id " : "")
                + (localized ? "LEFT JOIN names n ON n.idx=s.id " : "")
                + "WHERE s.id IS NOT NULL ORDER BY s.id";
            cmd.Parameters.AddWithValue("$table", table);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0); var label = r.GetString(1);
                options.Add(new(id, $"{label} (#{id})"));
            }
            return options;
        }
        var categories = Read("quest_categories", "SELECT DISTINCT category_id AS id FROM quest_contexts", "All categories");
        var kinds = new List<QuestFilterOption> { new(null, "All kinds") };
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT DISTINCT detail_id FROM quest_contexts WHERE detail_id IS NOT NULL ORDER BY detail_id";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                kinds.Add(new(id, $"{KindName(id)} (#{id})"));
            }
        }
        tx.Commit(); return (categories, kinds);
    }
    public static string KindName(long id) => id switch
    {
        1 => "Normal", 2 => "Main", 3 => "Saga", 4 => "Tutorial", 5 => "Hidden", 6 => "Task",
        7 => "Daily", 8 => "Livelihood", 9 => "Group", 10 => "Daily hunt", 11 => "Daily livelihood",
        12 => "Daily group", 13 => "Today", 14 => "Hero", 15 => "Weekly", 16 => "Expedition",
        _ => $"Unknown kind {id}"
    };
    public static string StageName(long id) => id switch
    {
        1 => "None", 2 => "Start", 3 => "Supply", 4 => "Progress", 5 => "Fail",
        6 => "Ready", 7 => "Drop", 8 => "Reward", _ => $"Unknown stage {id}"
    };
}
