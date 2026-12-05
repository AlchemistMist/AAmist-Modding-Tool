// Author: AAmistAI
using MistCore.Localisation;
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
    internal static string PublishedImage(PreviewPart part)=>part.Part+"/"+Path.GetFileNameWithoutExtension(part.Cdf)+".png";
    public static object Catalogue(JsonElement catalogue, bool publishByCdf=false)
    {
        var pieces=new Dictionary<string,(string Context,PreviewPart Part,JsonElement Data)>();
        foreach(var family in catalogue.GetProperty("families").EnumerateArray())
        foreach(var entry in family.GetProperty("entries").EnumerateArray())
        foreach(var cell in entry.GetProperty("cells").EnumerateObject())
        foreach(var p in cell.Value.GetProperty("parts").EnumerateArray())
        {
            var part=new PreviewPart(p.GetProperty("part").GetString()!,p.GetProperty("cdf").GetString()!);var key=Key(cell.Name,part);
            pieces.TryAdd(key,(cell.Name,part,p));
        }
        var conflicts=publishByCdf ? pieces.Values.GroupBy(x=>PublishedImage(x.Part),StringComparer.OrdinalIgnoreCase)
            .Where(group=>group.Count()>1).Select(group=>group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        var jobs=new List<object>();
        foreach(var (key,(context,part,data)) in pieces)
        {
            if(publishByCdf&&data.TryGetProperty("blank",out var blank)&&blank.GetBoolean())continue;
            var parts=new[]{new{part=part.Part,cdf=part.Cdf}};
            object cell=new{jobKey=key,parts};
            if(publishByCdf)
            {
                var image=PublishedImage(part);
                JsonElement? compact=data.TryGetProperty("compact",out var link)?link:null;
                cell=new{jobKey=key,parts,publishedImage=image,compact,
                    selectionErrors=conflicts.Contains(image)?new[]{UiText.Format("Equipment.ArmourBrowser.DuplicateCdfThumbnailNameWarning",image)}:Array.Empty<string>()};
            }
            jobs.Add(new{id="piece-preview",cells=new Dictionary<string,object>{[context]=cell}});
        }
        return new{families=new[]{new{entries=jobs.ToArray()}}};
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
        var image=record.GetProperty("image").GetString()!;
        if(record.TryGetProperty("dependencyStamps",out var stamps))
        {
            if(!image.Equals(PublishedImage(part),StringComparison.Ordinal)||!stamps.EnumerateObject().Any())return null;
            foreach(var dependency in stamps.EnumerateObject())
            {
                var info=new FileInfo(dependency.Name);
                if(dependency.Value.ValueKind==JsonValueKind.Null){if(info.Exists)return null;continue;}
                if(!info.Exists||info.Length!=dependency.Value[0].GetInt64()||
                    info.LastWriteTimeUtc.Ticks-DateTime.UnixEpoch.Ticks!=dependency.Value[1].GetInt64())return null;
            }
        }
        else foreach(var dependency in record.GetProperty("dependencies").EnumerateObject())
        {
            var hash=File.Exists(dependency.Name)?Hash(dependency.Name):"missing";
            if(hash!=dependency.Value.GetString())return null;
        }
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
