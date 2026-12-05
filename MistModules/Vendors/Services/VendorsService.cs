// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
namespace MistModules.Vendors.Services;

public sealed partial class VendorsService : EntityService
{
    private readonly GameDatabase _database;
    public VendorsService(GameDatabase database) : base(database, new("Vendors", "merchant_packs",
        [new("merchant_packs", "id", "merchant_goods", "merchant_pack_id"), new("merchant_packs", "id", "merchants", "merchant_pack_id")], [], [new("merchants", "merchant_pack_id")]))
    { _database = database; }
    private static SqliteCommand Command(SqliteConnection c, SqliteTransaction? tx, string sql)
    { var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql; return cmd; }

    public const int SearchBatchSize = 500;
    public override EntityPage Search(string query, long? afterId = null, bool includeTotal = true)
    {
        var page = SearchVendors(query, afterId, includeTotal);
        return new(page.Rows.Select(r => new EntitySearchRow(r.Id, r.Name)).ToList(), page.Total);
    }
    public VendorPage SearchVendors(string query, long? afterId = null, bool includeTotal = true)
    {
        using var c = _database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        const string prefix = """
            WITH names AS MATERIALIZED (SELECT tbl_name,idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE tbl_column_name='name' AND tbl_name IN ('merchant_packs','npcs','items') GROUP BY tbl_name,idx),
            matching_npcs AS MATERIALIZED (
                SELECT n.id FROM npcs n LEFT JOIN names nn ON nn.tbl_name='npcs' AND nn.idx=n.id
                WHERE $query<>'' AND (n.id=$id OR n.name LIKE $pattern ESCAPE '!' OR nn.name LIKE $pattern ESCAPE '!')),
            matching_items AS MATERIALIZED (
                SELECT i.id FROM items i LEFT JOIN names ni ON ni.tbl_name='items' AND ni.idx=i.id
                WHERE $query<>'' AND (i.id=$id OR i.name LIKE $pattern ESCAPE '!' OR ni.name LIKE $pattern ESCAPE '!')),
            related_packs AS MATERIALIZED (
                SELECT merchant_pack_id FROM merchants WHERE npc_id IN (SELECT id FROM matching_npcs)
                UNION SELECT merchant_pack_id FROM merchant_goods WHERE item_id IN (SELECT id FROM matching_items))
            """;
        const string from = """
            FROM merchant_packs p LEFT JOIN names pn ON pn.tbl_name='merchant_packs' AND pn.idx=p.id
            LEFT JOIN items ci ON p.kind_id=7 AND ci.id=p.item_point_id
            LEFT JOIN names cn ON cn.tbl_name='items' AND cn.idx=ci.id
            WHERE ($query='' OR p.id=$id OR p.name LIKE $pattern ESCAPE '!' OR pn.name LIKE $pattern ESCAPE '!'
                OR p.owner_npc_id IN (SELECT id FROM matching_npcs) OR p.id IN (SELECT merchant_pack_id FROM related_packs))
            """;
        using var cmd = Command(c, tx, prefix + " SELECT COUNT(*) " + from);
        query = query.Trim(); cmd.Parameters.AddWithValue("$query", query);
        cmd.Parameters.AddWithValue("$id", long.TryParse(query, out var id) ? id : -1L);
        cmd.Parameters.AddWithValue("$pattern", "%" + query.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%");
        var total = includeTotal ? (long)cmd.ExecuteScalar()! : -1;
        cmd.CommandText = prefix + ", goods_counts AS MATERIALIZED (SELECT merchant_pack_id,COUNT(*) AS item_count FROM merchant_goods GROUP BY merchant_pack_id) SELECT p.id,COALESCE(pn.name,p.name,''),COALESCE(p.kind_id,0),COALESCE(p.item_point_id,0),COALESCE(cn.name,ci.name),COALESCE(gc.item_count,0) " + from.Replace("WHERE ($query", "LEFT JOIN goods_counts gc ON gc.merchant_pack_id=p.id WHERE ($query") + " AND ($after IS NULL OR p.id>$after) ORDER BY p.id LIMIT 500";
        cmd.Parameters.AddWithValue("$after", (object?)afterId ?? DBNull.Value);
        var rows = new List<VendorSearchRow>();
        using (var r = cmd.ExecuteReader()) while (r.Read()) rows.Add(new(r.GetInt64(0), r.GetString(1), VendorPrice.CurrencyName(r.GetInt64(2), r.GetInt64(3), r.IsDBNull(4) ? null : r.GetString(4)), r.GetInt64(5)));
        tx.Commit(); return new(rows, total);
    }

    public Dictionary<long, string> ItemNames(EntityDetail detail)
    {
        var ids = detail.Records.Where(r => r.Table == "merchant_goods")
            .Select(r => EntityValue.Number(r, "item_id")).Distinct().ToArray();
        var result = new Dictionary<long, string>();
        if (ids.Length == 0) return result;
        using var c = _database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        // Client-derived databases can have no localization indexes. Materialize the names once
        // per batch instead of scanning localized_texts separately for every inventory item.
        foreach (var batch in ids.Chunk(500))
        {
            var parameters = string.Join(',', batch.Select((_, i) => "($item" + i + ")"));
            using var cmd = Command(c, tx, $"""
                WITH requested(id) AS (VALUES {parameters}),
                names AS MATERIALIZED (
                    SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                    WHERE tbl_name='items' AND tbl_column_name='name' AND idx IN (SELECT id FROM requested)
                    GROUP BY idx)
                SELECT requested.id,CASE WHEN i.id IS NULL THEN $missingItem ELSE COALESCE(n.name,i.name,'') END
                FROM requested LEFT JOIN items i ON i.id=requested.id LEFT JOIN names n ON n.idx=requested.id
                """);
            cmd.Parameters.AddWithValue("$missingItem", UiText.Get("Vendors.MissingItemLabel"));
            for (var i = 0; i < batch.Length; i++) cmd.Parameters.AddWithValue("$item" + i, batch[i]);
            using var r = cmd.ExecuteReader(); while (r.Read()) result[r.GetInt64(0)] = r.GetString(1);
        }
        tx.Commit(); return result;
    }

    public string NpcNames(long packId)
    {
        using var c = _database.OpenConnection();
        using var cmd = Command(c, null, """
            WITH linked AS MATERIALIZED (
                SELECT npc_id AS id FROM merchants WHERE merchant_pack_id=$id
                UNION SELECT owner_npc_id FROM merchant_packs WHERE id=$id),
            names AS MATERIALIZED (
                SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                WHERE tbl_name='npcs' AND tbl_column_name='name' AND idx IN (SELECT id FROM linked)
                GROUP BY idx)
            SELECT n.id,COALESCE(names.name,n.name,'') FROM linked JOIN npcs n ON n.id=linked.id
                LEFT JOIN names ON names.idx=n.id ORDER BY n.id
            """);
        cmd.Parameters.AddWithValue("$id", packId); var names = new List<string>();
        using var r = cmd.ExecuteReader(); while (r.Read()) names.Add(UiText.Format("Vendors.NpcNameWithId", r.GetInt64(0), r.GetString(1)));
        return names.Count == 0 ? UiText.Get("Vendors.NoNpcAssigned") : UiText.Format("Vendors.AssignedNpcNames", string.Join(", ", names));
    }

    public EntityRecord NewGood(EntityDetail detail, long itemId, long temporaryId)
    {
        using var c = _database.OpenConnection();
        using var cmd = Command(c, null, "PRAGMA table_info(merchant_goods)"); using var r = cmd.ExecuteReader();
        var columns = new List<EntityColumn>(); var values = new Dictionary<string, object?>();
        while (r.Read())
        {
            var col = new EntityColumn(r.GetString(1), r.GetString(2), r.GetInt64(3) != 0, r.GetInt64(5) != 0);
            columns.Add(col);
            values[col.Name] = col.Name switch
            {
                "id" => temporaryId, "merchant_pack_id" => detail.Id, "item_id" => itemId,
                "enable" => "t", "purchase_type_id" => 1L,
                "view_order" => detail.Records.Where(row => row.Table == "merchant_goods").Select(row => EntityValue.Number(row, "view_order")).DefaultIfEmpty(-1).Max() + 1,
                _ => col.Type.Contains("int", StringComparison.OrdinalIgnoreCase) ? 0L : col.NotNull ? "" : null
            };
        }
        return new("merchant_goods", temporaryId, columns, values);
    }

    public EntityDetail Save(EntityDetail original, IReadOnlyList<EntityRecord> draft)
    {
        if (original.Id < 0) return SaveNew(original, draft);
        if (draft.Select(r => r.Key).Distinct().Count() != draft.Count) throw new ArgumentException(UiText.Get("Vendors.DuplicateDraftRowsError"));
        var deleted = original.Records.Where(r => draft.All(d => d.Key != r.Key)).ToList();
        if (deleted.Any(r => r.Table is not ("merchant_goods" or "merchants"))) throw new ArgumentException(UiText.Get("Vendors.CanOnlyRemoveInventoryAndNpcLinks"));
        var added = draft.Where(r => original.Records.All(o => o.Key != r.Key)).ToList();
        if (added.Any(r => r.Table is not ("merchant_goods" or "merchants") || r.Id >= 0)) throw new ArgumentException(UiText.Get("Vendors.UnrecognizedDraftRowError"));
        foreach (var row in draft.Where(r => r.Table == "merchants" && r.Id >= 0))
        {
            var before = original.Records.FirstOrDefault(r => r.Key == row.Key);
            if (before is not null && EntityValue.Number(before, "npc_id") != EntityValue.Number(row, "npc_id"))
                throw new ArgumentException(UiText.Get("Vendors.CannotChangeExistingNpcAssignments"));
        }
        using var c = _database.OpenCreationConnection(); using var tx = c.BeginTransaction();
        // Apply the existing rows first, including the original values of deleted goods.
        // This checks the complete snapshot under the same transaction as inventory changes.
        var existing = original.Records.Select(r => draft.FirstOrDefault(d => d.Key == r.Key) ?? r).ToList();
        Apply(c, tx, original, existing);
        ValidatePack(c, tx, draft.Single(r => r.Table == "merchant_packs"), original.Records.Single(r => r.Table == "merchant_packs"));
        ValidateGoods(c, tx, draft, original.Id);
        ValidateNpcLinks(c, tx, draft, original.Id);
        foreach (var row in deleted)
        {
            using var cmd = Command(c, tx, $"DELETE FROM {row.Table} WHERE id=$id AND merchant_pack_id=$pack");
            cmd.Parameters.AddWithValue("$id", row.Id); cmd.Parameters.AddWithValue("$pack", original.Id); cmd.ExecuteNonQuery();
        }
        foreach (var row in added)
        {
            Insert(c, tx, row);
            if (row.Table == "merchants") EnableMerchant(c, tx, EntityValue.Number(row, "npc_id"));
        }
        var result = Load(c, tx, original.Id); tx.Commit(); return result;
    }
}
