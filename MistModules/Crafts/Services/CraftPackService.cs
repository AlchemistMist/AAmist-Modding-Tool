// Author: AAmistAI
using MistCore.Db.Game;
using MistCore.Localisation;

namespace MistModules.Crafts.Services;

public sealed record CraftPackRow(long Id, string Name, long CraftCount);
public sealed record CraftPackPage(List<CraftPackRow> Rows, long Total);
public sealed record CraftPackMember(long MembershipId, long PackId, long CraftId, string Title)
{
    public long Id => CraftId;
}
public sealed record CraftPackMemberPage(List<CraftPackMember> Rows, long Total);

public sealed class CraftPackService(GameDatabase database)
{
    public CraftPackPage Search(string query, long? workbenchId = null, long? afterId = null, bool includeTotal = true)
    {
        using var c = database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        const string prefix = """
            WITH pack_names AS MATERIALIZED (SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE tbl_name='craft_packs' AND tbl_column_name='name' GROUP BY idx),
            craft_names AS MATERIALIZED (SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE $query<>'' AND tbl_name='crafts' AND tbl_column_name='title' GROUP BY idx),
            matching_packs AS MATERIALIZED (SELECT DISTINCT pc.craft_pack_id FROM craft_pack_crafts pc
                JOIN crafts c ON c.id=pc.craft_id LEFT JOIN craft_names n ON n.idx=c.id
                WHERE $query<>'' AND (c.id=$id OR c.title LIKE $pattern ESCAPE '!' OR n.name LIKE $pattern ESCAPE '!')),
            bench_packs AS MATERIALIZED (SELECT DISTINCT cp.craft_pack_id FROM doodad_func_groups g
                JOIN doodad_funcs f ON f.doodad_func_group_id=g.id AND f.actual_func_type='DoodadFuncCraftPack'
                JOIN doodad_func_craft_packs cp ON cp.id=f.actual_func_id WHERE $bench IS NOT NULL AND g.doodad_almighty_id=$bench)
            """;
        const string filter = """
            FROM craft_packs p LEFT JOIN pack_names n ON n.idx=p.id
            WHERE ($query='' OR p.id=$id OR p.name LIKE $pattern ESCAPE '!' OR n.name LIKE $pattern ESCAPE '!'
                OR p.id IN (SELECT craft_pack_id FROM matching_packs))
                AND ($bench IS NULL OR p.id IN (SELECT craft_pack_id FROM bench_packs))
            """;
        query = query.Trim();
        cmd.Parameters.AddWithValue("$query", query);
        cmd.Parameters.AddWithValue("$id", long.TryParse(query, out var id) ? id : -1);
        cmd.Parameters.AddWithValue("$pattern", "%" + query.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%");
        cmd.Parameters.AddWithValue("$bench", (object?)workbenchId ?? DBNull.Value);
        cmd.CommandText = prefix + " SELECT COUNT(*) " + filter;
        var total = includeTotal ? (long)cmd.ExecuteScalar()! : -1;
        cmd.Parameters.AddWithValue("$after", (object?)afterId ?? DBNull.Value);
        cmd.CommandText = prefix + ", counts AS MATERIALIZED (SELECT craft_pack_id,COUNT(*) AS total FROM craft_pack_crafts GROUP BY craft_pack_id)"
            + " SELECT p.id,COALESCE(n.name,p.name,''),COALESCE(m.total,0) "
            + filter.Replace("WHERE ($query", "LEFT JOIN counts m ON m.craft_pack_id=p.id WHERE ($query")
            + " AND ($after IS NULL OR p.id>$after) ORDER BY p.id LIMIT 500";
        var rows = new List<CraftPackRow>();
        using (var r = cmd.ExecuteReader()) while (r.Read()) rows.Add(new(r.GetInt64(0), r.GetString(1), r.GetInt64(2)));
        tx.Commit(); return new(rows, total);
    }

    public CraftPackMemberPage Members(long packId, long? afterMembershipId = null, bool includeTotal = true)
    {
        using var c = database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$pack", packId);
        cmd.CommandText = "SELECT COUNT(*) FROM craft_pack_crafts WHERE craft_pack_id=$pack";
        var total = includeTotal ? (long)cmd.ExecuteScalar()! : -1;
        cmd.Parameters.AddWithValue("$after", (object?)afterMembershipId ?? DBNull.Value);
        cmd.CommandText = """
            WITH names AS MATERIALIZED (SELECT idx,MAX(NULLIF(en_us,'')) AS title FROM localized_texts
                WHERE tbl_name='crafts' AND tbl_column_name='title' GROUP BY idx)
            SELECT pc.id,pc.craft_pack_id,pc.craft_id,COALESCE(n.title,c.title)
            FROM craft_pack_crafts pc LEFT JOIN crafts c ON c.id=pc.craft_id LEFT JOIN names n ON n.idx=c.id
            WHERE pc.craft_pack_id=$pack AND ($after IS NULL OR pc.id>$after) ORDER BY pc.id LIMIT 500
            """;
        var rows = new List<CraftPackMember>();
        using (var r = cmd.ExecuteReader()) while (r.Read()) rows.Add(new(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.IsDBNull(3)
            ? UiText.Format("Crafts.WorkbenchPackMissingRecipe", r.GetInt64(2)) : r.GetString(3)));
        tx.Commit(); return new(rows, total);
    }
}
