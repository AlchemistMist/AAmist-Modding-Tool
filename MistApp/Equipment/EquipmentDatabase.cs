// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MistApp.Equipment;

public sealed class EquipmentDatabase
{
    private readonly string path;
    public EquipmentDatabase(string path)
    {
        this.path = path;
        using var db = Open();
        using(var history=db.CreateCommand())
        {
            history.CommandText="CREATE TABLE IF NOT EXISTS equipment_changes (sequence INTEGER PRIMARY KEY AUTOINCREMENT,batch_id TEXT NOT NULL,entity_id TEXT NOT NULL,entity_kind TEXT NOT NULL,operation TEXT NOT NULL,before_json TEXT NOT NULL,after_json TEXT NOT NULL,created_utc TEXT NOT NULL)";history.ExecuteNonQuery();
            history.CommandText="CREATE TABLE IF NOT EXISTS equipment_chr_owners(chr_path TEXT PRIMARY KEY,owner_json TEXT NOT NULL)";history.ExecuteNonQuery();
            history.CommandText="CREATE TABLE IF NOT EXISTS equipment_annotations(subject_key TEXT PRIMARY KEY,note TEXT NOT NULL,action TEXT NOT NULL)";history.ExecuteNonQuery();
        }
    }
    public List<EquipmentChange> Changes(long before=long.MaxValue)
    {
        using var db=Open();using var cmd=db.CreateCommand();cmd.CommandText="SELECT sequence,batch_id,entity_id,entity_kind,operation,before_json,after_json,created_utc FROM equipment_changes WHERE sequence<$before ORDER BY sequence DESC LIMIT 500";cmd.Parameters.AddWithValue("$before",before);
        using var reader=cmd.ExecuteReader();var result=new List<EquipmentChange>();while(reader.Read())result.Add(new(reader.GetInt64(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetString(5),reader.GetString(6),reader.GetString(7)));return result;
    }
    public Dictionary<string,EquipmentComment> LoadComments()
    {
        using var db=Open();using var cmd=db.CreateCommand();cmd.CommandText="SELECT subject_key,note,action FROM equipment_annotations";using var r=cmd.ExecuteReader();var result=new Dictionary<string,EquipmentComment>();while(r.Read())result[r.GetString(0)]=new(r.GetString(1),r.GetString(2));return result;
    }
    private SqliteConnection Open()
    {
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
        db.Open(); return db;
    }
    public static void RemoveRetiredSorterTables(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false
        }.ConnectionString);
        db.Open();
        using var transaction = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            DROP TABLE IF EXISTS equipment_edited;
            DROP TABLE IF EXISTS equipment_baseline;
            """;
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }

    // The sorter no longer has persistent rows. Never acknowledge a save.
    public void SaveEdited() =>
        throw new NotSupportedException(UiText.Get("Equipment.Sorter.RetiredError"));
}
