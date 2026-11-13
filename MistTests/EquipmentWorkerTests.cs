// Author: AAmistAI
using System.Text.Json.Nodes;
using MistApp.Equipment;
using MistCore.Blender;
namespace MistTests;
public sealed class EquipmentWorkerTests
{
    [Fact]
    public void WorkersPartitionCellsAndMergeWithoutErasingOtherCachedRows()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-workers-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try
        {
            var input=Path.Combine(root,"request.json");var cells=new JsonObject();
            for(int i=0;i<7;i++)cells["context"+i]=new JsonObject{["jobKey"]="job"+i,["parts"]=new JsonArray()};
            File.WriteAllText(input,new JsonObject{["gameRoot"]="game",["width"]=512,["height"]=512,["catalogue"]=new JsonObject{["families"]=new JsonArray(new JsonObject{["entries"]=new JsonArray(new JsonObject{["id"]="family",["cells"]=cells})})}}.ToJsonString());
            var plans=BlenderWorkerPlanner.Create(input,root,4);Assert.Equal(4,plans.Count);Assert.Equal(7,plans.Sum(p=>p.Count));
            var assigned=new HashSet<string>();
            foreach(var plan in plans)
            {
                var request=JsonNode.Parse(File.ReadAllText(plan.Input))!;Assert.Equal(512,request["width"]!.GetValue<int>());
                Assert.Equal(Path.Combine(root,"thumbnail-manifest.json"),request["baseManifest"]!.GetValue<string>());
                var checkpoint=new JsonObject();
                foreach(var entry in request["catalogue"]!["families"]![0]!["entries"]!.AsArray())
                foreach(var cell in entry!["cells"]!.AsObject())
                {var key=cell.Value!["jobKey"]!.GetValue<string>();Assert.True(assigned.Add(key));checkpoint[key]=new JsonObject{["status"]="rendered"};}
                File.WriteAllText(Path.Combine(plan.Directory,"thumbnail-manifest.json"),checkpoint.ToJsonString());
            }
            File.WriteAllText(Path.Combine(root,"thumbnail-manifest.json"),"""{"unrelated":{"status":"rendered"}}""");
            BlenderWorkerPlanner.Merge(root,plans);
            Assert.Equal(8,JsonNode.Parse(File.ReadAllText(Path.Combine(root,"thumbnail-manifest.json")))!.AsObject().Count);
        }finally{Directory.Delete(root,true);}
    }
    [Fact]
    public async Task CancelBeforeStartDoesNotLaunchAProcess()
    {
        var job=new BlenderRenderJob();job.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(()=>job.RunAsync("not-a-real-blender","missing","missing",new Progress<BlenderProgress>()));
    }
}
