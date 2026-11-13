// Author: AAmistAI
using Microsoft.Data.Sqlite;
using System.Text.Json;
namespace MistCore.Review;
public sealed record ReviewEvent(string Kind,string Text,DateTime Utc);
public sealed record TextureWorkflow(string State,string Revision,IReadOnlyList<ReviewEvent> History);
public sealed partial class ReviewStore
{
 private void InitializeWorkflow(SqliteConnection c)
 {
  using var cmd=c.CreateCommand();cmd.CommandText="""
   CREATE TABLE IF NOT EXISTS review_history(sequence INTEGER PRIMARY KEY AUTOINCREMENT,subject_id TEXT NOT NULL,kind TEXT NOT NULL,text TEXT NOT NULL,utc TEXT NOT NULL);
   CREATE TABLE IF NOT EXISTS review_workflow(subject_id TEXT PRIMARY KEY,state TEXT NOT NULL,revision TEXT NOT NULL);
   INSERT INTO review_history(subject_id,kind,text,utc) SELECT s.id,'comment',s.comment,s.updated_utc FROM review_subjects s WHERE s.comment<>'' AND NOT EXISTS(SELECT 1 FROM review_history h WHERE h.subject_id=s.id);
   """;cmd.ExecuteNonQuery();
 }
 private static void AddEvent(SqliteConnection c,SqliteTransaction tx,string id,string kind,string text)
 {
  using var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.CommandText="INSERT INTO review_history(subject_id,kind,text,utc) VALUES($id,$kind,$text,$utc)";
  cmd.Parameters.AddWithValue("$id",id);cmd.Parameters.AddWithValue("$kind",kind);cmd.Parameters.AddWithValue("$text",text);cmd.Parameters.AddWithValue("$utc",DateTime.UtcNow.ToString("O"));cmd.ExecuteNonQuery();
 }
 private static void RecordFlags(SqliteConnection c,SqliteTransaction tx,ReviewSubject subject,IEnumerable<string> flags)
 {
  using var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.CommandText="SELECT issue_id FROM review_flags WHERE subject_id=$id";cmd.Parameters.AddWithValue("$id",subject.Id);var before=new HashSet<string>();using(var r=cmd.ExecuteReader())while(r.Read())before.Add(r.GetString(0));var after=flags.ToHashSet();if(before.SetEquals(after))return;
  var descriptions=new List<string>();foreach(var flag in after){cmd.CommandText="SELECT number || ': ' || comment FROM review_issues WHERE id=$issue";cmd.Parameters.Clear();cmd.Parameters.AddWithValue("$issue",flag);descriptions.Add(cmd.ExecuteScalar() as string??flag);}
  AddEvent(c,tx,subject.Id,"issues",descriptions.Count==0?"Issue flags cleared":string.Join("\n",descriptions));
  if(after.Count>0){cmd.CommandText="UPDATE review_workflow SET state='changes_requested' WHERE subject_id=$id AND state='approved_archive_requested'";cmd.Parameters.Clear();cmd.Parameters.AddWithValue("$id",subject.Id);cmd.ExecuteNonQuery();}
 }
 private static void RecordComment(SqliteConnection c,SqliteTransaction tx,ReviewSubject subject,string comment)
 {
  if(string.IsNullOrWhiteSpace(comment))return;
  using var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.CommandText="SELECT text FROM review_history WHERE subject_id=$id AND kind='comment' ORDER BY sequence DESC LIMIT 1";cmd.Parameters.AddWithValue("$id",subject.Id);
  if(cmd.ExecuteScalar() as string==comment)return;
  AddEvent(c,tx,subject.Id,"comment",comment);
  cmd.CommandText="UPDATE review_workflow SET state='changes_requested' WHERE subject_id=$id";cmd.ExecuteNonQuery();
 }
 public TextureWorkflow Workflow(string id)
 {
  using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT state,revision FROM review_workflow WHERE subject_id=$id";cmd.Parameters.AddWithValue("$id",id);
  string state="",revision="";using(var r=cmd.ExecuteReader())if(r.Read()){state=r.GetString(0);revision=r.GetString(1);}
  cmd.CommandText="SELECT kind,text,utc FROM review_history WHERE subject_id=$id ORDER BY sequence";var history=new List<ReviewEvent>();using(var r=cmd.ExecuteReader())while(r.Read())history.Add(new(r.GetString(0),r.GetString(1),DateTime.Parse(r.GetString(2),null,System.Globalization.DateTimeStyles.RoundtripKind)));
  return new(state,revision,history);
 }
 public bool DiscoverUpdate(ReviewSubject subject,string revision,DateTime modifiedUtc)
 {
  if(subject.Module!=module)throw new ArgumentException("Wrong review module.");
  lock(Gate){var workflow=Workflow(subject.Id);var latest=workflow.History.LastOrDefault(h=>h.Kind=="comment");
   if(workflow.Revision==revision||latest!=null&&modifiedUtc<=latest.Utc)return false;
   var existing=Read(subject.Id);Save(subject,existing.Comment,existing.Flags);
   using var c=Open();using var tx=c.BeginTransaction();using var cmd=c.CreateCommand();cmd.Transaction=tx;
   cmd.CommandText="INSERT INTO review_workflow VALUES($id,'pending_review',$revision) ON CONFLICT(subject_id) DO UPDATE SET state='pending_review',revision=$revision";cmd.Parameters.AddWithValue("$id",subject.Id);cmd.Parameters.AddWithValue("$revision",revision);cmd.ExecuteNonQuery();AddEvent(c,tx,subject.Id,"update","Agent files ready for review: "+revision);tx.Commit();Export();return true;
  }
 }
 public void SetReviewDecision(ReviewSubject subject,bool approved)
 {
  if(subject.Module!=module)throw new ArgumentException("Wrong review module.");
  lock(Gate){var workflow=Workflow(subject.Id);if(workflow.Revision.Length==0||workflow.State is not ("pending_review" or "changes_requested"))throw new InvalidOperationException("There is no pending update to review.");
   using var c=Open();using var tx=c.BeginTransaction();using var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.CommandText="UPDATE review_workflow SET state=$state WHERE subject_id=$id";cmd.Parameters.AddWithValue("$id",subject.Id);cmd.Parameters.AddWithValue("$state",approved?"approved_archive_requested":"changes_requested");cmd.ExecuteNonQuery();
   AddEvent(c,tx,subject.Id,approved?"approved":"changes_requested",approved?"Approved. Agent: archive the working folder and put the texture in the completed directory.":"Changes requested. See owner comments and issue flags.");
   if(approved){cmd.CommandText="SELECT i.number || ': ' || i.comment FROM review_flags f JOIN review_issues i ON i.id=f.issue_id WHERE f.subject_id=$id";cmd.Parameters.Clear();cmd.Parameters.AddWithValue("$id",subject.Id);var resolved=new List<string>();using(var r=cmd.ExecuteReader())while(r.Read())resolved.Add(r.GetString(0));if(resolved.Count>0)AddEvent(c,tx,subject.Id,"resolved_issues",string.Join("\n",resolved));cmd.CommandText="DELETE FROM review_flags WHERE subject_id=$id";cmd.ExecuteNonQuery();}tx.Commit();Export();
  }
 }
 public HashSet<string> PendingSubjects()=>SubjectsMatching("EXISTS(SELECT 1 FROM review_workflow w WHERE w.subject_id=s.id AND w.state='pending_review')");
 public HashSet<string> FlaggedSubjects()=>SubjectsMatching("(s.comment<>'' OR EXISTS(SELECT 1 FROM review_flags f WHERE f.subject_id=s.id)) AND NOT EXISTS(SELECT 1 FROM review_workflow w WHERE w.subject_id=s.id AND w.state='approved_archive_requested')");
 private HashSet<string> SubjectsMatching(string condition)
 {
  using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT s.id FROM review_subjects s WHERE s.module=$m AND "+condition;cmd.Parameters.AddWithValue("$m",module);using var r=cmd.ExecuteReader();var ids=new HashSet<string>();while(r.Read())ids.Add(r.GetString(0));return ids;
 }
 private void ExportWorkflow(SqliteConnection c)
 {
  using var cmd=c.CreateCommand();cmd.CommandText="SELECT id,path FROM review_subjects WHERE module=$m";cmd.Parameters.AddWithValue("$m",module);
  var subjects=new List<(string Id,string Path)>();using(var r=cmd.ExecuteReader())while(r.Read())subjects.Add((r.GetString(0),r.GetString(1)));
  Atomic(System.IO.Path.GetFileNameWithoutExtension(csvName)+"-workflow.json",JsonSerializer.Serialize(subjects.Select(s=>new{s.Id,s.Path,Workflow=Workflow(s.Id)}),new JsonSerializerOptions{WriteIndented=true}));
 }
}
