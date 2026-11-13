// Author: AAmistAI
using MistCore.Review;
namespace MistTests;
public sealed class ReviewStoreTests
{
 [Fact] public void SharedIssueCountsAndCsvFollowStableTextureIdentity()
 {
  var root=Path.Combine(Path.GetTempPath(),"mist-review-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  try{
   var store=new ReviewStore(Path.Combine(root,"app.db"),"textures",root);store.AddIssue("Seam, visible\non gloves");var issue=Assert.Single(store.Issues());
   var a=ReviewSubject.Create("textures","objects/a.dds","old01","gv","Diffuse");var b=ReviewSubject.Create("textures","objects/b.dds","other02","gv","Normal");
   store.Save(a,"Fix \"edge\"",[issue.Id]);store.Save(b,"",[issue.Id]);Assert.Equal(2,Assert.Single(store.Issues()).Count);
   var renamed=ReviewSubject.Create("textures","OBJECTS/A.DDS","new03","gv","Diffuse");Assert.Equal(a.Id,renamed.Id);store.Save(renamed,"Updated",[issue.Id]);Assert.Equal(2,Assert.Single(store.Issues()).Count);
   Assert.Throws<ArgumentException>(()=>store.Save(a,"Invalid",["missing"]));Assert.Equal("Updated",store.Read(a.Id).Comment);
   store.Save(b,"",[]);Assert.Equal(1,Assert.Single(store.Issues()).Count);
   var csv=File.ReadAllText(Path.Combine(root,"review.csv"));Assert.Contains("subject_id",csv);Assert.Contains("\"new03\"",csv);Assert.Contains("\"Seam, visible\non gloves\"",csv);
   var reloaded=new ReviewStore(Path.Combine(root,"app.db"),"textures",root);Assert.Equal("Updated",reloaded.Read(a.Id).Comment);Assert.Contains(issue.Id,reloaded.Read(a.Id).Flags);
  }finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
 }
}
