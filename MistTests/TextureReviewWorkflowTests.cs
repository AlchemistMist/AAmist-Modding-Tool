// Author: AAmistAI
using MistCore.Review;
namespace MistTests;
public sealed class TextureReviewWorkflowTests
{
 [Fact] public void ReviewBadgesDoNotChangeTextureSelectionIdentity()
 {
  var type=typeof(MistApp.Equipment.TextureReviewWindow).GetNestedType("TextureRow",System.Reflection.BindingFlags.NonPublic)!;
  var row=Activator.CreateInstance(type,System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance,null,["family","ar","Diffuse","objects/a.dds",false,Array.Empty<string>(),"cloth",false],null)!;
  var selected=new HashSet<object>{row};var hash=row.GetHashCode();
  type.GetProperty("HasIssue")!.SetValue(row,true);type.GetProperty("Pending")!.SetValue(row,true);
  Assert.Equal(hash,row.GetHashCode());Assert.Contains(row,selected);
 }
 [Fact] public void HistorySurvivesApprovalAndOnlyNewerRevisionsReturnToReview()
 {
  var root=Path.Combine(Path.GetTempPath(),"mist-workflow-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  try{
   var store=new ReviewStore(Path.Combine(root,"app.db"),"textures",root);var subject=ReviewSubject.Create("textures","objects/a.dds","family","ar","Diffuse");store.AddIssue("Fix seam");var issue=Assert.Single(store.Issues());
   store.Save(subject,"First owner comment",[issue.Id]);var first=Assert.Single(store.Workflow(subject.Id).History,h=>h.Kind=="comment");Assert.Contains(subject.Id,store.FlaggedSubjects());
   Assert.False(store.DiscoverUpdate(subject,"old",first.Utc.AddSeconds(-1)));Assert.True(store.DiscoverUpdate(subject,"v1",first.Utc.AddSeconds(1)));Assert.Contains(subject.Id,store.PendingSubjects());
   store.SetReviewDecision(subject,true);Assert.Equal("approved_archive_requested",store.Workflow(subject.Id).State);Assert.Empty(store.Read(subject.Id).Flags);Assert.DoesNotContain(subject.Id,store.FlaggedSubjects());Assert.False(store.DiscoverUpdate(subject,"v1",DateTime.UtcNow.AddMinutes(1)));
   store.Save(subject,"The belt still needs work",[issue.Id]);Assert.Equal(2,store.Workflow(subject.Id).History.Count(h=>h.Kind=="comment"));Assert.Contains(subject.Id,store.FlaggedSubjects());Assert.Equal("changes_requested",store.Workflow(subject.Id).State);
   Assert.True(store.DiscoverUpdate(subject,"v2",DateTime.UtcNow.AddMinutes(2)));store.SetReviewDecision(subject,false);Assert.False(store.DiscoverUpdate(subject,"v2",DateTime.UtcNow.AddMinutes(3)));
   var reopened=new ReviewStore(Path.Combine(root,"app.db"),"textures",root);Assert.Contains(reopened.Workflow(subject.Id).History,h=>h.Kind=="approved");Assert.Contains("First owner comment",File.ReadAllText(Path.Combine(root,"review-workflow.json")));
  }finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
 }
 [Fact] public void GalleryUsesRelativePathsAndRecognizesModelSuffixesWithoutCollisions()
 {
  var root=Path.Combine(Path.GetTempPath(),"mist-gallery-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(root,"objects","a"));Directory.CreateDirectory(Path.Combine(root,"objects","b"));
  try{
   var file=Path.Combine(root,"objects","a","cloth.png");File.WriteAllText(file,"texture");File.WriteAllText(Path.Combine(root,"objects","a","cloth_model.png"),"model");File.WriteAllText(Path.Combine(root,"objects","a","cloth_model_angle.png"),"angle");File.WriteAllText(Path.Combine(root,"objects","b","cloth.png"),"unrelated");
   var scan=TextureReviewGallery.Scan(root,["objects/a/cloth.dds","objects/c/cloth.dds"]);var update=Assert.Single(scan).Value;Assert.Equal(file,update.Texture);Assert.NotNull(update.Model);Assert.NotNull(update.ModelAngle);
   File.AppendAllText(file,"changed");Assert.NotEqual(update.Revision,TextureReviewGallery.Revision(update));Assert.Empty(TextureReviewGallery.Scan(Path.Combine(root,"missing"),["objects/a/cloth.dds"]));
  }finally{Directory.Delete(root,true);}
 }
}
