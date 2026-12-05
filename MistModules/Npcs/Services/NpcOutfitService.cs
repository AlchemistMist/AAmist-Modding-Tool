// Author: AAmistAI
using MistCore.Localisation;
using System.Text.RegularExpressions;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
namespace MistModules.Npcs.Services;

public sealed class NpcOutfitService : EntityService
{
    private readonly GameDatabase database;
    public string Table { get; }
    public NpcOutfitService(GameDatabase database, bool weapons = false) : base(database,
        new(UiText.Get("Npcs.OutfitEditorDialogTitle"), weapons ? "equip_pack_weapons" : "equip_pack_cloths", [], [],
            [new("npcs", weapons ? "equip_weapons_id" : "equip_cloths_id")]))
    { this.database = database; Table = weapons ? "equip_pack_weapons" : "equip_pack_cloths"; }
    public static readonly string[] RaceCodes = ["nu","ha","el","dw","fa","fe","wa","da"];
    public static readonly IReadOnlyDictionary<string,string> RaceNames = new Dictionary<string,string>
    { ["nu"]="Nuian",["ha"]="Harani",["el"]="Elf",["dw"]="Dwarf",["fa"]="Fairy",["fe"]="Ferre",["wa"]="Warborn",["da"]="Daru" };
    public static string RaceDisplayName(string code) => code switch
    {
        "el" => UiText.Get("Npcs.OutfitElfRaceLabel"),
        "dw" => UiText.Get("Npcs.OutfitDwarfRaceLabel"),
        "fa" => UiText.Get("Npcs.OutfitFairyRaceLabel"),
        _ => RaceNames.GetValueOrDefault(code, code)
    };

