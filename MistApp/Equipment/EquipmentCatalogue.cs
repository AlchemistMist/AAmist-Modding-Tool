// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MistCore.Db.Game;

namespace MistApp.Equipment;
public static class EquipmentCatalogue
{
    private static readonly (string Code,string Name)[] Races=[("nu","Nuian"),("ha","Harani"),("el","Elf"),("fe","Ferre"),("dw","Dwarf"),("wa","Warborn"),("fa","Fairy"),("da","Daru")];
    private static readonly Regex Pattern = new(@"^(nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_(ar|hm|gv|pt|bo|bt|cp|sh|ac|eb)_(.+)$",RegexOptions.IgnoreCase);
    public static JsonDocument Scan(GameDatabase database,string gameRoot)
    {
        if(!database.IsOpen)throw new InvalidOperationException(UiText.Get("Equipment.Manager.LoadCompactBeforeOpeningError"));
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var db=database.OpenConnection())using(var cmd=db.CreateCommand())
        { cmd.CommandText="SELECT path FROM item_assets WHERE path IS NOT NULL";using var r=cmd.ExecuteReader();while(r.Read())paths.Add(r.GetString(0).Replace('\\','/')); }
        var wearables=Path.Combine(gameRoot,"objects","characters","wearables");
        if(Directory.Exists(wearables))foreach(var file in Directory.EnumerateFiles(wearables,"*",SearchOption.AllDirectories))
            if(new[]{".cdf",".chr",".cgf"}.Contains(Path.GetExtension(file).ToLowerInvariant()))paths.Add(Path.GetRelativePath(gameRoot,file).Replace('\\','/'));
        var entries=new Dictionary<string,JsonObject>(StringComparer.OrdinalIgnoreCase);
        foreach(var path in paths.OrderBy(p=>p.EndsWith(".cdf",StringComparison.OrdinalIgnoreCase)?0:1).ThenBy(p=>p,StringComparer.Ordinal))
        {
            if(!new[]{".cdf",".chr",".cgf"}.Contains(Path.GetExtension(path).ToLowerInvariant()))continue;
            var match=Pattern.Match(Path.GetFileNameWithoutExtension(path));if(!match.Success)continue;
            var id=match.Groups[4].Value;var context=match.Groups[1].Value.ToLowerInvariant().Replace("wb","wa")+"_"+match.Groups[2].Value.ToLowerInvariant();
            if(!entries.TryGetValue(id,out var entry))entries[id]=entry=new JsonObject{["id"]=id,["name"]=id,["cells"]=new JsonObject()};
            var cells=(JsonObject)entry["cells"]!;
            if(cells[context] is not JsonObject cell)cells[context]=cell=new JsonObject{["parts"]=new JsonArray()};
            var parts=(JsonArray)cell["parts"]!;var part=match.Groups[3].Value.ToLowerInvariant();
            if(parts.Any(p=>p!["part"]!.GetValue<string>()==part))continue;
            parts.Add(new JsonObject{["part"]=part,["cdf"]=path});
        }
        return Document(entries.Values.Select(e=>("sets",e)));
    }
    private static JsonDocument Document(IEnumerable<(string Group,JsonObject Entry)> entries)
    {
        var families=new JsonArray();
        foreach(var group in entries.GroupBy(e=>(e.Group,Family:Regex.Replace(e.Entry["id"]!.GetValue<string>(), @"[0-9]+[a-z]?$", ""))).OrderBy(g=>g.Key.Group).ThenBy(g=>g.Key.Family))
            families.Add(new JsonObject{["id"]=group.Key.Group+"__"+group.Key.Family,["name"]=group.Key.Family,["entries"]=new JsonArray(group.Select(e=>(JsonNode)e.Entry).ToArray())});
        return JsonDocument.Parse(new JsonObject{["races"]=new JsonArray(Races.Select(r=>(JsonNode)new JsonObject{["code"]=r.Code,["name"]=r.Name}).ToArray()),["families"]=families}.ToJsonString());
    }
    public static JsonDocument Compose(List<EquipmentRow> rows,JsonDocument source,string gameRoot,string cache,JsonObject? thumbnailSummary=null)
    {
        var available=source.RootElement.GetProperty("families").EnumerateArray().SelectMany(f=>f.GetProperty("entries").EnumerateArray()).SelectMany(e=>e.GetProperty("cells").EnumerateObject()).SelectMany(c=>c.Value.GetProperty("parts").EnumerateArray()).Select(p=>p.GetProperty("cdf").GetString()!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var lookup = available.SelectMany(path=>new[]{path,Path.GetFileNameWithoutExtension(path),Path.GetFileNameWithoutExtension(path)[5..]}.Select(token=>(token,path)))
            .GroupBy(x=>x.token,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.Select(x=>x.path).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),StringComparer.OrdinalIgnoreCase);
        var results=new List<(string,JsonObject)>();
        var thumbsPath=Path.Combine(cache,"thumbnail-manifest.json");
        JsonObject? thumbs=thumbnailSummary;
        if(thumbs==null&&File.Exists(thumbsPath))
        {
            using var stream=new FileStream(thumbsPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            thumbs=JsonNode.Parse(stream) as JsonObject;
        }
        foreach(var row in rows)
        {
            var cells=new JsonObject();
            using var original=JsonDocument.Parse(row.SourceParts);
            foreach(var cell in original.RootElement.EnumerateObject())
            {
                var extra=cell.Value.GetProperty("parts").EnumerateArray().Where(p=>!new[]{"hm","ar","gv","pt","bo","bt"}.Contains(p.GetProperty("part").GetString())).ToArray();
                if(extra.Length>0)cells[cell.Name]=new JsonObject{["parts"]=JsonNode.Parse(JsonSerializer.Serialize(extra))};
            }
            var failures=new List<string>();
            foreach(var (slot,value) in new[]{("hm",row.Head),("ar",row.Chest),("gv",row.Gloves),("pt",row.Legs),("bo",row.Feet)})
            foreach(var raw in value.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
            {
                var gender=EquipmentAssetPlanning.Scope(raw);var token=EquipmentAssetPlanning.Unscope(raw).Replace('\\','/');
                var found=lookup.TryGetValue(token,out var resolved)?resolved.ToList():new List<string>();
                // An explicit game-relative asset can be new and not indexed yet.
                if(found.Count==0 && token.Contains('/') && new[]{".cdf",".chr",".cgf"}.Contains(Path.GetExtension(token).ToLowerInvariant()))found.Add(token);
                if(found.Count==0){failures.Add(UiText.Format("Equipment.Catalogue.UnresolvedAssetTokenError",token));continue;}
                if(gender.Length>0)found=found.Where(p=>EquipmentAssetPlanning.PathGender(p)==gender).ToList();
                foreach(var path in found)
                {
                    var absolute=Path.GetFullPath(Path.Combine(gameRoot,path));
                    if(!absolute.StartsWith(Path.GetFullPath(gameRoot)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(UiText.Format("Equipment.Catalogue.AssetPathOutsideGameError",path));
                    var match=Pattern.Match(Path.GetFileNameWithoutExtension(path));
                    if(!match.Success || (match.Groups[3].Value!=slot && !(slot=="bo" && match.Groups[3].Value=="bt"))){failures.Add(UiText.Format("Equipment.Catalogue.AssetInWrongSlotError",token));continue;}
                    var context=match.Groups[1].Value.Replace("wb","wa")+"_"+match.Groups[2].Value;
                    if(cells[context] is not JsonObject cell)cells[context]=cell=new JsonObject{["parts"]=new JsonArray()};
                    var parts=(JsonArray)cell["parts"]!;
                    if(!parts.Any(p=>p!["cdf"]!.GetValue<string>()==path))parts.Add(new JsonObject{["part"]=match.Groups[3].Value,["cdf"]=path});
                }
            }
            foreach(var pair in cells)
            {
                var cell=(JsonObject)pair.Value!;var parts=cell["parts"]!;
                var signature=parts.ToJsonString();var key=row.RowId+"/"+pair.Key;
                if(thumbs?[key] is JsonObject thumb && thumb["parts"]?.GetValue<string>()==signature && JsonNode.Parse(thumb["identity"]?.GetValue<string>() ?? "[]")?[0]?.GetValue<string>()==row.Family)
                {foreach(var field in new[]{"image","status","warnings"})if(thumb[field]!=null)cell[field]=thumb[field]!.DeepClone();}
                else {cell["status"]="pending";cell["warnings"]=new JsonArray(UiText.Get("Equipment.Thumbnails.GenerateForSavedPartsHint"));}
                if(failures.Count>0){cell["selectionErrors"]=new JsonArray(failures.Select(f=>(JsonNode)JsonValue.Create(f)!).ToArray());cell["image"]="";cell["warnings"]=new JsonArray(failures.Select(f=>(JsonNode)JsonValue.Create(f)!).ToArray());cell["status"]="error";}
                cell["jobKey"]=key;
            }
            var allPaths=cells.SelectMany(c=>((JsonArray)c.Value!["parts"]!).Select(p=>p!["cdf"]!.GetValue<string>())).ToArray();
            var group=allPaths.Any(p=>p.Contains("/capes/"))?"capes":allPaths.Any(p=>p.Contains("/cosplay/"))?"cosplay":allPaths.Any(p=>p.Contains("/loose/"))?"loose":"sets";
            results.Add((group,new JsonObject{["id"]=row.Family,["name"]=row.Family,["rowId"]=row.RowId,["warnings"]=new JsonArray(failures.Select(f=>(JsonNode)JsonValue.Create(f)!).ToArray()),["cells"]=cells}));
        }
        return Document(results);
    }
}
