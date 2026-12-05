// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
namespace MistApp.Equipment;
public sealed record SharedFamilyFilter(string Cdf,string Context,string Family,bool IncludeDiffuse);
public sealed record SharedFamilyMatches(string[] Families,string[] Paths,AssetHoverDetails Source);
public sealed class SharedAssetFamilies
{
    private readonly AssetHoverDetailsCache cache=new();
    public SharedFamilyMatches Find(string root,JsonElement catalogue,SharedFamilyFilter filter)
    {
        var source=cache.Read(root,filter.Cdf);
        if(source.ChrKey.Length==0||filter.IncludeDiffuse&&source.DiffuseKey.Length==0)
            throw new InvalidOperationException(UiText.Get("Equipment.AssetBrowser.NoReadableChrOrDiffuseToCompareError"));
        var families=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var family in catalogue.GetProperty("families").EnumerateArray())
        foreach(var entry in family.GetProperty("entries").EnumerateArray())
        {
            var name=entry.GetProperty("name").GetString()!;
            foreach(var cell in entry.GetProperty("cells").EnumerateObject())
            foreach(var part in cell.Value.GetProperty("parts").EnumerateArray())
            {
                var path=part.GetProperty("cdf").GetString()!;
                var details=cache.Read(root,path);
                if(details.ChrKey!=source.ChrKey||filter.IncludeDiffuse&&details.DiffuseKey!=source.DiffuseKey)continue;
                families.Add(name);paths.Add(path);
            }
        }
        return new(families.Order(StringComparer.OrdinalIgnoreCase).ToArray(),paths.ToArray(),source);
    }
}
