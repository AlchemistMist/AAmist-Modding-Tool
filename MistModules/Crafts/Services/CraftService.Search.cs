// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;

namespace MistModules.Crafts.Services;

public sealed partial class CraftService
{
    internal const string CategoryJoins = """
        LEFT JOIN craft_d_categories cat_d ON cat_d.id=c.craft_d_category_id
        LEFT JOIN craft_c_categories cat_c ON cat_c.id=COALESCE(cat_d.craft_c_category_id, NULLIF(c.craft_c_category_id,0))
        LEFT JOIN craft_b_categories cat_b ON cat_b.id=cat_c.craft_b_category_id
        LEFT JOIN craft_a_categories cat_a ON cat_a.id=cat_b.craft_a_category_id
        """;

    public CraftCategoryCatalog GetCategories() => GetCategories(true);

    public CraftCategoryCatalog GetCategories(bool ensureIndexes)
    {
        if (ensureIndexes) EnsureDetailIndexes();
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var levels = new List<List<CraftCategory>>();
        foreach (var letter in "abcd")
        {
            var table = $"craft_{letter}_categories";
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"""
                WITH names AS (SELECT idx, MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                    WHERE tbl_name=$table AND tbl_column_name='name' GROUP BY idx)
                SELECT c.id, COALESCE(n.name,c.name) FROM {table} c LEFT JOIN names n ON n.idx=c.id
                ORDER BY c.ui_order,c.id
                """;
            command.Parameters.AddWithValue("$table", table);
            var categories = new List<CraftCategory>();
            using var reader = command.ExecuteReader();
            while (reader.Read()) categories.Add(new(reader.GetInt64(0), reader.GetString(1)));
            levels.Add(categories);
        }
        var paths = new List<CraftCategoryPath>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT cat_a.id,cat_b.id,cat_c.id,cat_d.id,COUNT(*) FROM crafts c " + CategoryJoins + " GROUP BY cat_a.id,cat_b.id,cat_c.id,cat_d.id";
            using var reader = command.ExecuteReader();
            while (reader.Read()) paths.Add(new(new(
                reader.IsDBNull(0) ? null : reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1),
                reader.IsDBNull(2) ? null : reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetInt64(3)), reader.GetInt64(4)));
        }
        transaction.Commit();
        return new(levels, paths);
    }

    public CraftPage Search(string text, int page = 1, int pageSize = 500,
        long? itemId = null, CraftItemRelation relation = CraftItemRelation.Any, long? actabilityLimit = null,
        CraftCategoryFilter? categories = null, bool searchRelatedItems = false,
        long? afterId = null, bool includeTotal = true, long? skillId = null, long? workbenchId = null)
        => SearchCore(text, page, pageSize, itemId, relation, actabilityLimit, null, categories, searchRelatedItems, afterId, includeTotal, skillId, workbenchId);

    public List<CraftRow> GetCraftsByIds(IEnumerable<long> craftIds)
    {
        var ids = craftIds.Distinct().ToArray();
        var found = ids.Chunk(200).SelectMany(batch => SearchCore("", 1, 500, null, CraftItemRelation.Any, null, batch).Rows)
            .ToDictionary(r => r.Id);
        return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    public List<CraftActabilityLevel> GetActabilityLevels()
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT actability_limit,COUNT(*) FROM crafts WHERE actability_limit IS NOT NULL GROUP BY actability_limit ORDER BY actability_limit";
        using var reader = command.ExecuteReader();
        var levels = new List<CraftActabilityLevel>();
        while (reader.Read()) levels.Add(new(reader.GetInt64(0), UiText.Format("Crafts.NamedRecipeCategoryCount", reader.GetInt64(0).ToString("N0", CultureInfo.InvariantCulture), reader.GetInt64(1)), reader.GetInt64(1)));
        return levels;
    }

    private CraftPage SearchCore(string text, int page, int pageSize, long? itemId,
        CraftItemRelation relation, long? actabilityLimit, long[]? craftIds, CraftCategoryFilter? categories = null,
        bool searchRelatedItems = false, long? afterId = null, bool includeTotal = true, long? skillId = null, long? workbenchId = null)
    {
        if (page < 1 || pageSize is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(page));
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var names = """
            WITH names AS MATERIALIZED (
                SELECT idx, MAX(NULLIF(en_us,'')) AS title FROM localized_texts
                WHERE tbl_name='crafts' AND tbl_column_name='title' GROUP BY idx),
            related AS MATERIALIZED (
                SELECT craft_id FROM craft_products WHERE $item IS NOT NULL AND item_id=$item AND $relation IN (0,1)
                UNION SELECT craft_id FROM craft_materials WHERE $item IS NOT NULL AND item_id=$item AND $relation IN (0,2)),
            item_names AS MATERIALIZED (
                SELECT idx, MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE $relatedText=1 AND $text<>'' AND tbl_name='items' AND tbl_column_name='name' GROUP BY idx),
            matching_items AS MATERIALIZED (
                SELECT i.id FROM items i LEFT JOIN item_names n ON n.idx=i.id
                WHERE $relatedText=1 AND $text<>''
                    AND (i.id=$id OR i.name LIKE $pattern ESCAPE '\' OR n.name LIKE $pattern ESCAPE '\')),
            text_related AS MATERIALIZED (
                SELECT craft_id FROM craft_products WHERE $relation IN (0,1) AND item_id IN (SELECT id FROM matching_items)
                UNION SELECT craft_id FROM craft_materials WHERE $relation IN (0,2) AND item_id IN (SELECT id FROM matching_items))
            """;
        var filter = """
            FROM crafts c LEFT JOIN names n ON n.idx=c.id
            WHERE ($text='' OR c.id=$id OR c.title LIKE $pattern ESCAPE '\' OR n.title LIKE $pattern ESCAPE '\'
                OR ($relatedText=1 AND c.id IN (SELECT craft_id FROM text_related)))
            AND ($item IS NULL OR c.id IN (SELECT craft_id FROM related))
            AND ($actability IS NULL OR c.actability_limit=$actability)
            AND ($skill IS NULL OR c.skill_id=$skill)
            """;
        text = text.Trim();
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$id", long.TryParse(text, out var id) ? id : -1);
        command.Parameters.AddWithValue("$pattern", "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%");
        command.Parameters.AddWithValue("$item", (object?)itemId ?? DBNull.Value);
        command.Parameters.AddWithValue("$relation", (int)relation);
        command.Parameters.AddWithValue("$actability", (object?)actabilityLimit ?? DBNull.Value);
        command.Parameters.AddWithValue("$relatedText", searchRelatedItems ? 1 : 0);
        command.Parameters.AddWithValue("$skill", (object?)skillId ?? DBNull.Value);
        if (workbenchId is { } benchId)
        {
            names += ",workbench_links AS MATERIALIZED (" + WorkbenchService.LinkQuery + ")";
            filter += " AND c.id IN (SELECT craft_id FROM workbench_links WHERE doodad_id=$bench)";
            command.Parameters.AddWithValue("$bench", benchId);
        }
        if (categories is not null)
        {
            filter = filter.Replace("LEFT JOIN names", CategoryJoins + " LEFT JOIN names");
            for (var level = 0; level < 4; level++)
            {
                if (categories.At(level) is not { } category) continue;
                var column = $"cat_{"abcd"[level]}.id";
                if (category == -1) filter += $" AND {column} IS NULL";
                else
                {
                    filter += $" AND {column}=$category{level}";
                    command.Parameters.AddWithValue($"$category{level}", category);
                }
            }
        }
        var idFilter = "";
        if (craftIds is not null)
        {
            idFilter = " AND c.id IN (" + string.Join(',', craftIds.Select((_, i) => "$craft" + i)) + ")";
            for (var i = 0; i < craftIds.Length; i++) command.Parameters.AddWithValue("$craft" + i, craftIds[i]);
        }
        command.CommandText = names + " SELECT COUNT(*) " + filter + idFilter;
        var total = includeTotal ? (long)command.ExecuteScalar()! : -1;
        command.Parameters.AddWithValue("$after", (object?)afterId ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", pageSize);
        command.Parameters.AddWithValue("$offset", checked((page - 1) * pageSize));
        // Pick the lowest product row ID, including when its item has no icon.
        command.CommandText = names + ", first_products AS MATERIALIZED (SELECT craft_id, MIN(id) AS id FROM craft_products GROUP BY craft_id),"
            + " matches AS (SELECT c.id, COALESCE(n.title,c.title) AS title, c.enable, c.actability_limit " + filter + idFilter
            + " AND ($after IS NULL OR c.id>$after) ORDER BY c.id LIMIT $limit OFFSET $offset)"
            + " SELECT m.id,m.title,m.enable,m.actability_limit,ic.filename FROM matches m"
            + " LEFT JOIN first_products fp ON fp.craft_id=m.id LEFT JOIN craft_products p ON p.id=fp.id"
            + " LEFT JOIN items i ON i.id=p.item_id LEFT JOIN icons ic ON ic.id=i.icon_id ORDER BY m.id";
        var rows = new List<CraftRow>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) rows.Add(new(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? "NULL" : CraftField.Format(reader.GetValue(2)),
                reader.IsDBNull(3) ? null : reader.GetInt64(3), reader.IsDBNull(4) ? null : reader.GetString(4)));
        transaction.Commit();
        return new(rows, total);
    }
}
