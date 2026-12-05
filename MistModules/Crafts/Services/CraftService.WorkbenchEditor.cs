// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;

namespace MistModules.Crafts.Services;

public sealed record WorkbenchProfession(long Id, string Name, string? IconFilename);
public sealed record WorkbenchPackLink(long BenchId, long PackId);
public sealed record WorkbenchUsage(long PackCount, long BenchCount);
public sealed record WorkbenchPackProfession(long PackId, long ProfessionId);
public sealed record WorkbenchCatalog(List<CraftPickerRow> Packs, List<CraftPickerRow> Benches,
    List<WorkbenchProfession> Professions, List<WorkbenchPackLink> Links, List<WorkbenchPackProfession> PackProfessions, Dictionary<long,WorkbenchUsage> CraftUsage)
{
    public HashSet<long> MatchingPacks(IReadOnlySet<long> professions, bool all)
        => all ? Packs.Select(p=>p.Id).ToHashSet() : PackProfessions.Where(p=>professions.Contains(p.ProfessionId)).Select(p=>p.PackId).ToHashSet();
}
public sealed record WorkbenchCraftProduct(long ItemId, string Name, string? IconFilename, long Amount);
public sealed record WorkbenchCraftPreview(long Id, string Name, List<WorkbenchCraftProduct> Products, long PackCount = 0, long BenchCount = 0)
{
    public string ProductName => Products.FirstOrDefault()?.Name ?? Name;
    public string Display => UiText.Format("Crafts.WorkbenchRecipeProductAndRecipeId", ProductName, Id);
    public string? IconFilename => Products.FirstOrDefault()?.IconFilename;
    public string Description => UiText.Format("Crafts.WorkbenchRecipeNumberPrefix", Id) + Name + "\n" + string.Join("\n",Products.Select(p=>UiText.Format("Crafts.WorkbenchRecipeComponentAmountAndId", p.Amount, p.Name, p.ItemId)));
}
public sealed partial class CraftService
{
    public long GetSkillProfession(long skillId)
    {
        using var c=database.OpenConnection(); using var q=c.CreateCommand();
        q.CommandText="SELECT COALESCE(actability_group_id,0) FROM skills WHERE id=$id";q.Parameters.AddWithValue("$id",skillId);
        return Convert.ToInt64(q.ExecuteScalar() ?? 0);
    }
    public WorkbenchCatalog GetWorkbenchCatalog()
    {
        using var c=database.OpenConnection(); using var tx=c.BeginTransaction(deferred:true);
        List<CraftPickerRow> Names(string table)
        {
            using var q=c.CreateCommand();q.Transaction=tx;
            q.CommandText=$"""
                WITH names AS (SELECT idx,MAX(NULLIF(en_us,'')) name FROM localized_texts WHERE tbl_name=$table AND tbl_column_name='name' GROUP BY idx)
                SELECT p.id,COALESCE(n.name,p.name,'') FROM {table} p LEFT JOIN names n ON n.idx=p.id ORDER BY p.id
                """;
            q.Parameters.AddWithValue("$table",table);using var r=q.ExecuteReader();var rows=new List<CraftPickerRow>();
            while(r.Read())rows.Add(new(r.GetInt64(0),r.GetString(1)));return rows;
        }
        var packs=Names("craft_packs");var benches=Names("doodad_almighties");
        var links=new List<WorkbenchPackLink>();
        using(var q=c.CreateCommand())
        {
            q.Transaction=tx;q.CommandText="SELECT DISTINCT g.doodad_almighty_id,cp.craft_pack_id "+PackLinkFrom;
            using var r=q.ExecuteReader();while(r.Read())links.Add(new(r.GetInt64(0),r.GetInt64(1)));
        }
        var validPacks=packs.Select(p=>p.Id).ToHashSet();var validBenches=benches.Select(b=>b.Id).ToHashSet();
        links=links.Where(l=>validPacks.Contains(l.PackId)&&validBenches.Contains(l.BenchId)).ToList();
        var packCrafts=new Dictionary<long,HashSet<long>>();
        using(var q=c.CreateCommand())
        {
            q.Transaction=tx;q.CommandText="SELECT DISTINCT pc.craft_pack_id,pc.craft_id FROM craft_pack_crafts pc JOIN craft_packs p ON p.id=pc.craft_pack_id JOIN crafts c ON c.id=pc.craft_id";
            using var r=q.ExecuteReader();while(r.Read())
            {var pack=r.GetInt64(0);if(!packCrafts.TryGetValue(pack,out var ids))packCrafts[pack]=ids=[];ids.Add(r.GetInt64(1));}
        }
        var packBenches=links.GroupBy(l=>l.PackId).ToDictionary(g=>g.Key,g=>g.Select(l=>l.BenchId).ToHashSet());
        var benchPacks=links.GroupBy(l=>l.BenchId).ToDictionary(g=>g.Key,g=>g.Select(l=>l.PackId).ToHashSet());
        var craftPacks=new Dictionary<long,HashSet<long>>();
        foreach(var (pack,crafts) in packCrafts)foreach(var craft in crafts)
        {if(!craftPacks.TryGetValue(craft,out var ids))craftPacks[craft]=ids=[];ids.Add(pack);}
        var craftUsage=craftPacks.ToDictionary(k=>k.Key,k=>new WorkbenchUsage(k.Value.Count,k.Value.SelectMany(p=>packBenches.GetValueOrDefault(p,[])).Distinct().LongCount()));
        packs=packs.Select(p=>p with { CraftCount=packCrafts.GetValueOrDefault(p.Id,[]).Count,BenchCount=packBenches.GetValueOrDefault(p.Id,[]).Count }).ToList();
        benches=benches.Select(b=>b with { PackCount=benchPacks.GetValueOrDefault(b.Id,[]).Count,
            CraftCount=benchPacks.GetValueOrDefault(b.Id,[]).SelectMany(p=>packCrafts.GetValueOrDefault(p,[])).Distinct().LongCount() }).ToList();
        var benchIds=links.Select(l=>l.BenchId).ToHashSet();benches=benches.Where(b=>benchIds.Contains(b.Id)).ToList();
        var packProfessions=new List<WorkbenchPackProfession>();
        using(var q=c.CreateCommand())
        {
            q.Transaction=tx;q.CommandText="SELECT DISTINCT pc.craft_pack_id,COALESCE(s.actability_group_id,0) FROM craft_pack_crafts pc JOIN crafts c ON c.id=pc.craft_id LEFT JOIN skills s ON s.id=c.skill_id";
            using var r=q.ExecuteReader();while(r.Read())packProfessions.Add(new(r.GetInt64(0),r.GetInt64(1)));
        }
        var professions=new List<WorkbenchProfession>();
        using(var q=c.CreateCommand())
        {
            q.Transaction=tx;
            bool icons=ReadColumns(c,tx,"actability_groups").Any(col=>col.Name=="icon_id");
            q.CommandText="""
                WITH names AS (SELECT idx,MAX(NULLIF(en_us,'')) name FROM localized_texts WHERE tbl_name='actability_groups' AND tbl_column_name='name' GROUP BY idx)
                SELECT a.id,COALESCE(n.name,a.name,'')
                """+(icons ? ",i.filename" : ",NULL")+" FROM actability_groups a LEFT JOIN names n ON n.idx=a.id "+(icons ? "LEFT JOIN icons i ON i.id=a.icon_id" : "")+" ORDER BY a.id";
            using var r=q.ExecuteReader();while(r.Read())professions.Add(new(r.GetInt64(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2)));
        }
        // Include recipe professions even before any of their crafts are assigned to a pack.
        var used=new HashSet<long>();
        using(var q=c.CreateCommand())
        {
            q.Transaction=tx;q.CommandText="SELECT DISTINCT COALESCE(s.actability_group_id,0) FROM crafts c LEFT JOIN skills s ON s.id=c.skill_id";
            using var r=q.ExecuteReader();while(r.Read())used.Add(r.GetInt64(0));
        }
        professions=professions.Where(p=>used.Contains(p.Id)).ToList();
        foreach(var id in used.Where(id=>id!=0 && professions.All(p=>p.Id!=id)))professions.Add(new(id,UiText.Format("Crafts.RecipeProfessionNumberLabel", id),null));
        professions.Add(new(0,UiText.Get("Crafts.NoRecipeProfession"),null));tx.Commit();return new(packs,benches,professions,links,packProfessions,craftUsage);
    }
    public List<WorkbenchCraftPreview> GetWorkbenchPackCrafts(long packId, IReadOnlyDictionary<long,WorkbenchUsage>? usage = null)
    {
        using var c=database.OpenConnection(); using var q=c.CreateCommand();
        q.CommandText="""
            WITH names AS (SELECT idx,MAX(NULLIF(en_us,'')) name FROM localized_texts WHERE tbl_name='crafts' AND tbl_column_name='title' GROUP BY idx)
            SELECT c.id,COALESCE(n.name,c.title,''),p.item_id,COALESCE(p.amount,1) FROM crafts c
            LEFT JOIN names n ON n.idx=c.id LEFT JOIN craft_products p ON p.craft_id=c.id
            WHERE c.id IN (SELECT craft_id FROM craft_pack_crafts WHERE craft_pack_id=$pack) ORDER BY c.id,p.id
            """;
        q.Parameters.AddWithValue("$pack",packId);var data=new List<(long Id,string Name,long? Item,long Amount)>();
        using(var r=q.ExecuteReader())while(r.Read())data.Add((r.GetInt64(0),r.GetString(1),r.IsDBNull(2)?null:r.GetInt64(2),r.GetInt64(3)));
        var items=GetOverviewItems(data.Where(r=>r.Item is not null).Select(r=>r.Item!.Value));
        usage ??= GetWorkbenchCatalog().CraftUsage;
        return data.GroupBy(r=>r.Id).Select(g=>new WorkbenchCraftPreview(g.Key,g.First().Name,g.Where(r=>r.Item is not null).Select(r=>
        {var item=items[r.Item!.Value];return new WorkbenchCraftProduct(item.Id,item.Name,item.IconFilename,r.Amount);}).ToList(),usage.GetValueOrDefault(g.Key)?.PackCount ?? 0,usage.GetValueOrDefault(g.Key)?.BenchCount ?? 0)).ToList();
    }
    public List<WorkbenchCraftProduct> GetWorkbenchCraftMaterials(long craftId)
    {
        using var c=database.OpenConnection();using var q=c.CreateCommand();
        q.CommandText="SELECT item_id,amount FROM craft_materials WHERE craft_id=$craft ORDER BY id";q.Parameters.AddWithValue("$craft",craftId);
        var data=new List<(long Item,long Amount)>();using(var r=q.ExecuteReader())while(r.Read())data.Add((r.GetInt64(0),r.GetInt64(1)));
        var items=GetOverviewItems(data.Select(r=>r.Item));return data.Select(r=>new WorkbenchCraftProduct(r.Item,items[r.Item].Name,items[r.Item].IconFilename,r.Amount)).ToList();
    }
    /// <summary>Edits only this craft's pack membership. Recipe fields and other crafts are never saved here.</summary>
    public void ApplyWorkbenchMembership(long craftId,IReadOnlySet<long> original,IReadOnlySet<long> edited)
    {
        using var c=database.OpenCreationConnection();using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="SELECT COUNT(*) FROM crafts WHERE id=$craft";q.Parameters.AddWithValue("$craft",craftId);
        if(Convert.ToInt64(q.ExecuteScalar())!=1)throw new InvalidOperationException(UiText.Get("Crafts.ApplyNewRecipeBeforeEditingWorkbenches"));
        q.CommandText="SELECT DISTINCT craft_pack_id FROM craft_pack_crafts WHERE craft_id=$craft";var current=new HashSet<long>();
        using(var r=q.ExecuteReader())while(r.Read())current.Add(r.GetInt64(0));
        if(!current.SetEquals(original))throw new InvalidOperationException(UiText.Get("Crafts.ConcurrentWorkbenchMembershipChanges"));
        AddPackMemberships(c,tx,craftId,edited.Except(original));
        foreach(var removed in original.Except(edited))
        {
            q.CommandText="DELETE FROM craft_pack_crafts WHERE craft_id=$craft AND craft_pack_id=$pack";
            if(q.Parameters.Contains("$pack"))q.Parameters["$pack"].Value=removed;else q.Parameters.AddWithValue("$pack",removed);
            q.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
