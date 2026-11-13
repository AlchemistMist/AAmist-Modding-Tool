// Author: AAmistAI
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace MistApp.Equipment;
public static class PiecePreviewCache
{
    public const int Size=512;
    private static readonly object CacheGate=new();
    private static readonly Dictionary<string,(long Stamp,long Length,JsonDocument Document)> Snapshots=new(StringComparer.OrdinalIgnoreCase);
    private static JsonDocument Snapshot(string path)
    {
        var info=new FileInfo(path);
        if(Snapshots.TryGetValue(path,out var prior)&&prior.Stamp==info.LastWriteTimeUtc.Ticks&&prior.Length==info.Length)return prior.Document;
        var next=ReadManifest(path);prior.Document?.Dispose();
        Snapshots[path]=(info.LastWriteTimeUtc.Ticks,info.Length,next);return next;
    }
    public static string Key(string context,PreviewPart part)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(context+"\n"+part.Part+"\n"+part.Cdf)));
    public static object Catalogue(JsonElement catalogue)
    {
        var jobs=new Dictionary<string,object>();
        foreach(var family in catalogue.GetProperty("families").EnumerateArray())
        foreach(var entry in family.GetProperty("entries").EnumerateArray())
        foreach(var cell in entry.GetProperty("cells").EnumerateObject())
        foreach(var p in cell.Value.GetProperty("parts").EnumerateArray())
        {
            var part=new PreviewPart(p.GetProperty("part").GetString()!,p.GetProperty("cdf").GetString()!);var key=Key(cell.Name,part);
            jobs.TryAdd(key,new{id="piece-preview",cells=new Dictionary<string,object>{[cell.Name]=new{jobKey=key,parts=new[]{new{part=part.Part,cdf=part.Cdf}}}}});
        }
        return new{families=new[]{new{entries=jobs.Values.ToArray()}}};
    }
    public static (string Image,string[] Warnings)? Find(string cacheRoot,string context,PreviewPart part)
    {
        var manifest=Path.Combine(cacheRoot,"images","pieces","thumbnail-manifest.json");
        if(!File.Exists(manifest))return null;
        JsonElement record;
        lock(CacheGate)
        {
            if(!Snapshot(manifest).RootElement.TryGetProperty(Key(context,part),out var found))return null;
            record=found.Clone();
        }
        var status=record.GetProperty("status").GetString();if(status is not ("rendered" or "partial"))return null;
        if(!record.TryGetProperty("width",out var width)||width.GetInt32()!=Size||record.GetProperty("height").GetInt32()!=Size)return null;
        foreach(var dependency in record.GetProperty("dependencies").EnumerateObject())
        {
            var hash=File.Exists(dependency.Name)?Hash(dependency.Name):"missing";
            if(hash!=dependency.Value.GetString())return null;
        }
        var image=record.GetProperty("image").GetString()!;
        var file=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(manifest)!,image));
        if(!file.StartsWith(Path.GetFullPath(Path.GetDirectoryName(manifest)!)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!File.Exists(file)||Hash(file)!=record.GetProperty("imageHash").GetString())return null;
        return ("images/pieces/"+image,record.GetProperty("warnings").EnumerateArray().Select(w=>w.GetString()!).ToArray());
    }
    public static Dictionary<string,object> Index(string cacheRoot)
    {
        var result=new Dictionary<string,object>();
        var manifest=Path.Combine(cacheRoot,"images","pieces","thumbnail-manifest.json");
        if(!File.Exists(manifest))return result;
        lock(CacheGate)
        {
        foreach(var entry in Snapshot(manifest).RootElement.EnumerateObject())
        {
            var r=entry.Value;if(r.GetProperty("status").GetString() is not ("rendered" or "partial"))continue;
            if(!r.TryGetProperty("width",out var width)||width.GetInt32()!=Size||r.GetProperty("height").GetInt32()!=Size)continue;
            using var identity=JsonDocument.Parse(r.GetProperty("identity").GetString()!);
            var parts=identity.RootElement[2];if(parts.GetArrayLength()!=1)continue;
            var key=identity.RootElement[1].GetString()+"|"+parts[0].GetProperty("cdf").GetString();
            result[key]=new{image="images/pieces/"+r.GetProperty("image").GetString(),warnings=r.GetProperty("warnings").EnumerateArray().Select(w=>w.GetString()).ToArray()};
        }
        return result;
        }
    }
    private static JsonDocument ReadManifest(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        return JsonDocument.Parse(stream);
    }
    private static string Hash(string path){using var stream=File.OpenRead(path);return Convert.ToHexStringLower(SHA256.HashData(stream));}
}
