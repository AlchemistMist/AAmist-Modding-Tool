// Author: AAmistAI
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace MistCore.Review;
public sealed record ReviewSubject(string Id,string Module,string Path,string Family,string Slot,string Map)
{
 public static ReviewSubject Create(string module,string path,string family,string slot,string map)=>new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(module+"|"+path.Replace('\\','/').ToLowerInvariant()))).ToLowerInvariant(),module,path,family,slot,map);
}
public sealed record ReviewIssue(string Id,int Number,int Color,string Comment,int Count);
public sealed partial class ReviewStore
{
 private readonly string database,module,csvName;public string ExportDirectory{get;}
 private static readonly object Gate=new();
 public ReviewStore(string database,string module,string exportDirectory,string csvName="review.csv")
 {
  if(csvName!=Path.GetFileName(csvName))throw new ArgumentException("Expected a CSV filename.");this.csvName=csvName;this.database=database;this.module=module;ExportDirectory=exportDirectory;Directory.CreateDirectory(exportDirectory);
  using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="""
   CREATE TABLE IF NOT EXISTS review_issues(id TEXT PRIMARY KEY,module TEXT NOT NULL,number INTEGER NOT NULL,color INTEGER NOT NULL,comment TEXT NOT NULL,UNIQUE(module,number));
   CREATE TABLE IF NOT EXISTS review_subjects(id TEXT PRIMARY KEY,module TEXT NOT NULL,path TEXT NOT NULL,family TEXT NOT NULL,slot TEXT NOT NULL,map TEXT NOT NULL,comment TEXT NOT NULL DEFAULT '',updated_utc TEXT NOT NULL);
   CREATE TABLE IF NOT EXISTS review_flags(subject_id TEXT NOT NULL,issue_id TEXT NOT NULL,PRIMARY KEY(subject_id,issue_id));
   """;cmd.ExecuteNonQuery();InitializeWorkflow(c);Export();
 }
 private SqliteConnection Open(){var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database,DefaultTimeout=30}.ToString());c.Open();return c;}
 public IReadOnlyList<ReviewIssue> Issues()
 {
  using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT i.id,i.number,i.color,i.comment,count(f.subject_id) FROM review_issues i LEFT JOIN review_flags f ON f.issue_id=i.id WHERE i.module=$m GROUP BY i.id ORDER BY i.number";cmd.Parameters.AddWithValue("$m",module);using var r=cmd.ExecuteReader();var rows=new List<ReviewIssue>();while(r.Read())rows.Add(new(r.GetString(0),r.GetInt32(1),r.GetInt32(2),r.GetString(3),r.GetInt32(4)));return rows;
 }
 public void AddIssue(string comment)
 {
  if(string.IsNullOrWhiteSpace(comment))throw new ArgumentException("Enter an issue description.");
  lock(Gate){using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="INSERT INTO review_issues SELECT $id,$m,COALESCE(MAX(number),0)+1,COALESCE(MAX(number),0)%8,$text FROM review_issues WHERE module=$m";cmd.Parameters.AddWithValue("$id",Guid.NewGuid().ToString("N"));cmd.Parameters.AddWithValue("$m",module);cmd.Parameters.AddWithValue("$text",comment.Trim());cmd.ExecuteNonQuery();Export();}
 }
 public (string Comment,HashSet<string> Flags) Read(string subject)
 {
  using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT comment FROM review_subjects WHERE id=$id AND module=$m";cmd.Parameters.AddWithValue("$id",subject);cmd.Parameters.AddWithValue("$m",module);var comment=cmd.ExecuteScalar() as string??"";cmd.CommandText="SELECT f.issue_id FROM review_flags f JOIN review_subjects s ON s.id=f.subject_id WHERE s.id=$id AND s.module=$m";using var r=cmd.ExecuteReader();var flags=new HashSet<string>();while(r.Read())flags.Add(r.GetString(0));return(comment,flags);
 }
 public void Save(ReviewSubject subject,string comment,IEnumerable<string> flags)
 {
  if(subject.Module!=module)throw new ArgumentException("Wrong review module.");
  var flagSet=flags.ToArray();
  lock(Gate){using var c=Open();using var tx=c.BeginTransaction();using var cmd=c.CreateCommand();cmd.Transaction=tx;
   cmd.CommandText="INSERT INTO review_subjects VALUES($id,$m,$path,$family,$slot,$map,$comment,$time) ON CONFLICT(id) DO UPDATE SET family=$family,slot=$slot,map=$map,comment=$comment,updated_utc=$time";
   foreach(var p in new Dictionary<string,object>{{"$id",subject.Id},{"$m",module},{"$path",subject.Path},{"$family",subject.Family},{"$slot",subject.Slot},{"$map",subject.Map},{"$comment",comment},{"$time",DateTime.UtcNow.ToString("O")}})cmd.Parameters.AddWithValue(p.Key,p.Value);cmd.ExecuteNonQuery();RecordFlags(c,tx,subject,flagSet);cmd.Parameters.Clear();cmd.CommandText="DELETE FROM review_flags WHERE subject_id=$id";cmd.Parameters.AddWithValue("$id",subject.Id);cmd.ExecuteNonQuery();
   foreach(var flag in flagSet.Distinct()){cmd.CommandText="INSERT INTO review_flags SELECT $id,id FROM review_issues WHERE id=$issue AND module=$m";cmd.Parameters.Clear();cmd.Parameters.AddWithValue("$id",subject.Id);cmd.Parameters.AddWithValue("$issue",flag);cmd.Parameters.AddWithValue("$m",module);if(cmd.ExecuteNonQuery()!=1)throw new ArgumentException("Unknown issue.");}RecordComment(c,tx,subject,comment);tx.Commit();Export();}
 }
 public void Export()
 {
  lock(Gate){using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT s.module,s.id,s.path,s.family,s.slot,s.map,s.comment,i.number,i.id,i.color,i.comment,s.updated_utc FROM review_subjects s LEFT JOIN review_flags f ON f.subject_id=s.id LEFT JOIN review_issues i ON i.id=f.issue_id WHERE s.module=$m ORDER BY s.path,i.number";cmd.Parameters.AddWithValue("$m",module);using var r=cmd.ExecuteReader();var csv=new StringBuilder("module,subject_id,path,family,slot,map,comment,issue_number,issue_id,color_index,issue_comment,updated_utc,annotation_svg,annotation_json\r\n");while(r.Read()){
    var values=Enumerable.Range(0,12).Select(i=>r.IsDBNull(i)?"":Convert.ToString(r.GetValue(i))??"").ToList();
    foreach(var ext in new[]{"svg","json"}){var relative="annotations/"+r.GetString(1)+"."+ext;values.Add(File.Exists(Path.Combine(ExportDirectory,relative))?relative:"");}
    csv.AppendLine(string.Join(',',values.Select(v=>"\""+v.Replace("\"","\"\"")+"\"")));
   }
   ExportWorkflow(c);Atomic(csvName,csv.ToString());Atomic("issues.json",JsonSerializer.Serialize(Issues(),new JsonSerializerOptions{WriteIndented=true}));
  }
 }
 private void Atomic(string name,string data){var path=System.IO.Path.Combine(ExportDirectory,name);var temp=path+".tmp";File.WriteAllText(temp,data,new UTF8Encoding(true));File.Move(temp,path,true);}
}
