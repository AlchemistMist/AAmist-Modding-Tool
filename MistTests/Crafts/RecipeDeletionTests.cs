// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Crafts.Services;

using MistTests.Helpers;

namespace MistTests.Crafts;
public sealed class RecipeDeletionTests : IDisposable
{
    private readonly string _path=Path.Combine(Path.GetTempPath(),"MistRecipeDeletion_"+Guid.NewGuid()+".sqlite3");
    private readonly GameDatabase _db;
    private readonly CraftService _service;
    public RecipeDeletionTests(){WorkbenchTests.CreateDatabase(_path);_db=new(_path);_db.Open();_service=new(_db, new MistModules.Items.Services.ItemService(_db));}
    private long Count(string table,string where="1=1")
    {
        using var c=_db.OpenConnection();using var q=c.CreateCommand();q.CommandText=$"SELECT COUNT(*) FROM {table} WHERE {where}";return Convert.ToInt64(q.ExecuteScalar());
    }
    private void Sql(string sql){using var c=CompactFixture.OpenSeedConnection(_db);using var q=c.CreateCommand();q.CommandText=sql;q.ExecuteNonQuery();}
    [Fact]
    public void DeleteRemovesRecipeOwnedRowsAndMembershipLinksButKeepsSharedDefinitions()
    {
        Sql("INSERT INTO doodad_func_craft_start_crafts VALUES(2,8,10); INSERT INTO localized_texts(id,tbl_name,tbl_column_name,idx,en_us) VALUES(9999,'skills','name',10,'Keep shared text')");
        var original=_service.Load(10);var shared=new[]{"skills","craft_a_categories","craft_b_categories","craft_c_categories","craft_d_categories","craft_packs","items","doodad_func_craft_starts","doodad_func_craft_packs"}.ToDictionary(t=>t,t=>Count(t));
        var other=_service.Load(20);_service.DeleteRecipe(original);
        Assert.Equal(0,Count("crafts","id=10"));Assert.Equal(0,Count("craft_products","craft_id=10"));Assert.Equal(0,Count("craft_materials","craft_id=10"));
        Assert.Equal(0,Count("craft_pack_crafts","craft_id=10"));Assert.Equal(0,Count("doodad_func_craft_start_crafts","craft_id=10"));Assert.Equal(0,Count("localized_texts","tbl_name='crafts' AND idx=10"));
        Assert.Equal(1,Count("localized_texts","tbl_name='skills' AND idx=10"));Assert.True(CraftService.SameSnapshot(other,_service.Load(20)));
        foreach(var pair in shared)Assert.Equal(pair.Value,Count(pair.Key));
    }
    [Fact]
    public void FailedDeleteRollsBackAllOwnedRowsAndStaleSnapshotsCannotDelete()
    {
        var original=_service.Load(10);Sql("UPDATE crafts SET cost=123 WHERE id=10");Assert.Throws<InvalidOperationException>(()=>_service.DeleteRecipe(original));
        original=_service.Load(10);Sql("CREATE TABLE external_reference (craft_id INTEGER REFERENCES crafts(id)); INSERT INTO external_reference VALUES(10)");
        Assert.Throws<SqliteException>(()=>_service.DeleteRecipe(original));Assert.True(CraftService.SameSnapshot(original,_service.Load(10)));Assert.Contains(70,_service.GetCraftPackIds(10));
    }
    [Fact]
    public void ReferencedRecipeIsNotDeletedOrDetachedFromOtherFeatures()
    {
        Sql("CREATE TABLE quest_act_obj_crafts (id INTEGER PRIMARY KEY,craft_id INTEGER); INSERT INTO quest_act_obj_crafts VALUES(1,10)");
        var original=_service.Load(10);var error=Assert.Throws<InvalidOperationException>(()=>_service.DeleteRecipe(original));Assert.Contains("quest_act_obj_crafts",error.Message);
        Assert.True(CraftService.SameSnapshot(original,_service.Load(10)));Assert.Equal(1,Count("quest_act_obj_crafts"));Assert.Contains(70,_service.GetCraftPackIds(10));
    }
    [Fact]
    public void NewRecipesGetIndependentProductRowsForTheSameItem()
    {
        long Create()
        {
            var draft=_service.NewCraft();var output=_service.NewComponent("craft_products",-1,1,-2);output.Values["amount"]=1L;
            return _service.Apply(draft,draft.Records.Append(output).ToList());
        }
        var first=Create();var second=Create();var a=_service.Load(first);var b=_service.Load(second);
        var outputA=Assert.Single(a.Records,r=>r.Table=="craft_products");var outputB=Assert.Single(b.Records,r=>r.Table=="craft_products");
        Assert.NotEqual(outputA.Values["id"],outputB.Values["id"]);Assert.NotEqual(first,second);
        var edited=b.Records.Select(r=>r with { Values=new(r.Values) }).ToList();edited.Single(r=>r.Table=="craft_products").Values["amount"]=7L;_service.Apply(b,edited);
        Assert.True(CraftService.SameSnapshot(a,_service.Load(first)));Assert.Equal("7",CraftField.Format(_service.Load(second).Records.Single(r=>r.Table=="craft_products").Values["amount"]));
    }
    public void Dispose(){_db.Dispose();SqliteConnection.ClearAllPools();File.Delete(_path);}
}
