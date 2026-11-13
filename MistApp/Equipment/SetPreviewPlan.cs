// Author: AAmistAI
using System.Text.Json;
namespace MistApp.Equipment;
public sealed record PreviewPart(string Part,string Cdf);
public static class SetPreviewPlan
{
    public static object Create(JsonElement catalogue,string context,IReadOnlyList<PreviewPart> parts,bool single)
    {
        if(parts.Count==0)throw new ArgumentException("Select at least one piece.");
        if(single&&parts.Count!=1)throw new ArgumentException("A single-piece preview accepts one piece.");
        var allowed=new HashSet<(string,string)>();
        foreach(var family in catalogue.GetProperty("families").EnumerateArray())
        foreach(var entry in family.GetProperty("entries").EnumerateArray())
        {
            if(!entry.GetProperty("cells").TryGetProperty(context,out var cell))continue;
            foreach(var part in cell.GetProperty("parts").EnumerateArray())allowed.Add((part.GetProperty("part").GetString()!,part.GetProperty("cdf").GetString()!));
        }
        var slots=new HashSet<string>();
        foreach(var part in parts)
        {
            if(!allowed.Contains((part.Part,part.Cdf)))throw new ArgumentException("That piece does not belong to this race/gender in the current catalogue.");
            if(!slots.Add(part.Part=="bt"?"bo":part.Part))throw new ArgumentException("Select only one piece for each equipment slot.");
        }
        return new{families=new[]{new{entries=new[]{new{id="costume-preview",cells=new Dictionary<string,object>{[context]=new{jobKey=single?"single":"set",parts=parts.Select(p=>new{part=p.Part,cdf=p.Cdf}).ToArray()}}}}}}};
    }
}
