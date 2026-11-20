// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistApp.Equipment;
using MistCore.Db.Game;
namespace MistTests;
public sealed class EquipmentSessionTests
{
 private sealed class Fixture:IDisposable
 {
  public string Root{get;}=Path.Combine(Path.GetTempPath(),"mist-session-"+Guid.NewGuid().ToString("N"));public string App=>Path.Combine(Root,"app.db");private readonly GameDatabase game;public EquipmentStore Store{get;}
  public Fixture(){Directory.CreateDirectory(Path.Combine(Root,"game"));var file=Path.Combine(Root,"compact.db");using(var db=new SqliteConnection("Data Source="+file)){db.Open();using var cmd=db.CreateCommand();cmd.CommandText="""
   CREATE TABLE item_assets(id INTEGER,path TEXT);CREATE TABLE localized_texts(idx INTEGER,en_us TEXT,tbl_name TEXT,tbl_column_name TEXT);
   CREATE TABLE item_armor_assets(armor_asset_id INTEGER,asset_id INTEGER);CREATE TABLE armor_assets(id INTEGER,default_asset_id INTEGER);
   CREATE TABLE item_armors(item_id INTEGER,asset_id INTEGER,asset2_id INTEGER);CREATE TABLE items(id INTEGER,name TEXT,level INTEGER,category_id INTEGER);
   INSERT INTO item_assets VALUES(1,'objects/nu_m_ar_cloth01.cdf'),(2,'objects/nu_f_ar_cloth01.cdf'),(3,'objects/nu_m_ar_cloth02.cdf'),(4,'objects/nu_f_ar_cloth02.cdf'),(5,'objects/nu_m_cp_cloth01.cdf'),(6,'objects/nu_f_cp_cloth01.cdf');
   """;cmd.ExecuteNonQuery();}game=new(file);game.Open();Store=Reopen();}
  public EquipmentStore Reopen()=>new(Path.Combine(Root,"game"),game,App);
  public void Dispose(){game.Dispose();SqliteConnection.ClearAllPools();Directory.Delete(Root,true);}
 }
 [Fact]public void FemaleThenWholeFamilyAdjacentMoveKeepsCommentsAndSourceIdentity()
 {
  using var fixture=new Fixture();var s=fixture.Store;var first=s.Rows.Single(r=>r.Family=="cloth01").RowId;var second=s.Rows.Single(r=>r.Family=="cloth02").RowId;var ids=s.AssetPlan().Select(p=>p.AssetId).Order().ToArray();
  s.SetComment("family",first,"My note","Agent task");s.Organize("reorderFamily",first,null,second,null,false,"f","at");var female=s.AssetPlan().Single(p=>p.SourceToken=="ar_cloth01"&&p.Gender=="f");Assert.Equal(second,female.RowId);
  s.Organize("reorderFamily",first,null,second,null,false,"both","at");Assert.Equal("cloth02",s.Rows.Single(r=>r.RowId==first).Family);Assert.Equal(new EquipmentComment("My note","Agent task"),s.ReadComment("family",first));Assert.Equal(ids,s.AssetPlan().Select(p=>p.AssetId).Order());
  s.Organize("renameSet",first,null,null,"cloth09",false,"both");Assert.Equal("cloth09",s.Rows.Single(r=>r.RowId==first).Family);
 }
 [Fact]public void DraftMovesAndNotesAreNotWrittenUntilExplicitSave()
 {
  using var f=new Fixture();var s=f.Store;var a=s.AssetPlan().First(p=>p.SourceToken=="ar_cloth01"&&p.Gender=="m");var target=s.Rows.Single(r=>r.Family=="cloth02").RowId;
  s.Organize("movePiece",a.RowId,a.AssetId,target,null,true,"m");s.SetComment("asset",a.AssetId,"Personal","Fix seam");Assert.True(s.HasUnsavedChanges);
  var before=f.Reopen();Assert.Equal(a.RowId,before.AssetPlan().Single(p=>p.AssetId==a.AssetId).RowId);Assert.Equal("",before.ReadComment("asset",a.AssetId).Note);Assert.Empty(s.Changes());
  s.SaveChanges();var saved=f.Reopen();Assert.Equal(target,saved.AssetPlan().Single(p=>p.AssetId==a.AssetId).RowId);Assert.Equal("Fix seam",saved.ReadComment("asset",a.AssetId).Action);Assert.False(s.HasUnsavedChanges);Assert.Empty(s.SessionHistory());
 }
 [Fact]public void UndoRedoAndResetReturnToLastSavedCheckpoint()
 {
  using var f=new Fixture();var s=f.Store;var row=s.Rows[0].RowId;s.SetComment("family",row,"Saved note","");s.SaveChanges();var checkpoint=s.Revision;
  s.Organize("renameSet",row,null,null,"cloth08",false,"both");s.SetComment("family",row,"Changed","Action");s.UndoSession();Assert.Equal("Saved note",s.ReadComment("family",row).Note);s.RedoSession();Assert.Equal("Changed",s.ReadComment("family",row).Note);s.ResetSession();Assert.Equal(checkpoint,s.Revision);Assert.False(s.HasUnsavedChanges);Assert.Empty(s.SessionHistory());
 }
 [Fact]public void InvalidOperationCannotMutateStateAndMalformedPreviewCacheIsDisposable()
 {
  using var f=new Fixture();var s=f.Store;var before=s.Revision;Assert.Throws<InvalidDataException>(()=>s.Organize("renameSet",s.Rows[0].RowId,null,null,"bad name",false,"both"));Assert.Equal(before,s.Revision);Assert.False(s.HasUnsavedChanges);Assert.Empty(s.SessionHistory());
  File.WriteAllText(Path.Combine(s.Root,"thumbnail-manifest.json"),"{");s.Organize("reorderFamily",s.Rows.Single(r=>r.Family=="cloth01").RowId,null,s.Rows.Single(r=>r.Family=="cloth02").RowId,null,false,"both","at");Assert.True(s.HasUnsavedChanges);Assert.NotEqual(before,s.Revision);Assert.Single(s.SessionHistory());
 }
 [Fact]public void RaceProjectionRetainsAssetIdentityAndInvalidatesAfterSessionChanges()
 {
  using var f=new Fixture();var s=f.Store;
  using var full=System.Text.Json.JsonDocument.Parse(s.UiData());
  using var thin=System.Text.Json.JsonDocument.Parse(s.SorterUiData("nu"));
  Assert.Equal(full.RootElement.GetProperty("assetPlan").EnumerateArray().Select(p=>p.GetProperty("AssetId").GetString()).Order(),thin.RootElement.GetProperty("assetPlan").EnumerateArray().Select(p=>p.GetProperty("AssetId").GetString()).Order());
  var first=s.SorterUiData("nu");Assert.Same(first,s.SorterUiData("nu"));
  var row=s.Rows.Single(r=>r.Family=="cloth01").RowId;s.SetComment("family",row,"Note","");
  using var changed=System.Text.Json.JsonDocument.Parse(s.SorterUiData("nu"));Assert.NotEqual(full.RootElement.GetProperty("revision").GetString(),changed.RootElement.GetProperty("revision").GetString());Assert.True(changed.RootElement.GetProperty("session").GetProperty("dirty").GetBoolean());
  using var other=System.Text.Json.JsonDocument.Parse(s.SorterUiData("el"));Assert.Equal(full.RootElement.GetProperty("assetPlan").GetArrayLength(),other.RootElement.GetProperty("assetPlan").GetArrayLength());
  Assert.All(other.RootElement.GetProperty("catalogue").GetProperty("families").EnumerateArray().SelectMany(g=>g.GetProperty("entries").EnumerateArray()),entry=>{Assert.False(entry.GetProperty("empty").GetBoolean());Assert.Empty(entry.GetProperty("cells").EnumerateObject());Assert.NotEmpty(entry.GetProperty("availability").EnumerateObject());});
  using var daru=System.Text.Json.JsonDocument.Parse(s.SorterUiData("da"));
  Assert.Empty(daru.RootElement.GetProperty("assetPlan").EnumerateArray());
  Assert.All(daru.RootElement.GetProperty("catalogue").GetProperty("families").EnumerateArray().SelectMany(g=>g.GetProperty("entries").EnumerateArray()),entry=>Assert.Empty(entry.GetProperty("availability").EnumerateObject()));
  Assert.Throws<ArgumentException>(()=>s.SorterUiData("invalid"));
 }
 [Fact]public void CachedSourceIndexMatchesUncachedAndExactGenderPathStaysScoped()
 {
  using var f=new Fixture();var s=f.Store;var baseline=s.Rows.ToArray();var index=EquipmentAssetPlanning.Index(baseline);
  Assert.Equal(System.Text.Json.JsonSerializer.Serialize(EquipmentAssetPlanning.Create(baseline,baseline)),System.Text.Json.JsonSerializer.Serialize(EquipmentAssetPlanning.Create(baseline,baseline,index)));
  var exact=new EquipmentRow{RowId="exact",Family="other01",Chest="objects/nu_f_ar_cloth01.cdf"};
  var plan=EquipmentAssetPlanning.Create(new[]{exact},baseline,index);Assert.Single(plan);Assert.Equal("f",plan[0].Gender);Assert.All(plan[0].SourceFiles,path=>Assert.Contains("_f_",path));
 }
 [Fact]public async Task SessionCommandsRunOffCallerAndRejectStaleDialogRevisions()
 {
  using var fixture = new Fixture();
  var store = fixture.Store;
  var revision = store.Revision;
  var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var command = store.RunSessionCommandAsync(revision, () =>
  {
   started.SetResult();
   finish.Task.GetAwaiter().GetResult();
   store.SetComment("family", store.Rows[0].RowId, "First", "");
  });
  try
  {
   await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
   Assert.False(command.IsCompleted);
   Assert.True(store.IsSessionBusy);
  }
  finally
  {
   finish.SetResult();
   await command.WaitAsync(TimeSpan.FromSeconds(10));
  }
  Assert.True((await command).Changed);
  Assert.False(store.IsSessionBusy);
  await Assert.ThrowsAsync<InvalidOperationException>(() => store.RunSessionCommandAsync(revision,
   () => store.SetComment("family", store.Rows[0].RowId, "Stale", "")));
  Assert.Equal("First", store.ReadComment("family", store.Rows[0].RowId).Note);
 }
 [Fact]public void ChrOwnerPlanSupportsTransferUndoRedoResetSaveAndFamilyRenameWithoutMovingFiles()
 {
  using var fixture=new Fixture();var store=fixture.Store;var folder=Path.Combine(fixture.Root,"game","objects");Directory.CreateDirectory(folder);
  File.WriteAllBytes(Path.Combine(folder,"body.chr"),[1,2,3]);File.WriteAllBytes(Path.Combine(folder,"cloth.dds"),[]);
  File.WriteAllText(Path.Combine(folder,"cloth.mtl"),"<Material><Textures><Texture Map='Diffuse' File='cloth.dds'/></Textures></Material>");
  foreach(var name in new[]{"nu_m_ar_cloth01.cdf","nu_m_ar_cloth02.cdf"})File.WriteAllText(Path.Combine(folder,name),"<CharacterDefinition><Model File='body.chr' Material='cloth.mtl'/></CharacterDefinition>");
  var first=store.AssetPlan().Single(p=>p.Family=="cloth01"&&p.Gender=="m"&&p.Slot=="ar");var second=store.AssetPlan().Single(p=>p.Family=="cloth02"&&p.Gender=="m"&&p.Slot=="ar");
  var revision=store.Revision;store.MakeChrOwner(first.AssetId,"objects/nu_m_ar_cloth01.cdf");
  Assert.NotEqual(revision,store.Revision);Assert.True(store.HasUnsavedChanges);Assert.Equal("nu_m_ar_cloth01.chr",Assert.Single(store.ChrOwnershipPlans()).PlannedFileName);
  store.MakeChrOwner(second.AssetId,"objects/nu_m_ar_cloth02.cdf");Assert.Equal(second.AssetId,Assert.Single(store.ChrOwnershipPlans()).OwnerAssetId);
  store.UndoSession();Assert.Equal(first.AssetId,Assert.Single(store.ChrOwnershipPlans()).OwnerAssetId);
  store.RedoSession();Assert.Equal(second.AssetId,Assert.Single(store.ChrOwnershipPlans()).OwnerAssetId);
  store.ResetSession();Assert.Empty(store.ChrOwnershipPlans());Assert.False(store.HasUnsavedChanges);
  store.MakeChrOwner(first.AssetId,"objects/nu_m_ar_cloth01.cdf");store.SaveChanges();Assert.False(store.HasUnsavedChanges);
  var reopened=fixture.Reopen();Assert.Equal(first.AssetId,Assert.Single(reopened.ChrOwnershipPlans()).OwnerAssetId);
  reopened.Organize("renameSet",first.RowId,null,null,"renamed01",false);Assert.Equal("nu_m_ar_renamed01.chr",Assert.Single(reopened.ChrOwnershipPlans()).PlannedFileName);
  Assert.Equal(new byte[]{1,2,3},File.ReadAllBytes(Path.Combine(folder,"body.chr")));Assert.False(File.Exists(Path.Combine(folder,"nu_m_ar_cloth01.chr")));
  Assert.Throws<ArgumentException>(()=>store.MakeChrOwner(first.AssetId,"objects/nu_m_ar_cloth02.cdf"));
 }

}
