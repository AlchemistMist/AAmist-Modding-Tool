// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
namespace MistApp.Equipment;
public sealed record PreviewPart(string Part,string Cdf);
public static class SetPreviewPlan
{
    public static object Create(JsonElement catalogue,string context,IReadOnlyList<PreviewPart> parts,bool single)
    {
        if(parts.Count==0)throw new ArgumentException(UiText.Get("Equipment.SetPreview.SelectAtLeastOnePieceError"));
        if(single&&parts.Count!=1)throw new ArgumentException(UiText.Get("Equipment.SetPreview.SinglePieceLimitError"));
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
            if(!allowed.Contains((part.Part,part.Cdf)))throw new ArgumentException(UiText.Get("Equipment.SetPreview.PieceDoesNotMatchRaceOrGenderError"));
            if(!slots.Add(part.Part=="bt"?"bo":part.Part))throw new ArgumentException(UiText.Get("Equipment.SetPreview.OnePiecePerSlotError"));
        }
        return new{families=new[]{new{entries=new[]{new{id="costume-preview",cells=new Dictionary<string,object>{[context]=new{jobKey=single?"single":"set",parts=parts.Select(p=>new{part=p.Part,cdf=p.Cdf}).ToArray()}}}}}}};
    }
}
