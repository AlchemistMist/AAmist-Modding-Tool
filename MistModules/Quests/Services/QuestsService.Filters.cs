// Author: AAmistAI
using MistCore.Localisation;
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
            var state = issues.Any(i => i.Severity == UiText.Get("Quests.BrokenDiagnosticSeverity")) ? UiText.Get("Quests.BrokenDiagnosticSeverity") : issues.Any(i => i.Severity == UiText.Get("Quests.DisabledDiagnosticSeverity")) ? UiText.Get("Quests.DisabledDiagnosticSeverity") : "";
            return row with { DiagnosticState = state, DiagnosticText = string.Join("\n", issues.Select(i => i.DisplayText)) };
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
            cmd.CommandText = prefix + $"SELECT s.id,COALESCE({name},$unnamed) FROM ({source}) s "
                + (named ? $"LEFT JOIN {table} d ON d.id=s.id " : "")
                + (localized ? "LEFT JOIN names n ON n.idx=s.id " : "")
                + "WHERE s.id IS NOT NULL ORDER BY s.id";
            cmd.Parameters.AddWithValue("$table", table);
            cmd.Parameters.AddWithValue("$unnamed", UiText.Get("Quests.UnnamedQuestFilterOption"));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0); var label = r.GetString(1);
                options.Add(new(id, $"{label} (#{id})"));
            }
            return options;
        }
        var categories = Read("quest_categories", "SELECT DISTINCT category_id AS id FROM quest_contexts", UiText.Get("Quests.AllQuestCategories"));
        var kinds = new List<QuestFilterOption> { new(null, UiText.Get("Quests.AllQuestKinds")) };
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
        1 => UiText.Get("Quests.KindNormal"), 2 => UiText.Get("Quests.KindMain"), 3 => UiText.Get("Quests.KindSaga"), 4 => UiText.Get("Quests.KindTutorial"), 5 => UiText.Get("Quests.KindHidden"), 6 => UiText.Get("Quests.KindTask"),
        7 => UiText.Get("Quests.KindDaily"), 8 => UiText.Get("Quests.KindLivelihood"), 9 => UiText.Get("Quests.KindGroup"), 10 => UiText.Get("Quests.KindDailyHunt"), 11 => UiText.Get("Quests.KindDailyLivelihood"),
        12 => UiText.Get("Quests.KindDailyGroup"), 13 => UiText.Get("Quests.KindToday"), 14 => UiText.Get("Quests.KindHero"), 15 => UiText.Get("Quests.KindWeekly"), 16 => UiText.Get("Quests.KindExpedition"),
        _ => UiText.Format("Quests.KindUnknown", id)
    };
    public static string StageName(long id) => id switch
    {
        1 => UiText.Get("Quests.StageNone"), 2 => UiText.Get("Quests.StageStart"), 3 => UiText.Get("Quests.StageSupply"), 4 => UiText.Get("Quests.StageProgress"), 5 => UiText.Get("Quests.StageFail"),
        6 => UiText.Get("Quests.QuestRequirementReady"), 7 => UiText.Get("Quests.StageDrop"), 8 => UiText.Get("Quests.StageReward"), _ => UiText.Format("Quests.StageUnknown", id)
    };
}
