// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
namespace MistApp.Equipment;

public sealed record AssetHoverDetails(string Chr,string Diffuse)
{
    [System.Text.Json.Serialization.JsonIgnore] public string ChrKey{get;init;}="";
    [System.Text.Json.Serialization.JsonIgnore] public string DiffuseKey{get;init;}="";
}
/// <summary>Lazy, bounded CDF/MTL lookup. Call off the UI thread. No image/model data is loaded.</summary>
public sealed class AssetHoverDetailsCache
{
    private readonly Dictionary<string,(Dictionary<string,(long,long)> Files,AssetHoverDetails Details)> entries=new(StringComparer.OrdinalIgnoreCase);
    private readonly object gate=new();
    private static (long,long) Stamp(string path)
    {var info=new FileInfo(path);return info.Exists?(info.LastWriteTimeUtc.Ticks,info.Length):(0,0);}
    public AssetHoverDetails Read(string gameRoot,string relative)
    {
        var root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRoot));
        var path=Path.GetFullPath(Path.Combine(root,relative.Replace('\\',Path.DirectorySeparatorChar).Replace('/',Path.DirectorySeparatorChar)));
        if(!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return new(UiText.Get("Equipment.AssetBrowser.NoAssetDetailsOutsideGameFolder"),UiText.Get("Equipment.AssetBrowser.AssetDetailsUnavailable"));
        lock(gate)
        {
            try
            {
                if(Path.GetExtension(path).Equals(".chr",StringComparison.OrdinalIgnoreCase)&&File.Exists(path))
                    return new(Path.GetFileName(path),UiText.Get("Equipment.AssetBrowser.NoCdfMaterialLinkDetails")){ChrKey=Path.GetRelativePath(root,path).Replace('\\','/').ToLowerInvariant()};
                if(entries.TryGetValue(path,out var prior)&&prior.Files.All(f=>Stamp(f.Key)==f.Value))return prior.Details;
                if(!File.Exists(path))return new(UiText.Get("Equipment.AssetBrowser.AssetFileMissingDetails"),UiText.Get("Equipment.AssetBrowser.AssetFileMissingDetails"));
                var details=AssetPreviewDetails.Read(root,[relative]).Single();
                var diffuse=details.Textures.Where(t=>t.Map.Equals("Diffuse",StringComparison.OrdinalIgnoreCase)).ToArray();
                // Prefer the outfit texture beside the CDF over shared skin submaterials.
                var local=diffuse.Where(t=>Path.GetDirectoryName(Path.GetFullPath(Path.Combine(root,t.Path)))==Path.GetDirectoryName(path)).ToArray();
                var chosen=local.Length>0?local:diffuse;
                var clothing=chosen.Where(t=>!t.Name.Contains("_nude_",StringComparison.OrdinalIgnoreCase)).ToArray();
                if(clothing.Length>0)chosen=clothing;
                var result=new AssetHoverDetails(details.ModelPath.Length>0?Path.GetFileName(details.ModelPath.Replace('\\','/')):details.Model.Length>0?details.Model+UiText.Get("Equipment.AssetBrowser.MissingAssetNameSuffix"):UiText.Get("Equipment.AssetBrowser.CdfModelUnreadableDetails"),
                    chosen.Length==0?UiText.Get("Equipment.AssetBrowser.CdfDiffuseLinkMissingDetails"):string.Join("; ",chosen.Select(t=>t.Name+(t.Missing?UiText.Get("Equipment.AssetBrowser.MissingAssetNameSuffix"):"")).Distinct())){ChrKey=details.ModelMissing?"":details.ModelPath.Replace('\\','/').ToLowerInvariant(),DiffuseKey=chosen.Length==0||chosen.Any(t=>t.Missing)?"":string.Join("|",chosen.Select(t=>t.Path.Replace('\\','/').ToLowerInvariant()).Distinct().Order())};
                var files=new Dictionary<string,(long,long)>{{path,Stamp(path)}};
                foreach(var dependency in new[]{details.MaterialPath}.Concat(diffuse.Select(t=>t.Path)).Where(p=>p.Length>0))
                {
                    var full=Path.GetFullPath(Path.Combine(root,dependency));
                    if(full.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))files[full]=Stamp(full);
                }
                if(entries.Count>=100000)entries.Clear();
                // Retry unresolved links next time so restored files are picked up.
                if(details.MaterialPath.Length>0&&details.ModelPath.Length>0&&chosen.Length>0&&chosen.All(t=>!t.Missing))entries[path]=(files,result);
                return result;
            }
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {entries.Remove(path);return new(UiText.Get("Equipment.AssetBrowser.AssetReadFailureDetails"),UiText.Get("Equipment.AssetBrowser.AssetDetailsUnavailable"));}
        }
    }
}
