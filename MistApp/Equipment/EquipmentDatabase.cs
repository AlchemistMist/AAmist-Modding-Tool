// Author: AAmistAI
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MistApp.Equipment;

public sealed class EquipmentDatabase
{
    private readonly string path;
    private string baseline = "";
    private string? ownersBaseline;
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
        foreach (var table in new[] { "equipment_baseline", "equipment_edited" })
        {
            using var command = db.CreateCommand();
            command.CommandText = $"""
                CREATE TABLE IF NOT EXISTS {table} (
                  row_id TEXT PRIMARY KEY, family TEXT NOT NULL COLLATE NOCASE UNIQUE,
                  set_name TEXT NOT NULL, ilvl TEXT NOT NULL, head TEXT NOT NULL,
                  chest TEXT NOT NULL, gloves TEXT NOT NULL, legs TEXT NOT NULL, feet TEXT NOT NULL,
                  comment TEXT NOT NULL, agent_comment TEXT NOT NULL, action TEXT NOT NULL,
                  source_parts TEXT NOT NULL);
                """;
            command.ExecuteNonQuery();
        }
    }
    public List<EquipmentRow> LoadBaseline(){using var db=Open();return Read(db,"equipment_baseline");}
    public List<EquipmentChange> Changes(long before=long.MaxValue)
    {
        using var db=Open();using var cmd=db.CreateCommand();cmd.CommandText="SELECT sequence,batch_id,entity_id,entity_kind,operation,before_json,after_json,created_utc FROM equipment_changes WHERE sequence<$before ORDER BY sequence DESC LIMIT 500";cmd.Parameters.AddWithValue("$before",before);
        using var reader=cmd.ExecuteReader();var result=new List<EquipmentChange>();while(reader.Read())result.Add(new(reader.GetInt64(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetString(5),reader.GetString(6),reader.GetString(7)));return result;
    }
    public Dictionary<string,EquipmentComment> LoadComments()
    {
        using var db=Open();using var cmd=db.CreateCommand();cmd.CommandText="SELECT subject_key,note,action FROM equipment_annotations";using var r=cmd.ExecuteReader();var result=new Dictionary<string,EquipmentComment>();while(r.Read())result[r.GetString(0)]=new(r.GetString(1),r.GetString(2));return result;
    }
    private static string OwnersSnapshot(IReadOnlyDictionary<string,ChrOwnership> owners)=>JsonSerializer.Serialize(owners.OrderBy(p=>p.Key,StringComparer.Ordinal).ToDictionary(p=>p.Key,p=>p.Value));
    public Dictionary<string,ChrOwnership> LoadChrOwners()
    {
        using var db=Open();var owners=ReadChrOwners(db);ownersBaseline=OwnersSnapshot(owners);return owners;
    }
    private static Dictionary<string,ChrOwnership> ReadChrOwners(SqliteConnection db,SqliteTransaction? transaction=null)
    {
        using var cmd=db.CreateCommand();cmd.Transaction=transaction;cmd.CommandText="SELECT chr_path,owner_json FROM equipment_chr_owners";
        using var reader=cmd.ExecuteReader();var owners=new Dictionary<string,ChrOwnership>(StringComparer.OrdinalIgnoreCase);
        while(reader.Read())owners[reader.GetString(0)]=JsonSerializer.Deserialize<ChrOwnership>(reader.GetString(1))!;
        return owners;
    }
    private SqliteConnection Open()
    {
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
        db.Open(); return db;
    }
    private static List<EquipmentRow> Read(SqliteConnection db, string table, SqliteTransaction? tx = null)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = $"SELECT row_id,family,set_name,ilvl,head,chest,gloves,legs,feet,comment,agent_comment,action,source_parts FROM {table} ORDER BY row_id";
        using var reader = cmd.ExecuteReader(); var rows = new List<EquipmentRow>();
        while (reader.Read()) rows.Add(new EquipmentRow { RowId=reader.GetString(0), Family=reader.GetString(1), SetName=reader.GetString(2), Ilvl=reader.GetString(3), Head=reader.GetString(4), Chest=reader.GetString(5), Gloves=reader.GetString(6), Legs=reader.GetString(7), Feet=reader.GetString(8), Comment=reader.GetString(9), AgentComment=reader.GetString(10), Action=reader.GetString(11), SourceParts=reader.GetString(12) });
        return rows;
    }
    private static void Insert(SqliteConnection db, SqliteTransaction tx, string table, EquipmentRow row)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = $"INSERT INTO {table} VALUES ($id,$family,$set,$level,$head,$chest,$gloves,$legs,$feet,$comment,$agent,$action,$parts)";
        var values = new[] { row.RowId,row.Family,row.SetName,row.Ilvl,row.Head,row.Chest,row.Gloves,row.Legs,row.Feet,row.Comment,row.AgentComment,row.Action,row.SourceParts };
        var names = new[] { "$id","$family","$set","$level","$head","$chest","$gloves","$legs","$feet","$comment","$agent","$action","$parts" };
        for (int i=0;i<names.Length;i++) cmd.Parameters.AddWithValue(names[i], values[i]);
        cmd.ExecuteNonQuery();
    }
    public void RefreshBaseline(List<EquipmentRow> generated)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        var prior = Read(db,"equipment_baseline",tx).Select(r=>r.RowId).ToHashSet();
        var edited = Read(db,"equipment_edited",tx); var ids=edited.Select(r=>r.RowId).ToHashSet();
        using var clear = db.CreateCommand(); clear.Transaction=tx; clear.CommandText="DELETE FROM equipment_baseline"; clear.ExecuteNonQuery();
        foreach(var row in generated)
        {
            Insert(db,tx,"equipment_baseline",row);
            if(!prior.Contains(row.RowId) && !ids.Contains(row.RowId) && !edited.Any(e=>e.Family.Equals(row.Family,StringComparison.OrdinalIgnoreCase)))
                Insert(db,tx,"equipment_edited",row);
        }
        tx.Commit();
    }
    public List<EquipmentRow> LoadEdited()
    {
        using var db=Open();var rows=Read(db,"equipment_edited");baseline=JsonSerializer.Serialize(rows);return rows;
    }
    public void SaveEdited(List<EquipmentRow> rows,bool trustedSourceParts=false,bool recordHistory=false,IReadOnlyDictionary<string,EquipmentComment>? comments=null,IReadOnlyDictionary<string,ChrOwnership>? owners=null)
    {
        using var db=Open();using var tx=db.BeginTransaction();
        if(JsonSerializer.Serialize(Read(db,"equipment_edited",tx))!=baseline)
            throw new InvalidOperationException("Equipment edits changed in another window. Reopen the module before saving.");
        if(owners!=null&&ownersBaseline!=null&&OwnersSnapshot(ReadChrOwners(db,tx))!=ownersBaseline)
            throw new InvalidOperationException("CHR ownership changed in another manager. Reopen the module before saving.");
        var known=Read(db,"equipment_edited",tx).ToDictionary(r=>r.RowId);
        foreach(var row in rows)
        {
            if(string.IsNullOrEmpty(row.RowId))row.RowId=Guid.NewGuid().ToString("N");
            // Source links are internal and cannot be replaced by a web message.
            if(!trustedSourceParts)row.SourceParts=known.TryGetValue(row.RowId,out var original)?original.SourceParts:"{}";
        }
        var source=Read(db,"equipment_baseline",tx);EquipmentAssetPlanning.Validate(rows,source);
        if(recordHistory){
        var batch=Guid.NewGuid().ToString("N");
        void Record(string id,string kind,object? before,object? after)
        {
            var oldJson=JsonSerializer.Serialize(before);var newJson=JsonSerializer.Serialize(after);if(oldJson==newJson)return;
            using var log=db.CreateCommand();log.Transaction=tx;
            log.CommandText="INSERT INTO equipment_changes(batch_id,entity_id,entity_kind,operation,before_json,after_json,created_utc) VALUES($batch,$id,$kind,$op,$before,$after,$time)";
            log.Parameters.AddWithValue("$batch",batch);log.Parameters.AddWithValue("$id",id);log.Parameters.AddWithValue("$kind",kind);log.Parameters.AddWithValue("$op",before==null?"add":after==null?"remove":"edit");log.Parameters.AddWithValue("$before",oldJson);log.Parameters.AddWithValue("$after",newJson);log.Parameters.AddWithValue("$time",DateTime.UtcNow.ToString("O"));log.ExecuteNonQuery();
        }
        var afterRows=rows.ToDictionary(r=>r.RowId);
        foreach(var id in known.Keys.Union(afterRows.Keys))Record(id,"set",known.GetValueOrDefault(id),afterRows.GetValueOrDefault(id));
        var oldAssets=EquipmentAssetPlanning.Create(known.Values.ToList(),source).GroupBy(p=>p.AssetId).ToDictionary(g=>g.Key,g=>g.First());
        var newAssets=EquipmentAssetPlanning.Create(rows,source).ToDictionary(p=>p.AssetId);
        foreach(var id in oldAssets.Keys.Union(newAssets.Keys))Record(id,"asset",oldAssets.GetValueOrDefault(id),newAssets.GetValueOrDefault(id));
        }
        using var clear=db.CreateCommand();clear.Transaction=tx;clear.CommandText="DELETE FROM equipment_edited";clear.ExecuteNonQuery();
        foreach(var row in rows)Insert(db,tx,"equipment_edited",row);
        if(comments!=null){using var notes=db.CreateCommand();notes.Transaction=tx;notes.CommandText="DELETE FROM equipment_annotations";notes.ExecuteNonQuery();foreach(var pair in comments){notes.Parameters.Clear();notes.CommandText="INSERT INTO equipment_annotations VALUES($key,$note,$action)";notes.Parameters.AddWithValue("$key",pair.Key);notes.Parameters.AddWithValue("$note",pair.Value.Note);notes.Parameters.AddWithValue("$action",pair.Value.Action);notes.ExecuteNonQuery();}}
        if(owners!=null)
        {
            using var owner=db.CreateCommand();owner.Transaction=tx;owner.CommandText="DELETE FROM equipment_chr_owners";owner.ExecuteNonQuery();
            foreach(var pair in owners){owner.Parameters.Clear();owner.CommandText="INSERT INTO equipment_chr_owners VALUES($chr,$owner)";owner.Parameters.AddWithValue("$chr",pair.Key);owner.Parameters.AddWithValue("$owner",JsonSerializer.Serialize(pair.Value));owner.ExecuteNonQuery();}
        }
        tx.Commit();if(owners!=null)ownersBaseline=OwnersSnapshot(owners);baseline=JsonSerializer.Serialize(rows.OrderBy(r=>r.RowId,StringComparer.Ordinal).ToList());
    }
}
