// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace MistApp.Equipment;
public sealed record EquipmentAssetPlan(string AssetId,string SourceToken,string OriginalRowId,string OriginalFamily,string RowId,string Family,string Slot,string PlannedName,string[] SourceFiles,string Gender=""){public string LegacyAssetId=>EquipmentAssetPlanning.Id(SourceToken);}
public sealed record EquipmentChange(long Sequence,string BatchId,string EntityId,string Kind,string Operation,string Before,string After,string CreatedUtc);
public static class EquipmentAssetPlanning
{
    public static readonly string[] CoreSlots=["hm","ar","gv","pt","bo"];
    public static string Normalize(string value)
    {
        var name=Path.GetFileName(Unscope(value).Trim().Replace('\\','/'));if(new[]{".cdf",".chr",".cgf"}.Contains(Path.GetExtension(name).ToLowerInvariant()))name=Path.GetFileNameWithoutExtension(name);
        return Regex.Replace(name,@"^(nu|ha|el|fe|dw|wa|wb|fa|da)_[mf]_","",RegexOptions.IgnoreCase);
    }
    public static string Unscope(string token)=>token.Length>2&&token[1]==':'&&token[0] is 'm' or 'f'?token[2..]:token;
    public static string Scope(string token)=>token.Length>2&&token[1]==':'&&token[0] is 'm' or 'f'?token[..1]:"";
    public static string PathGender(string path)=>Regex.Match(Path.GetFileName(path.Replace('\\','/')),@"^(?:nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_",RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
    public static string GenderId(string token,string gender)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(token).ToLowerInvariant()+"|"+gender)));
    public static string Slot(string token){var slot=Normalize(token).Split('_')[0];return slot=="bt"?"bo":slot;}
    public static string Id(string token)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(token).ToLowerInvariant())));
    public static IEnumerable<string> Tokens(EquipmentRow row)
    {
        foreach(var field in new[]{row.Head,row.Chest,row.Gloves,row.Legs,row.Feet})foreach(var token in field.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))yield return token;
        using var cells=JsonDocument.Parse(row.SourceParts);
        foreach(var cell in cells.RootElement.EnumerateObject())foreach(var part in cell.Value.GetProperty("parts").EnumerateArray())
            if(!CoreSlots.Contains(part.GetProperty("part").GetString() is "bt"?"bo":part.GetProperty("part").GetString()!))yield return PathGender(part.GetProperty("cdf").GetString()!)+":"+Normalize(part.GetProperty("cdf").GetString()!);
    }
    public static EquipmentSourceIndex Index(IReadOnlyList<EquipmentRow> baseline)=>new(baseline);
    public static List<EquipmentAssetPlan> Create(IReadOnlyList<EquipmentRow> rows,IReadOnlyList<EquipmentRow> baseline,EquipmentSourceIndex? sourceIndex=null)
    {
        sourceIndex??=Index(baseline);var origins=sourceIndex.Origins;
        var result=new List<EquipmentAssetPlan>();
        foreach(var row in rows)foreach(var scoped in sourceIndex.Tokens(row).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var token=Normalize(scoped);var origin=origins.TryGetValue(token,out var found)?found:new EquipmentSourceOrigin("",EquipmentStore.FamilyOf(token),new());
            var requested=Scope(scoped);if(requested.Length==0)requested=PathGender(scoped);var genders=requested.Length>0?new[]{requested}:origin.Files.Keys.ToArray();if(genders.Length==0)genders=["m","f"];
            foreach(var gender in genders){var prefix=token.Split('_')[0];result.Add(new(GenderId(token,gender),token,origin.Row,origin.Family,row.RowId,row.Family,Slot(token),prefix+"_"+row.Family,origin.Files.GetValueOrDefault(gender)??[],gender));}
        }
        // Multiple same-slot pieces stay distinct instead of sharing one output name.
        foreach(var group in result.GroupBy(p=>p.Gender+"|"+p.PlannedName,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).ToArray())
        {var variants=group.OrderBy(p=>p.SourceToken,StringComparer.OrdinalIgnoreCase).ToArray();for(int i=0;i<variants.Length;i++){var at=result.IndexOf(variants[i]);result[at]=variants[i] with{PlannedName=variants[i].PlannedName+"_v"+(i+1).ToString("D2")};}}
        return result;
    }
    public static void Validate(IReadOnlyList<EquipmentRow> rows,IReadOnlyList<EquipmentRow> baseline,EquipmentSourceIndex? sourceIndex=null)
    {
        if(rows.Any(r=>!Regex.IsMatch(r.Family,@"^[a-zA-Z0-9][a-zA-Z0-9_]*$")))throw new InvalidDataException(UiText.Get("Equipment.AssetPlanning.InvalidFamilyNameCharactersError"));
        if(rows.Select(r=>r.Family).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rows.Count)throw new InvalidDataException(UiText.Get("Equipment.AssetPlanning.DuplicateFamilyNameError"));
        var plan=Create(rows,baseline,sourceIndex);
        if(plan.GroupBy(p=>p.AssetId).Any(g=>g.Count()>1))throw new InvalidDataException(UiText.Get("Equipment.AssetPlanning.SourcePieceAssignedTwiceError"));
        if(plan.GroupBy(p=>p.Gender+"|"+p.PlannedName,StringComparer.OrdinalIgnoreCase).Any(g=>g.Select(p=>p.AssetId).Distinct().Count()>1))throw new InvalidDataException(UiText.Get("Equipment.AssetPlanning.DuplicatePlannedAssetNameError"));
    }
}
