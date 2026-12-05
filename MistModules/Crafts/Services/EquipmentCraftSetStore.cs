// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using Microsoft.Data.Sqlite;

namespace MistModules.Crafts.Services;

public sealed record EquipmentSet(long Id, string Name);
// Legacy workspace shape only. Slot and recipe are not persisted as set membership.
public sealed record EquipmentSetSlot(string Slot, long ItemId, long? CraftId);

public sealed class EquipmentCraftSetStore
{
    private readonly string _path;
    public EquipmentCraftSetStore(string path)
    {
        _path = path; Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "CREATE TABLE IF NOT EXISTS equipment_craft_sets(id INTEGER PRIMARY KEY,name TEXT NOT NULL UNIQUE); CREATE TABLE IF NOT EXISTS equipment_craft_set_items(set_id INTEGER NOT NULL,item_id INTEGER NOT NULL,PRIMARY KEY(set_id,item_id),FOREIGN KEY(set_id) REFERENCES equipment_craft_sets(id) ON DELETE CASCADE); SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='equipment_craft_set_slots';";
        var legacy = Convert.ToInt64(q.ExecuteScalar()) > 0;
        if (legacy)
        {
            var backupPath = path + ".before-item-membership-" + Guid.NewGuid().ToString("N") + ".sqlite3";
            using (var backup = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupPath }.ToString())) { backup.Open(); c.BackupDatabase(backup); }
            using var tx = c.BeginTransaction(); q.Transaction = tx;
            // Retain all IDs, including several items that happened to share the same old slot.
            q.CommandText = "INSERT OR IGNORE INTO equipment_craft_set_items(set_id,item_id) SELECT set_id,item_id FROM equipment_craft_set_slots; DROP TABLE equipment_craft_set_slots;"; q.ExecuteNonQuery(); tx.Commit();
        }
    }
    private SqliteConnection Open() { var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _path, ForeignKeys = true }.ToString()); c.Open(); return c; }
    public List<EquipmentSet> List() { using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT id,name FROM equipment_craft_sets ORDER BY name"; using var r = q.ExecuteReader(); var result = new List<EquipmentSet>(); while (r.Read()) result.Add(new(r.GetInt64(0),r.GetString(1))); return result; }
    public EquipmentSet Create(string name) { name = name.Trim(); if (name.Length == 0) throw new ArgumentException(UiText.Get("Crafts.EnterArmourSetName")); using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "INSERT INTO equipment_craft_sets(name) VALUES($name) RETURNING id"; q.Parameters.AddWithValue("$name", name); return new((long)q.ExecuteScalar()!, name); }
    public List<long> LoadItems(long id) { using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT item_id FROM equipment_craft_set_items WHERE set_id=$id ORDER BY item_id"; q.Parameters.AddWithValue("$id", id); using var r = q.ExecuteReader(); var items = new List<long>(); while(r.Read()) items.Add(r.GetInt64(0)); return items; }
    public void AddItem(long setId,long itemId) { if(itemId<=0) throw new ArgumentException(UiText.Get("Crafts.ChooseValidArmourSetItem")); using var c=Open(); using var q=c.CreateCommand(); q.CommandText="INSERT OR IGNORE INTO equipment_craft_set_items(set_id,item_id) VALUES($set,$item)"; q.Parameters.AddWithValue("$set",setId); q.Parameters.AddWithValue("$item",itemId); q.ExecuteNonQuery(); }
    public void RemoveItem(long setId,long itemId) { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="DELETE FROM equipment_craft_set_items WHERE set_id=$set AND item_id=$item"; q.Parameters.AddWithValue("$set",setId); q.Parameters.AddWithValue("$item",itemId); q.ExecuteNonQuery(); }
}
