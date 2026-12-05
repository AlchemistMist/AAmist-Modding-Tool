// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
namespace MistModules.Vendors.Services;

public sealed partial class VendorsService
{
    public EntityPage SearchNpcs(string query, long? after = null, bool includeTotal = true)
        => new EntityService(_database, new("NPCs", "npcs", [], [], [])).Search(query, after, includeTotal);

    public List<EntitySearchRow> GetNpcs(IEnumerable<long> npcIds)
    {
        var result = new List<EntitySearchRow>(); var ids = npcIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0) return result;
        using var c = _database.OpenConnection();
        foreach (var batch in ids.Chunk(500))
        {
            var args = string.Join(',', batch.Select((_, i) => "($n" + i + ")"));
            using var cmd = Command(c, null, $"""
                WITH requested(id) AS (VALUES {args}), names AS MATERIALIZED (
                    SELECT idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
                    WHERE tbl_name='npcs' AND tbl_column_name='name' AND idx IN (SELECT id FROM requested) GROUP BY idx)
                SELECT n.id,COALESCE(names.name,n.name,'') FROM requested JOIN npcs n ON n.id=requested.id
                LEFT JOIN names ON names.idx=n.id ORDER BY n.id
                """);
            for (var i=0; i<batch.Length; i++) cmd.Parameters.AddWithValue("$n"+i,batch[i]);
            using var r = cmd.ExecuteReader(); while (r.Read()) result.Add(new(r.GetInt64(0),r.GetString(1)));
        }
        return result;
    }
    public List<EntitySearchRow> LinkedNpcs(EntityDetail detail) => GetNpcs(detail.Records.Where(r => r.Table == "merchants")
        .Select(r => EntityValue.Number(r,"npc_id")).Append(EntityValue.Number(detail.Records.Single(r => r.Table == "merchant_packs"),"owner_npc_id")));

    public Dictionary<long, VendorItem> ItemInfo(EntityDetail detail)
    {
        var ids = detail.Records.Where(r => r.Table == "merchant_goods").Select(r => EntityValue.Number(r,"item_id"))
            .Append(EntityValue.Number(detail.Records.Single(r => r.Table == "merchant_packs"),"item_point_id"))
            .Where(id => id > 0).Distinct().ToArray();
        var names = ItemNames(detail with { Records = ids.Select(id => new EntityRecord("merchant_goods",id,[], new() { ["item_id"] = id })).ToList() });
        var result = names.ToDictionary(p => p.Key, p => new VendorItem(p.Value,null,[]));
        if (ids.Length == 0) return result;
        using var c = _database.OpenConnection(); using var tx = c.BeginTransaction(deferred:true);
        using var schema = Command(c,tx,"PRAGMA table_info(item_prices)");
        bool hasPrices; using (var r=schema.ExecuteReader()) hasPrices = r.Read();
        foreach (var batch in ids.Chunk(500))
        {
            var args = string.Join(',',batch.Select((_,i) => "$i"+i));
            using var cmd = Command(c,tx,$"SELECT i.id,ic.filename FROM items i LEFT JOIN icons ic ON ic.id=i.icon_id WHERE i.id IN ({args})");
            for(var i=0;i<batch.Length;i++) cmd.Parameters.AddWithValue("$i"+i,batch[i]);
            using(var r=cmd.ExecuteReader()) while(r.Read()) result[r.GetInt64(0)] = result[r.GetInt64(0)] with { IconFilename = r.IsDBNull(1) ? null : r.GetString(1) };
            if (!hasPrices) continue;
            cmd.CommandText = $"SELECT item_id,currency_id,price FROM item_prices WHERE item_id IN ({args}) ORDER BY id";
            using(var r=cmd.ExecuteReader()) while(r.Read()) result[r.GetInt64(0)].Prices[r.GetInt64(1)] = r.GetInt64(2);
        }
        tx.Commit(); return result;
    }
    private static List<EntityColumn> Schema(SqliteConnection c, SqliteTransaction? tx, string table)
    {
        using var cmd=Command(c,tx,$"PRAGMA table_info({table})"); using var r=cmd.ExecuteReader(); var cols=new List<EntityColumn>();
        while(r.Read()) cols.Add(new(r.GetString(1),r.GetString(2),r.GetInt64(3)!=0,r.GetInt64(5)!=0)); return cols;
    }
    private static EntityRecord Blank(SqliteConnection c, string table, long id)
    {
        var cols=Schema(c,null,table);
        if(cols.Count==0) throw new InvalidOperationException(UiText.Format("Vendors.MissingTableError", table));
        var values=cols.ToDictionary(col => col.Name, col => col.Name == "id" ? (object?)id
            : col.Type.Contains("bool",StringComparison.OrdinalIgnoreCase) ? "f"
            : col.Type.Contains("int",StringComparison.OrdinalIgnoreCase) || col.Type.Contains("float",StringComparison.OrdinalIgnoreCase) ? 0L
            : col.Type.Contains("char",StringComparison.OrdinalIgnoreCase) || col.Type.Contains("text",StringComparison.OrdinalIgnoreCase) || col.NotNull ? "" : null);
        return new(table,id,cols,values);
    }
    public EntityRecord NewMerchant(EntityDetail detail,long npcId,long temporaryId)
    {
        using var c=_database.OpenConnection(); var row=Blank(c,"merchants",temporaryId);
        row.Values["npc_id"]=npcId; row.Values["merchant_pack_id"]=detail.Id; return row;
    }
    public EntityDetail NewVendor(long? cloneId = null)
    {
        using var c=_database.OpenConnection();
        if(cloneId is null)
        {
            var root=Blank(c,"merchant_packs",-1); root.Values["name"]="New vendor pack";
            root.Values["owner_npc_id"]=0L; root.Values["item_point_id"]=0L;
            return new(-1,UiText.Get("Vendors.NewVendorDefaultTitle"),[root],[]);
        }
        var source=Load(cloneId.Value); long temp=-2;
        var records=source.Records.Where(r => r.Table is "merchant_packs" or "merchant_goods" or "localized_texts")
            .Select(r => r with { Id = r.Table == "merchant_packs" ? -1 : temp--, Values = new(r.Values) }).ToList();
        foreach(var row in records)
        {
            row.Values["id"]=row.Id;
            if(row.Table=="merchant_packs") { row.Values["name"]=EntityValue.Format(row.Values["name"])+" (copy)"; row.Values["owner_npc_id"]=0L; }
            else if(row.Table=="merchant_goods") row.Values["merchant_pack_id"]=-1L;
            else
            {
                row.Values["idx"]=-1L;
                if(EntityValue.Format(row.Values["tbl_column_name"])=="name" && EntityValue.Format(row.Values.GetValueOrDefault("en_us")).Length>0)
                    row.Values["en_us"]=EntityValue.Format(row.Values["en_us"])+" (copy)";
            }
        }
        return new(-1,UiText.Format("Vendors.ClonedVendorDisplayTitle", source.Name),records,[]);
    }
    private static void ValidatePack(SqliteConnection c,SqliteTransaction tx,EntityRecord pack,EntityRecord? original = null)
    {
        if (string.IsNullOrWhiteSpace(EntityValue.Format(pack.Values.GetValueOrDefault("name")))) throw new ArgumentException(UiText.Get("Vendors.VendorPackNameRequired"));
        foreach(var reference in new[] { (Column:"owner_npc_id",Table:"npcs"),(Column:"item_point_id",Table:"items") })
        {
            if(original is not null && EntityValue.Format(pack.Values.GetValueOrDefault(reference.Column))==EntityValue.Format(original.Values.GetValueOrDefault(reference.Column))) continue;
            var id=EntityValue.Number(pack,reference.Column); if(id==0) continue;
            using var cmd=Command(c,tx,$"SELECT COUNT(*) FROM {reference.Table} WHERE id=$id"); cmd.Parameters.AddWithValue("$id",id);
            if(id<0 || (long)cmd.ExecuteScalar()! !=1) throw new ArgumentException(UiText.Format("Vendors.MissingReferenceError", reference.Column, reference.Table));
        }
    }
    private static void ValidateGoods(SqliteConnection c,SqliteTransaction tx,IReadOnlyList<EntityRecord> rows,long packId)
    {
        foreach(var row in rows.Where(r => r.Table=="merchant_goods"))
        {
            if(EntityValue.Number(row,"merchant_pack_id")!=packId) throw new ArgumentException(UiText.Get("Vendors.InventoryOwnershipError"));
            using var cmd=Command(c,tx,"SELECT COUNT(*) FROM items WHERE id=$id"); cmd.Parameters.AddWithValue("$id",EntityValue.Number(row,"item_id"));
            if((long)cmd.ExecuteScalar()! !=1) throw new ArgumentException(UiText.Get("Vendors.InventoryItemMissingError"));
            foreach(var field in new[] {"cost","purchase_limit","view_order","grade_id"})
                if(EntityValue.Number(row,field)<0) throw new ArgumentException(UiText.Format("Vendors.FieldCannotBeNegativeError", field));
        }
    }
    private static void ValidateNpcLinks(SqliteConnection c,SqliteTransaction tx,IReadOnlyList<EntityRecord> rows,long packId)
    {
        foreach(var row in rows.Where(r => r.Table=="merchants"))
        {
            if(EntityValue.Number(row,"merchant_pack_id")!=packId) throw new ArgumentException(UiText.Get("Vendors.NpcLinkOwnershipError"));
            var npc=EntityValue.Number(row,"npc_id");
            using var cmd=Command(c,tx,"SELECT COUNT(*) FROM npcs WHERE id=$id"); cmd.Parameters.AddWithValue("$id",npc);
            // Existing dangling links are preserved; newly assigned NPCs must exist.
            if(row.Id<0 && (npc<=0 || (long)cmd.ExecuteScalar()! !=1)) throw new ArgumentException(UiText.Get("Vendors.SelectedNpcMissingError"));
            if(row.Id<0 && rows.Any(r => r.Table=="merchants" && r.Key!=row.Key && EntityValue.Number(r,"npc_id")==npc))
                throw new ArgumentException(UiText.Get("Vendors.NpcAlreadyAssignedError"));
        }
    }
    private static void EnableMerchant(SqliteConnection c,SqliteTransaction tx,long npcId)
    {
        using var cmd=Command(c,tx,"UPDATE npcs SET merchant='t' WHERE id=$id"); cmd.Parameters.AddWithValue("$id",npcId); cmd.ExecuteNonQuery();
    }
    public bool IsDraftFieldReadOnly(EntityRecord row, EntityColumn column)
        => IsFieldReadOnly(row, column, newRecord: row.Id < 0)
            || row.Id < 0 && !_database.CanEditSource && row.Table == "localized_texts"
                && GameLocalisation.IsLanguageColumn(column.Name) && column.Name != _database.Localisation.PreferredColumn;

    private long Insert(SqliteConnection c,SqliteTransaction tx,EntityRecord row,Dictionary<string,object?>? overrides = null)
    {
        var id = NextId(c, tx, row.Table);
        _database.Text.InsertRecord(c, tx, row.Table, InsertValues(c, tx, row, id, overrides));
        return id;
    }

    private static long NextId(SqliteConnection c, SqliteTransaction tx, string table)
    {
        if (table is not ("merchant_packs" or "merchant_goods" or "merchants" or "localized_texts"))
            throw new ArgumentException(UiText.Get("Vendors.UnrecognizedNewRecordError"));
        using var next = Command(c, tx, $"SELECT COALESCE(MAX(id),0)+1 FROM {table}");
        return (long)next.ExecuteScalar()!;
    }

    private static IReadOnlyDictionary<string, object?> InsertValues(SqliteConnection c, SqliteTransaction tx,
        EntityRecord row, long id, Dictionary<string, object?>? overrides)
    {
        var cols=Schema(c,tx,row.Table);
        if(row.Values.Count!=cols.Count || cols.Any(col => !row.Values.ContainsKey(col.Name))) throw new ArgumentException(UiText.Get("Vendors.DraftSchemaMismatchError"));
        return cols.ToDictionary(col => col.Name, col =>
        {
            var value=col.Name=="id" ? id : overrides is not null && overrides.TryGetValue(col.Name,out var replacement) ? replacement : row.Values[col.Name];
            return EntityValue.Parse(col,EntityValue.Format(value),value is null,value);
        });
    }

    private EntityDetail SaveNew(EntityDetail original,IReadOnlyList<EntityRecord> draft)
    {
        if(draft.Select(r => r.Key).Distinct().Count()!=draft.Count || draft.Any(r => r.Id>=0)) throw new ArgumentException(UiText.Get("Vendors.InvalidNewVendorDraftError"));
        var pack=draft.SingleOrDefault(r => r.Table=="merchant_packs" && r.Id==original.Id) ?? throw new ArgumentException(UiText.Get("Vendors.MissingNewPackError"));
        if(draft.Count(r => r.Table=="merchant_packs")!=1 || draft.Any(r => r.Table is not ("merchant_packs" or "merchant_goods" or "merchants" or "localized_texts"))) throw new ArgumentException(UiText.Get("Vendors.UnrecognizedDraftRecordError"));
        if (!_database.CanEditSource && draft.Any(row => row.Table == "merchants"))
            throw new InvalidOperationException(UiText.Get("Vendors.DraftWithoutNpcLinksError"));
        using var c=_database.OpenCreationConnection(); using var tx=c.BeginTransaction();
        ValidatePack(c,tx,pack); ValidateGoods(c,tx,draft,original.Id); ValidateNpcLinks(c,tx,draft,original.Id);
        var id = NextId(c, tx, pack.Table);
        IEnumerable<(string Table, IReadOnlyDictionary<string, object?> Values)> Rows()
        {
            yield return (pack.Table, InsertValues(c, tx, pack, id, null));
            foreach (var row in draft.Where(r => r.Table != "merchant_packs"))
            {
                var overrides = row.Table == "localized_texts"
                    ? new Dictionary<string, object?> { ["idx"] = id, ["tbl_name"] = "merchant_packs" }
                    : new Dictionary<string, object?> { ["merchant_pack_id"] = id };
                yield return (row.Table, InsertValues(c, tx, row, NextId(c, tx, row.Table), overrides));
            }
        }

        _database.Text.InsertRecords(c, tx, Rows());
        foreach (var row in draft.Where(r => r.Table == "merchants"))
            EnableMerchant(c, tx, EntityValue.Number(row, "npc_id"));
        var saved=Load(c,tx,id); tx.Commit(); return saved;
    }
}
