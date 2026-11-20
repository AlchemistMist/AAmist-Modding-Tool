// Author: AAmistAI
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace MistApp.Equipment;
public sealed record EquipmentComment(string Note,string Action);
public sealed record EquipmentSessionResult(bool Changed,string Revision);
public sealed record EquipmentSessionHistory(string Description,string CreatedUtc);
public sealed partial class EquipmentStore
{
 private readonly object sessionGate=new();private int sessionBusy;
 private EquipmentSourceIndex? sourceIndex;private EquipmentSourceIndex SourceIndex=>sourceIndex??=EquipmentAssetPlanning.Index(BaselineRows);
 private List<EquipmentRow>? sourceRows;private List<EquipmentAssetPlan>? cachedPlan;private byte[]? uiData;private readonly Dictionary<string,byte[]> sorterData=new();private string? currentRevision;
 private Dictionary<string,EquipmentComment> comments=new();private string savedRows="",savedComments="";private volatile bool sessionDirty;
 private sealed record SessionEdit(Dictionary<string,string?> Before,Dictionary<string,string?> After,Dictionary<string,EquipmentComment> NotesBefore,Dictionary<string,EquipmentComment> NotesAfter,EquipmentSessionHistory Info,Dictionary<string,ChrOwnership> OwnersBefore,Dictionary<string,ChrOwnership> OwnersAfter);
 private readonly List<SessionEdit> sessionHistory=[];private int historyCursor;
 private JsonObject? thumbSummary;private long thumbStamp=-1,thumbLength=-1;private Dictionary<string,object>? pieceIndex;private long pieceStamp=-1,pieceLength=-1;
 private List<EquipmentRow> BaselineRows=>sourceRows??=edits.LoadBaseline();
 public bool HasUnsavedChanges=>sessionDirty;
 public bool IsSessionBusy=>Volatile.Read(ref sessionBusy)>0;
 private string SnapshotRows()=>JsonSerializer.Serialize(Rows.OrderBy(r=>r.RowId,StringComparer.Ordinal));
 private string SnapshotComments()=>JsonSerializer.Serialize(comments.OrderBy(p=>p.Key).ToDictionary(p=>p.Key,p=>p.Value));
 private void InvalidateSession(bool invalidatePlan=true){currentRevision=null;sorterData.Clear();if(invalidatePlan)cachedPlan=null;uiData=null;sessionDirty=SnapshotRows()!=savedRows||SnapshotComments()!=savedComments||SnapshotOwners()!=savedOwners;}
 private void InitializeSession(bool loadComments=true){if(loadComments){comments=edits.LoadComments();chrOwners=edits.LoadChrOwners();}savedRows=SnapshotRows();savedComments=SnapshotComments();savedOwners=SnapshotOwners();sessionHistory.Clear();historyCursor=0;sessionDirty=false;currentRevision=null;sorterData.Clear();uiData=null;}
 private static Dictionary<string,string> RowsJson(IEnumerable<EquipmentRow> rows)=>rows.ToDictionary(r=>r.RowId,r=>JsonSerializer.Serialize(r));
 private void AddHistory(Dictionary<string,string?> before,Dictionary<string,string?> after,Dictionary<string,EquipmentComment> notesBefore,string description,Dictionary<string,ChrOwnership>? ownersBefore=null)
 {
  if(historyCursor<sessionHistory.Count)sessionHistory.RemoveRange(historyCursor,sessionHistory.Count-historyCursor);
  sessionHistory.Add(new(before,after,notesBefore,new(comments),new(description,DateTime.UtcNow.ToString("O")),ownersBefore??new(chrOwners),new(chrOwners)));if(sessionHistory.Count>50)sessionHistory.RemoveAt(0);historyCursor=sessionHistory.Count;
 }
 private void CommitSession(string beforeJson,List<EquipmentRow> next,string operation)
 {
  var before=RowsJson(JsonSerializer.Deserialize<List<EquipmentRow>>(beforeJson)!);var after=RowsJson(next);var keys=before.Keys.Union(after.Keys).Where(k=>before.GetValueOrDefault(k)!=after.GetValueOrDefault(k)).ToArray();if(keys.Length==0)return;
  var label=operation switch{"reorderFamily"=>"Reordered family","insertRow"=>"Inserted row","movePiece"=>"Moved / swapped piece","moveVariant"=>"Added variant","renameSet"=>"Renamed family","renamePiece"=>"Regrouped piece",_=>operation};
  var prepared=EquipmentCatalogue.Compose(next,sourceCatalogue,GameRoot,Root,ThumbnailSummary());
  AddHistory(keys.ToDictionary(k=>k,k=>(string?)before.GetValueOrDefault(k)),keys.ToDictionary(k=>k,k=>(string?)after.GetValueOrDefault(k)),new(comments),label);
  Rows.Clear();Rows.AddRange(next);PublishCatalogue(prepared);InvalidateSession();Saved?.Invoke();
 }
 public async Task<EquipmentSessionResult> RunSessionCommandAsync(string? expectedRevision,Action command)
 {
  Interlocked.Increment(ref sessionBusy);
  try{return await Task.Run(()=>{lock(sessionGate){AssertRevision(expectedRevision);command();return new EquipmentSessionResult(Revision!=expectedRevision,Revision);}}).ConfigureAwait(false);}
  finally{Interlocked.Decrement(ref sessionBusy);}
 }
 public IReadOnlyList<EquipmentSessionHistory> SessionHistory(){lock(sessionGate)return sessionHistory.Take(historyCursor).Select(h=>h.Info).Reverse().ToArray();}
 private void ApplyPatch(Dictionary<string,string?> patch,Dictionary<string,EquipmentComment> notes,Dictionary<string,ChrOwnership> owners)
 {
  var rows=Rows.ToDictionary(r=>r.RowId);foreach(var pair in patch){if(pair.Value==null)rows.Remove(pair.Key);else rows[pair.Key]=JsonSerializer.Deserialize<EquipmentRow>(pair.Value)!;}
  var next=rows.Values.OrderBy(r=>r.RowId,StringComparer.Ordinal).ToList();var prepared=EquipmentCatalogue.Compose(next,sourceCatalogue,GameRoot,Root,ThumbnailSummary());
  Rows.Clear();Rows.AddRange(next);comments=new(notes);chrOwners=new(owners,StringComparer.OrdinalIgnoreCase);PublishCatalogue(prepared);InvalidateSession();
 }
 public void UndoSession(){lock(sessionGate){if(historyCursor==0)return;var entry=sessionHistory[historyCursor-1];ApplyPatch(entry.Before,entry.NotesBefore,entry.OwnersBefore);historyCursor--;uiData=null;Saved?.Invoke();}}
 public void RedoSession(){lock(sessionGate){if(historyCursor>=sessionHistory.Count)return;var entry=sessionHistory[historyCursor];ApplyPatch(entry.After,entry.NotesAfter,entry.OwnersAfter);historyCursor++;uiData=null;Saved?.Invoke();}}
 public void ResetSession(){lock(sessionGate){var next=JsonSerializer.Deserialize<List<EquipmentRow>>(savedRows)!;var prepared=EquipmentCatalogue.Compose(next,sourceCatalogue,GameRoot,Root,ThumbnailSummary());Rows.Clear();Rows.AddRange(next);comments=JsonSerializer.Deserialize<Dictionary<string,EquipmentComment>>(savedComments)!;chrOwners=JsonSerializer.Deserialize<Dictionary<string,ChrOwnership>>(savedOwners)!;sessionHistory.Clear();historyCursor=0;PublishCatalogue(prepared);InvalidateSession();Saved?.Invoke();}}
 public void SaveChanges(){lock(sessionGate){_ = ChrOwnershipPlans();var prepared=EquipmentCatalogue.Compose(Rows,sourceCatalogue,GameRoot,Root,ThumbnailSummary());try{edits.SaveEdited(Rows,true,comments:comments,owners:chrOwners);}catch{prepared.Dispose();throw;}PublishCatalogue(prepared);savedRows=SnapshotRows();savedComments=SnapshotComments();savedOwners=SnapshotOwners();sessionHistory.Clear();historyCursor=0;InvalidateSession(false);Saved?.Invoke();}}
 public void SetComment(string kind,string id,string note,string action)
 {
  lock(sessionGate){if(kind is not ("asset" or "family"))throw new ArgumentException("Choose an asset or family comment.");if(kind=="family"?!Rows.Any(r=>r.RowId==id):!AssetPlan().Any(p=>p.AssetId==id))throw new ArgumentException("That asset or family is no longer available.");
   var key=kind+":"+id;var value=new EquipmentComment(note.Trim(),action.Trim());if(ReadComment(kind,id)==value)return;var before=new Dictionary<string,EquipmentComment>(comments);if(value.Note.Length==0&&value.Action.Length==0)comments.Remove(key);else comments[key]=value;
   AddHistory(new(),new(),before,"Edited "+kind+" Note / Action");InvalidateSession(false);Saved?.Invoke();
  }
 }
 public EquipmentComment ReadComment(string kind,string id){lock(sessionGate)return comments.GetValueOrDefault(kind+":"+id)??new("","");}
 private void PublishCatalogue(JsonDocument next){if(!ReferenceEquals(Catalogue,sourceCatalogue))Catalogue.Dispose();Catalogue=next;cachedPlan=null;uiData=null;sorterData.Clear();}
 public JsonDocument CatalogueSnapshot(){lock(sessionGate)return JsonDocument.Parse(Catalogue.RootElement.GetRawText());}
 private JsonObject ThumbnailSummary()
 {
  var file=new FileInfo(Path.Combine(Root,"thumbnail-manifest.json"));var stamp=file.Exists?file.LastWriteTimeUtc.Ticks:0;var length=file.Exists?file.Length:0;if(thumbSummary!=null&&stamp==thumbStamp&&length==thumbLength)return thumbSummary;
  var summary=new JsonObject();try{if(file.Exists){using var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);using var doc=JsonDocument.Parse(stream);foreach(var entry in doc.RootElement.EnumerateObject()){var item=new JsonObject();foreach(var key in new[]{"parts","identity","image","status","warnings"})if(entry.Value.TryGetProperty(key,out var value))item[key]=JsonNode.Parse(value.GetRawText());summary[entry.Name]=item;}}}catch(JsonException){summary=new JsonObject();}
  thumbStamp=stamp;thumbLength=length;return thumbSummary=summary;
 }
 private Dictionary<string,object> PieceIndex()
 {
  var file=new FileInfo(Path.Combine(Root,"images","pieces","thumbnail-manifest.json"));var stamp=file.Exists?file.LastWriteTimeUtc.Ticks:0;var length=file.Exists?file.Length:0;
  if(pieceIndex==null||stamp!=pieceStamp||length!=pieceLength){pieceIndex=PiecePreviewCache.Index(Root);pieceStamp=stamp;pieceLength=length;uiData=null;sorterData.Clear();}return pieceIndex;
 }
 public byte[] SorterUiData(string race)
 {
  lock(sessionGate){var images=PieceIndex();if(sorterData.TryGetValue(race,out var cached))return cached;
   if(!Catalogue.RootElement.GetProperty("races").EnumerateArray().Any(r=>r.GetProperty("code").GetString()==race))throw new ArgumentException("Unknown race.");
   var ids=new HashSet<string>();var families=Catalogue.RootElement.GetProperty("families").EnumerateArray().Select(f=>new{id=f.GetProperty("id").GetString(),name=f.GetProperty("name").GetString(),entries=f.GetProperty("entries").EnumerateArray().Select(e=>{
    var cells=e.GetProperty("cells");var visible=cells.EnumerateObject().Where(c=>c.Name.StartsWith(race+"_",StringComparison.Ordinal)).ToDictionary(c=>c.Name,c=>new{parts=c.Value.GetProperty("parts").EnumerateArray().Select(p=>{var path=p.GetProperty("cdf").GetString()!;ids.Add(EquipmentAssetPlanning.GenderId(path,c.Name[^1..]));return new{part=p.GetProperty("part").GetString(),cdf=path};}).ToArray()});
    var availability=cells.EnumerateObject().Where(c=>race=="da"?c.Name.StartsWith("da_",StringComparison.Ordinal):!c.Name.StartsWith("da_",StringComparison.Ordinal)).ToDictionary(c=>c.Name,c=>new{parts=c.Value.GetProperty("parts").EnumerateArray().Select(p=>{var path=p.GetProperty("cdf").GetString()!;ids.Add(EquipmentAssetPlanning.GenderId(path,c.Name[^1..]));return new{part=p.GetProperty("part").GetString(),cdf=path};}).ToArray()});
    return new{id=e.GetProperty("id").GetString(),name=e.GetProperty("name").GetString(),rowId=e.GetProperty("rowId").GetString(),empty=!cells.EnumerateObject().Any(c=>c.Value.GetProperty("parts").GetArrayLength()>0),cells=visible,availability};
   }).ToArray()}).ToArray();
   return sorterData[race]=JsonSerializer.SerializeToUtf8Bytes(new{revision=Revision,catalogue=new{races=Catalogue.RootElement.GetProperty("races"),families},chrOwners=ChrOwnershipPlans(),assetNames=AssetItemNames,names=Rows.ToDictionary(r=>r.Family,r=>ItemNames.TryGetValue(r.RowId,out var names)?names:new[]{r.SetName}),assetPlan=AssetPlan().Where(p=>ids.Contains(p.AssetId)).Select(p=>new{p.AssetId,p.SourceToken,p.RowId,p.Family,p.Gender,p.PlannedName}),pieceImages=images.Where(p=>p.Key.StartsWith(race+"_",StringComparison.Ordinal)).ToDictionary(p=>p.Key,p=>p.Value),comments,session=new{dirty=sessionDirty,canUndo=historyCursor>0,canRedo=historyCursor<sessionHistory.Count,historyCount=historyCursor}});
  }
 }
 public byte[] UiData()
 {
  lock(sessionGate){var images=PieceIndex();return uiData??=JsonSerializer.SerializeToUtf8Bytes(new{revision=Revision,assetPlan=AssetPlan(),pieceImages=images,catalogue=Catalogue.RootElement,rows=Rows,chrOwners=ChrOwnershipPlans(),assetNames=AssetItemNames,names=Rows.ToDictionary(r=>r.Family,r=>ItemNames.TryGetValue(r.RowId,out var names)?names:new[]{r.SetName}),comments,session=new{dirty=sessionDirty,canUndo=historyCursor>0,canRedo=historyCursor<sessionHistory.Count,historyCount=historyCursor}});}
 }
 public void SaveSheetRows(List<EquipmentRow> rows,string? expectedRevision)
 {
  lock(sessionGate){AssertRevision(expectedRevision);if(sessionDirty)throw new InvalidOperationException("Save or reset the sorter session before saving sheet edits.");var prior=Rows.ToList();foreach(var row in rows)row.SourceParts=prior.FirstOrDefault(p=>p.RowId==row.RowId)?.SourceParts??"{}";Rows.Clear();Rows.AddRange(rows);try{Save();}catch{Rows.Clear();Rows.AddRange(prior);throw;}}
 }
 public void DisposeCatalogue(){lock(sessionGate){Catalogue.Dispose();sourceCatalogue.Dispose();}}
}
