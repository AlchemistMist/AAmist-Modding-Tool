// Author: AAmistAI
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace MistCore.Blender;
public sealed record BlenderWorkerPlan(string Input,string Directory,int Count);
public static class BlenderWorkerPlanner
{
    public static IReadOnlyList<BlenderWorkerPlan> Create(string input,string output,int workers)
    {
        if(workers<1||workers>8)throw new ArgumentOutOfRangeException(nameof(workers));
        var source=JsonNode.Parse(File.ReadAllText(input))!.AsObject();var jobs=new List<JsonObject>();var keys=new HashSet<string>();
        foreach(var family in source["catalogue"]!["families"]!.AsArray())
        foreach(var entry in family!["entries"]!.AsArray())
        foreach(var cell in entry!["cells"]!.AsObject())
        {
            if(!keys.Add(cell.Value!["jobKey"]!.GetValue<string>()))throw new InvalidDataException("Duplicate render job key.");
            jobs.Add(new JsonObject{["id"]=entry["id"]!.DeepClone(),["cells"]=new JsonObject{[cell.Key]=cell.Value.DeepClone()}});
        }
        workers=Math.Min(workers,jobs.Count);if(workers==0)return [];
        var run=Path.Combine(output,"workers",Guid.NewGuid().ToString("N"));var plans=new List<BlenderWorkerPlan>();
        for(int i=0;i<workers;i++)
        {
            var directory=Path.Combine(run,(i+1).ToString());System.IO.Directory.CreateDirectory(directory);
            var entries=new JsonArray(jobs.Where((_,index)=>index%workers==i).Select(j=>(JsonNode)j.DeepClone()).ToArray());
            var request=(JsonObject)source.DeepClone();
            request["catalogue"]=new JsonObject{["families"]=new JsonArray(new JsonObject{["entries"]=entries})};
            request["output"]=Path.GetFullPath(output);request["baseManifest"]=Path.GetFullPath(Path.Combine(output,"thumbnail-manifest.json"));
            request["manifestFile"]=Path.Combine(directory,"thumbnail-manifest.json");request["summaryFile"]=Path.Combine(directory,"thumbnail-summary.txt");
            var path=Path.Combine(directory,"request.json");File.WriteAllText(path,request.ToJsonString());plans.Add(new(path,directory,entries.Count));
        }
        return plans;
    }
    public static void Merge(string output,IReadOnlyList<BlenderWorkerPlan> plans)
    {
        var path=Path.Combine(output,"thumbnail-manifest.json");
        var merged=File.Exists(path)?JsonNode.Parse(File.ReadAllText(path))!.AsObject():new JsonObject();
        foreach(var plan in plans)
        {
            var manifest=Path.Combine(plan.Directory,"thumbnail-manifest.json");if(!File.Exists(manifest))continue;
            foreach(var entry in JsonNode.Parse(File.ReadAllText(manifest))!.AsObject())merged[entry.Key]=entry.Value!.DeepClone();
        }
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";File.WriteAllText(temp,merged.ToJsonString());File.Move(temp,path,true);
    }
}
