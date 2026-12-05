// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;

namespace MistModules.Crafts.Services;

public sealed record CraftPickerRow(long Id, string Name, long CraftCount = 0, long PackCount = 0, long BenchCount = 0)
{
    public string Display => $"{Name} (#{Id})";
}
public sealed partial class CraftService
{
    public List<CraftCategoryFilter> GetRecipeCategoryPaths()
    {
        using var c = database.OpenConnection(); using var q = c.CreateCommand();
        q.CommandText = """
            SELECT a.id,b.id,c.id,d.id FROM craft_c_categories c
            LEFT JOIN craft_b_categories b ON b.id=c.craft_b_category_id
            LEFT JOIN craft_a_categories a ON a.id=b.craft_a_category_id
            LEFT JOIN craft_d_categories d ON d.craft_c_category_id=c.id
            UNION SELECT a.id,b.id,c.id,NULL FROM craft_c_categories c
            LEFT JOIN craft_b_categories b ON b.id=c.craft_b_category_id
            LEFT JOIN craft_a_categories a ON a.id=b.craft_a_category_id
            """;
        using var r = q.ExecuteReader(); var rows = new List<CraftCategoryFilter>();
        while (r.Read()) rows.Add(new(r.IsDBNull(0) ? null : r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.GetInt64(2), r.IsDBNull(3) ? null : r.GetInt64(3)));
        return rows;
    }
    public HashSet<long> GetCraftPackIds(long craftId)
    {
        using var c = database.OpenConnection(); using var q = c.CreateCommand();
        q.CommandText = "SELECT DISTINCT craft_pack_id FROM craft_pack_crafts WHERE craft_id=$craft";
        q.Parameters.AddWithValue("$craft", craftId); using var r = q.ExecuteReader(); var ids = new HashSet<long>();
        while (r.Read()) ids.Add(r.GetInt64(0)); return ids;
    }
    public List<CraftPickerRow> SearchPackPicker(string kind, string query, long? filterId, long after = 0)
    {
        using var c = database.OpenConnection(); using var q = c.CreateCommand();
        var (table, column, filter) = kind switch
        {
            "crafts" => ("crafts", "title", "($filter IS NULL OR p.id IN (SELECT craft_id FROM craft_pack_crafts WHERE craft_pack_id=$filter))"),
            "packs" => ("craft_packs", "name", "($filter IS NULL OR p.id IN (" + PackLinks + " AND g.doodad_almighty_id=$filter))"),
            "benches" => ("doodad_almighties", "name", "p.id IN (SELECT g.doodad_almighty_id " + PackLinkFrom + " WHERE ($filter IS NULL OR cp.craft_pack_id=$filter))"),
            _ => throw new ArgumentException(UiText.Get("Crafts.UnknownWorkbenchPickerColumn"))
        };
        q.CommandText = $"""
            WITH names AS (SELECT idx,MAX(NULLIF(en_us,'')) name FROM localized_texts WHERE tbl_name=$table AND tbl_column_name=$column GROUP BY idx)
            SELECT p.id,COALESCE(n.name,p.{column},'') FROM {table} p LEFT JOIN names n ON n.idx=p.id
            WHERE p.id>$after AND {filter} AND ($query='' OR CAST(p.id AS TEXT)=$query OR instr(lower(COALESCE(n.name,p.{column},'')),lower($query))>0)
            ORDER BY p.id LIMIT 500
            """;
        q.Parameters.AddWithValue("$table", table); q.Parameters.AddWithValue("$column", column);
        q.Parameters.AddWithValue("$filter", (object?)filterId ?? DBNull.Value); q.Parameters.AddWithValue("$query", query.Trim()); q.Parameters.AddWithValue("$after", after);
        using var r = q.ExecuteReader(); var rows = new List<CraftPickerRow>();
        while (r.Read()) rows.Add(new(r.GetInt64(0),r.GetString(1))); return rows;
    }
    private const string PackLinkFrom = "FROM doodad_func_groups g JOIN doodad_funcs f ON f.doodad_func_group_id=g.id AND f.actual_func_type='DoodadFuncCraftPack' JOIN doodad_func_craft_packs cp ON cp.id=f.actual_func_id";
    private const string PackLinks = "SELECT cp.craft_pack_id " + PackLinkFrom + " WHERE 1=1";
    public List<CraftPickerRow> GetCraftPackDestinations(long? craftId, IEnumerable<long> pendingPacks)
    {
        var packs = pendingPacks.ToHashSet(); if (craftId is { } id) packs.UnionWith(GetCraftPackIds(id));
        var rows = new Dictionary<long,CraftPickerRow>();
        foreach (var pack in packs)
        {
            long after = 0; List<CraftPickerRow> page;
            do { page = SearchPackPicker("benches", "", pack, after); foreach (var row in page) rows[row.Id] = row; if (page.Count > 0) after = page[^1].Id; } while (page.Count == 500);
        }
        return rows.Values.OrderBy(r => r.Name).ToList();
    }
    private void AddPackMemberships(SqliteConnection c, SqliteTransaction tx, long craftId, IEnumerable<long> packs)
    {
        foreach (var pack in packs.Distinct())
        {
            using var q = c.CreateCommand(); q.Transaction = tx;
            q.CommandText = "SELECT COUNT(*) FROM craft_packs WHERE id=$pack"; q.Parameters.AddWithValue("$pack",pack);
            if (Convert.ToInt64(q.ExecuteScalar()) != 1) throw new InvalidOperationException(UiText.Format("Crafts.RecipePackNoLongerExists", pack));
            q.CommandText = "SELECT EXISTS(SELECT 1 FROM craft_pack_crafts WHERE craft_pack_id=$pack AND craft_id=$craft)";
            q.Parameters.AddWithValue("$craft", craftId);
            if (Convert.ToInt64(q.ExecuteScalar()) != 0) continue;
            q.CommandText = "SELECT COALESCE(MAX(id),0)+1 FROM craft_pack_crafts";
            var id = (long)q.ExecuteScalar()!;
            database.Text.InsertRecord(c, tx, "craft_pack_crafts", new Dictionary<string, object?>
            {
                ["id"] = id, ["craft_pack_id"] = pack, ["craft_id"] = craftId
            });
        }
    }
}