    // This becomes a Compact name, so it must not change with the application UI language.
    public long CreatePack()
    {
        using var db = database.OpenCreationConnection(); using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = $"SELECT COALESCE(MAX(id),0)+1 FROM {Table}"; var id = (long)cmd.ExecuteScalar()!;
        database.Text.InsertRecord(db, tx, Table, new Dictionary<string, object?> { ["id"] = id, ["name"] = "New NPC outfit " + id });
        tx.Commit();
        return id;
    }
    public EntityDetail NewPackDraft()
    {
        using var db=database.OpenConnection();using var cmd=db.CreateCommand();cmd.CommandText=$"SELECT COALESCE(MAX(id),0)+1 FROM {Table}";var id=Convert.ToInt64(cmd.ExecuteScalar());
        cmd.CommandText=$"PRAGMA table_info({Table})";var columns=new List<EntityColumn>();var defaults=new Dictionary<string,string?>();
        using(var r=cmd.ExecuteReader())while(r.Read()){var name=r.GetString(1);columns.Add(new(name,r.GetString(2),r.GetInt64(3)!=0,r.GetInt64(5)!=0));defaults[name]=r.IsDBNull(4)?null:r.GetString(4);}
        var values=new Dictionary<string,object?>();foreach(var column in columns)
        {
            if(column.Name=="id")values[column.Name]=id;else if(column.Name=="name")values[column.Name]="New NPC outfit " + id;
            else if(defaults[column.Name] is {} expression){cmd.CommandText="SELECT "+expression;values[column.Name]=cmd.ExecuteScalar();}
            else values[column.Name]=null;
        }
        return new(id,(string)values["name"]!,[new(Table,id,columns,values)],[]);
    }
    public EntityDetail InsertPack(EntityDetail original,string name,IReadOnlyDictionary<string,long> edits)
    {
        var record=original.Records.Single(r=>r.Table==Table);ValidateItems(record,edits);
        var values=new Dictionary<string,object?>(record.Values){["name"]=name};foreach(var pair in edits)values[pair.Key]=pair.Value;
        using var db=database.OpenCreationConnection();using var transaction=db.BeginTransaction();
        database.Text.InsertRecord(db, transaction, Table, values);
        transaction.Commit();
        return Load(original.Id);
    }
    private void ValidateItems(EntityRecord pack,IReadOnlyDictionary<string,long> values)
    {
        using var db=database.OpenConnection();foreach(var pair in values)
        {
            if(!pack.Columns.Any(c=>c.Name==pair.Key&&c.Name.EndsWith("_id"))||pair.Value<0)throw new ArgumentException(UiText.Format("Npcs.OutfitInvalidPackField", pair.Key));
            if(pair.Value>0&&!pair.Key.Contains("grade")){using var cmd=db.CreateCommand();cmd.CommandText="SELECT COUNT(*) FROM items WHERE id=$id";cmd.Parameters.AddWithValue("$id",pair.Value);if((long)cmd.ExecuteScalar()! == 0)throw new ArgumentException(UiText.Format("Npcs.OutfitEquipmentItemNotFound", pair.Value));}
        }
    }
    private string UserSql => $"SELECT n.id,n.name,n.char_race_id,n.model_id,COALESCE(m.name,''),COALESCE(a.model_file,''),COALESCE(n.equip_weapons_id,0),n.{(Table == "equip_pack_cloths" ? "equip_cloths_id" : "equip_weapons_id")} FROM npcs n LEFT JOIN models m ON m.id=n.model_id LEFT JOIN actor_models a ON a.id=m.sub_id AND m.sub_type='ActorModel' ";
    private static OutfitNpc ReadNpc(Microsoft.Data.Sqlite.SqliteDataReader r) => new(r.GetInt64(0),r.GetString(1),r.GetInt64(2),r.GetInt64(3),r.GetString(4),r.GetString(5),r.GetInt64(6));
    public List<OutfitNpc> Users(long pack)
    {
        using var db = database.OpenConnection(); using var cmd = db.CreateCommand();
        cmd.CommandText = UserSql + $"WHERE n.{(Table == "equip_pack_cloths" ? "equip_cloths_id" : "equip_weapons_id")}=$id ORDER BY n.id";
        cmd.Parameters.AddWithValue("$id", pack); using var r = cmd.ExecuteReader(); var rows = new List<OutfitNpc>();
        while (r.Read()) rows.Add(ReadNpc(r)); return rows;
    }
    public List<OutfitPackSummary> Browse(string query, long? after)
    {
        var page=Search(query,after,false); if(page.Rows.Count==0)return [];
        var packs=page.Rows.ToDictionary(r=>r.Id,r=>new OutfitPackSummary(r.Id,r.Name,[]));
        using var db=database.OpenConnection();using var cmd=db.CreateCommand();
        cmd.CommandText=UserSql+$"WHERE n.{(Table == "equip_pack_cloths" ? "equip_cloths_id" : "equip_weapons_id")} IN ("+string.Join(",",packs.Keys)+") ORDER BY n.id";
        using(var reader=cmd.ExecuteReader())while(reader.Read())packs[reader.GetInt64(7)].Users.Add(ReadNpc(reader));
        cmd.CommandText=$"SELECT * FROM {Table} WHERE id IN ("+string.Join(",",packs.Keys)+")";
        using(var reader=cmd.ExecuteReader())while(reader.Read())
        {
            var id=reader.GetInt64(reader.GetOrdinal("id"));var items=new Dictionary<string,long>();
            for(var i=0;i<reader.FieldCount;i++){var name=reader.GetName(i);if(name.EndsWith("_id")&&!name.Contains("grade"))items[name]=reader.IsDBNull(i)?0:Convert.ToInt64(reader.GetValue(i));}
            packs[id]=packs[id] with {Items=items};
        }
        return page.Rows.Select(r=>packs[r.Id]).ToList();
    }
    public List<OutfitPackSummary> Catalogue()
    {
        var result=new List<OutfitPackSummary>();
        while(true){var rows=Browse("",result.LastOrDefault()?.Id);result.AddRange(rows);if(rows.Count<500)return result;}
    }
    public static List<OutfitPackSummary> Filter(IEnumerable<OutfitPackSummary> packs,string query,string zone,string race,IReadOnlyDictionary<long,HashSet<string>> npcZones)
    {
        query=query.Trim();
        return packs.Where(p=>(query.Length==0||p.Id.ToString()==query||p.Name.Contains(query,StringComparison.OrdinalIgnoreCase))&&
            (zone.Length==0&&race=="All races"||p.Users.Any(n=>(race=="All races"||n.RaceCode==race)&&(zone.Length==0||npcZones.TryGetValue(n.Id,out var zones)&&zones.Contains(zone))))).ToList();
    }
    /// <summary>Matches any enabled slot by item ID, excluding empty slots and the source pack.</summary>
    public static List<RelatedOutfitPack> RelatedPacks(IEnumerable<OutfitPackSummary> catalogue,long sourceId,
        IReadOnlyDictionary<string,long> sourceItems,IReadOnlySet<string> enabledSlots)
    {
        var slots=sourceItems.Where(p=>p.Value>0&&enabledSlots.Contains(p.Key)&&!p.Key.Contains("grade")).ToArray();
        return catalogue.Where(p=>p.Id!=sourceId&&p.Items!=null)
            .Select(p=>new RelatedOutfitPack(p,slots.Where(s=>p.Items!.GetValueOrDefault(s.Key)==s.Value).Select(s=>s.Key).ToArray()))
            .Where(p=>p.MatchingSlots.Length>0).OrderByDescending(p=>p.MatchingSlots.Length)
            .ThenBy(p=>p.Pack.Name,StringComparer.OrdinalIgnoreCase).ThenBy(p=>p.Pack.Id).ToList();
    }
    public static OutfitNpc? RelatedPreviewNpc(OutfitPackSummary related,IEnumerable<OutfitNpc> sourceUsers,string race,string gender)
    {
        var relatedUsers=related.Users.Where(n=>n.Gender==gender&&n.Context.Length>0).ToArray();
        var source=sourceUsers.Where(n=>n.Gender==gender&&n.Context.Length>0).ToArray();
        return relatedUsers.FirstOrDefault(n=>n.RaceCode==race)??source.FirstOrDefault(n=>n.RaceCode==race)
            ??relatedUsers.FirstOrDefault()??source.FirstOrDefault();
    }
    public EntityDetail SavePack(EntityDetail original, string name, IReadOnlyDictionary<string,long> values)
    {
        var pack=original.Records.Single(r=>r.Table==Table);
        if(original.Records.Any(r=>r.Table!=Table && r.Table!="localized_texts"))throw new ArgumentException(UiText.Get("Npcs.OutfitOnlyEquipmentPacksEditable"));
        ValidateItems(pack,values);
        var edited=new Dictionary<string,object?>(pack.Values){["name"]=name};foreach(var pair in values)edited[pair.Key]=pair.Value;
        return Apply(original,original.Records.Select(r=>r.Table==Table?r with {Values=edited}:r).ToList());
    }
    public List<OutfitPiece> Pieces(EntityRecord pack, OutfitNpc npc)
        => pack.Columns.Where(c=>c.Name.EndsWith("_id")&&!c.Name.Contains("grade"))
            .Select(c=>Piece(c.Name,EntityValue.Number(pack,c.Name),npc.Model)).Where(p=>p.Item>0).ToList();
    public OutfitItem Item(long item)
    {
        using var db=database.OpenConnection();using var cmd=db.CreateCommand();cmd.Parameters.AddWithValue("$id",item);
        cmd.CommandText="SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='localized_texts'";
        var localized=(long)cmd.ExecuteScalar()!>0;
        var title=localized?"COALESCE((SELECT NULLIF(en_us,'') FROM localized_texts WHERE tbl_name='items' AND tbl_column_name='name' AND idx=i.id LIMIT 1),i.name)":"i.name";
        cmd.CommandText="SELECT "+title+",COALESCE(ic.filename,'') FROM items i LEFT JOIN icons ic ON ic.id=i.icon_id WHERE i.id=$id";
        string name=item==0?UiText.Get("Npcs.OutfitEmptySlotLabel"):UiText.Get("Npcs.OutfitMissingEquipmentItem"),icon="";using(var r=cmd.ExecuteReader())if(r.Read()){name=r.GetString(0);icon=r.GetString(1);}
        // Keep every race/gender variant. Do not select an arbitrary first armor asset.
        cmd.CommandText="""
            WITH RECURSIVE roots(id) AS (
                SELECT x.asset_id FROM item_armors ar JOIN item_armor_assets x ON x.armor_asset_id=ar.asset_id WHERE ar.item_id=$id
                UNION SELECT aa.default_asset_id FROM item_armors ar JOIN armor_assets aa ON aa.id=ar.asset_id WHERE ar.item_id=$id
                UNION SELECT asset_id FROM item_weapons WHERE item_id=$id
            )
            , chain(id) AS (
                SELECT id FROM roots UNION SELECT a.more_asset_id FROM item_assets a JOIN chain c ON c.id=a.id WHERE a.more_asset_id>0
            )
            SELECT DISTINCT a.model_id,COALESCE(NULLIF(a.path,''),am.model_file,'') AS path
            FROM chain JOIN item_assets a ON a.id=chain.id
            LEFT JOIN models m ON m.id=a.model_id
            LEFT JOIN actor_models am ON am.id=m.sub_id AND m.sub_type='ActorModel'
            WHERE COALESCE(NULLIF(a.path,''),am.model_file,'')<>'' ORDER BY a.model_id,path
            """;
        var assets=new List<OutfitAsset>();using(var r=cmd.ExecuteReader())while(r.Read())assets.Add(new(r.GetInt64(0),r.GetString(1)));
        return new(item,name,icon,assets);
    }
    public OutfitPiece Piece(string slot,long item,long model)
    {var info=Item(item);return new(slot,item,info.Name,info.Icon,info.Assets.FirstOrDefault(a=>a.Model==model)?.Path ?? info.Assets.FirstOrDefault(a=>a.Model==0)?.Path ?? "");}
}
public sealed record OutfitPackSummary(long Id,string Name,List<OutfitNpc> Users,Dictionary<string,long>? Items=null)
{
    public string Label=>$"#{Id} - {Name}";
    public string[] Races=>Users.Select(n=>n.RaceCode).Where(c=>c.Length>0).Distinct().ToArray();
}
public sealed record OutfitNpc(long Id,string Name,long Race,long Model,string ModelName,string Body,long Weapons)
{
    public string Context => OutfitAsset.ContextOf(Body) is {Length:>0} context ? context : ContextFromName();
    private string ContextFromName()
    {
        var name=ModelName.ToLowerInvariant();var race=new[]{("nuian","nu"),("harani","ha"),("elf","el"),("dwarf","dw"),("fairy","fa"),("ferre","fe"),("warborn","wa"),("daru","da")}.FirstOrDefault(x=>name.Contains(x.Item1)).Item2;
        var gender=name.Contains("female")?"f":Regex.IsMatch(name,@"(^|_)male($|_)")?"m":"";
        return race!=null&&gender.Length>0?race+"_"+gender:"";
    }
    public string RaceCode=>Context.Length>0?Context.Split('_')[0]:"";
    public string Gender=>Context.Length>0?Context.Split('_')[1]:"?";
    public string Label=>$"{Id}: {Name} | {(Context.Length>0?Context:ModelName)}";
    public override string ToString()=>Label;
}
public sealed record OutfitAsset(long Model,string Path)
{
    public string Context=>ContextOf(Path);
    public string Name=>Regex.Replace(System.IO.Path.GetFileNameWithoutExtension(Path.Replace('\\','/')),@"^(nu|ha|el|dw|fa|fe|wa|wb|da)_[mf]_","",RegexOptions.IgnoreCase);
    public static string ContextOf(string path){var m=Regex.Match(System.IO.Path.GetFileNameWithoutExtension(path.Replace('\\','/')),@"^(nu|ha|el|dw|fa|fe|wa|wb|da)_([mf])(?:_|$)",RegexOptions.IgnoreCase);return m.Success?m.Groups[1].Value.ToLowerInvariant().Replace("wb","wa")+"_"+m.Groups[2].Value.ToLowerInvariant():"";}
}
public sealed record OutfitAssetLabel(string Text,bool Conflict);
public sealed record OutfitItem(long Id,string Name,string Icon,List<OutfitAsset> Assets)
{
    public OutfitAssetLabel Describe(IReadOnlyList<OutfitNpc> users)
    {
        var contexts=users.Select(n=>n.Context).Where(c=>c.Length>0).Distinct().ToArray();
        var models=users.Select(n=>n.Model).ToHashSet();var races=users.Select(n=>n.RaceCode).Where(c=>c.Length>0).ToHashSet();
        var relevant=Assets.Where(a=>a.Context.Length>0?races.Contains(a.Context.Split('_')[0]):models.Contains(a.Model)||a.Model==0).ToList();
        if(relevant.Count==0)return new(Id==0?"":UiText.Get("Npcs.OutfitNoAssetForPackUsers"),Id>0&&users.Count>0);
        var conflict=Assets.Select(a=>a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any();
        var names=relevant.Select(a=>a.Name).Distinct().ToArray();
        if(names.Length==1)return new(names[0],conflict);
        var raceSpecific=relevant.GroupBy(a=>a.Context.Length>0?a.Context.Split('_')[1]:"?").Any(g=>g.Select(a=>a.Name).Distinct().Count()>1);
        var text=string.Join(", ",relevant.Select(a=>((a.Context.Length==0?"":raceSpecific?a.Context+"_":a.Context.Split('_')[1]+"_")+a.Name)).Distinct());
        return new(text,conflict);
    }
}
public sealed record OutfitPiece(string Slot,long Item,string Name,string Icon,string Path)
{
    public string PreviewKey=>Slot switch{"shirt_id"=>"ar","headgear_id"=>"hm","glove_id"=>"gv","pants_id"=>"pt","shoes_id"=>"bo","back_id"=>"cp","undershirt_id"=>"sh","underpants_id"=>"eb",_=>Slot};
}

public sealed record RelatedOutfitPack(OutfitPackSummary Pack,string[] MatchingSlots);
