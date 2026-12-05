// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;

namespace MistModules.Loot.Services;

public sealed record LootSheet(long Id, string Name);

// Tool-only organisation. Pack data remains in the game database.
public sealed class LootSheetStore
{
    private readonly string _path;
    public LootSheetStore(string path)
    {
        _path = path;
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "CREATE TABLE IF NOT EXISTS loot_sheets(id INTEGER PRIMARY KEY,name TEXT NOT NULL UNIQUE); CREATE TABLE IF NOT EXISTS loot_sheet_packs(sheet_id INTEGER NOT NULL REFERENCES loot_sheets(id) ON DELETE CASCADE,pack_id INTEGER NOT NULL,PRIMARY KEY(sheet_id,pack_id));";
        q.ExecuteNonQuery();
    }
    private SqliteConnection Open()
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _path, ForeignKeys = true, Pooling = false }.ToString());
        c.Open(); return c;
    }
    public List<LootSheet> List()
    {
        using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT id,name FROM loot_sheets ORDER BY name";
        using var r = q.ExecuteReader(); var rows = new List<LootSheet>();
        while (r.Read()) rows.Add(new(r.GetInt64(0), r.GetString(1))); return rows;
    }
    public long Create(string name)
    {
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "INSERT INTO loot_sheets(name) VALUES($name) RETURNING id";
        q.Parameters.AddWithValue("$name", Name(name)); return (long)q.ExecuteScalar()!;
    }
    public void Rename(long id, string name) => Change("UPDATE loot_sheets SET name=$value WHERE id=$id", id, Name(name));
    public void Delete(long id) => Change("DELETE FROM loot_sheets WHERE id=$id", id);
    public void Add(long id, long pack)
    {
        if (pack <= 0) throw new ArgumentException(UiText.Get("Loot.ChooseSavedPackError"));
        Change("INSERT OR IGNORE INTO loot_sheet_packs(sheet_id,pack_id) VALUES($id,$value)", id, pack);
    }
    public void Remove(long id, long pack) => Change("DELETE FROM loot_sheet_packs WHERE sheet_id=$id AND pack_id=$value", id, pack);
    public List<long> Packs(long id)
    {
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "SELECT pack_id FROM loot_sheet_packs WHERE sheet_id=$id ORDER BY pack_id"; q.Parameters.AddWithValue("$id", id);
        using var r = q.ExecuteReader(); var rows = new List<long>(); while (r.Read()) rows.Add(r.GetInt64(0)); return rows;
    }
    private void Change(string sql, long id, object? value = null)
    {
        using var c = Open(); using var q = c.CreateCommand(); q.CommandText = sql;
        q.Parameters.AddWithValue("$id", id); if (value is not null) q.Parameters.AddWithValue("$value", value); q.ExecuteNonQuery();
    }
    private static string Name(string name) => string.IsNullOrWhiteSpace(name) ? throw new ArgumentException(UiText.Get("Loot.SheetNameRequiredError")) : name.Trim();
}
