// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Crafts.Services;

namespace MistTests.Crafts;

public sealed class WorkbenchPickerTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(),"MistPackPicker_"+Guid.NewGuid()+".sqlite3");
    private readonly GameDatabase _db;
    private readonly CraftService _service;
    public WorkbenchPickerTests()
    {
        WorkbenchTests.CreateDatabase(_path); _db=new(_path); _db.Open(); _service=new(_db, new MistModules.Items.Services.ItemService(_db));
        using var c=new SqliteConnection($"Data Source={_path};Pooling=False");c.Open();using var q=c.CreateCommand();
        q.CommandText="INSERT INTO doodad_funcs VALUES(100,12,'DoodadFuncCraftPack',99);";q.ExecuteNonQuery();
    }
    [Fact]
    public void PickerResolvesMultiplePacksAndSharedBenchesWithTypedLinks()
    {
        Assert.Equal(new long[]{70,999},_service.SearchPackPicker("packs","",2).Select(p=>p.Id));
        Assert.Equal(new long[]{1,2},_service.SearchPackPicker("benches","",70).Select(p=>p.Id));
        Assert.Equal(1,Assert.Single(_service.SearchPackPicker("benches","Carpentry",70)).Id);
        Assert.Equal(new long[]{10,20},_service.SearchPackPicker("crafts","",70).Select(p=>p.Id));
        Assert.Equal(new long[]{1,2,5},_service.GetCraftPackDestinations(null,[70,999]).Select(p=>p.Id).Order());
    }
    [Fact]
    public void ApplyAddsSeveralPacksWithoutDuplicateMemberships()
    {
        var detail=_service.Load(30);_service.Apply(detail,detail.Records,[70,999,70]);
        Assert.Equal(new long[]{70,999},_service.GetCraftPackIds(30).Order());
        detail=_service.Load(30);_service.Apply(detail,detail.Records,[70,999]);
        using var c=new SqliteConnection($"Data Source={_path};Pooling=False");c.Open();using var q=c.CreateCommand();q.CommandText="SELECT COUNT(*) FROM craft_pack_crafts WHERE craft_id=30";
        Assert.Equal(2L,q.ExecuteScalar());
    }
    [Fact]
    public void MissingPackRollsBackRecipeAndAllMembershipAdditions()
    {
        var detail=_service.Load(30);
        var edited=detail.Records.Select(r=>r with { Values=new(r.Values) }).ToList();
        edited.Single(r=>r.Table=="crafts").Values["title"]="Should roll back";
        Assert.Throws<InvalidOperationException>(()=>_service.Apply(detail,edited,[70,123456]));
        Assert.Empty(_service.GetCraftPackIds(30));
        Assert.True(CraftService.SameSnapshot(detail,_service.Load(30)));
    }
    public void Dispose() { _db.Dispose(); SqliteConnection.ClearAllPools(); if(File.Exists(_path))File.Delete(_path); }
}
