// Author: AAmistAI
using System.IO;
using Microsoft.Data.Sqlite;

namespace MistApp.Equipment;

internal sealed record WearableDiskCdf(string Path, string Context, bool Blank, string? Thumbnail);
internal sealed record WearableInventoryRow(WearableDiskCdf Cdf, WearableCompactLink Compact);

internal sealed class WearableInventoryDb(string appPath, string gameRoot)
{
    private readonly string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRoot));
    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(appPath))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = appPath, Pooling = false, ForeignKeys = true, DefaultTimeout = 5
        }.ConnectionString);
        try
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS equipment_wearable_cdfs (
                    game_root TEXT COLLATE NOCASE NOT NULL,
                    cdf_path TEXT COLLATE NOCASE NOT NULL,
                    thumbnail_name TEXT,
                    primary_asset_id INTEGER,
                    link_status TEXT NOT NULL,
                    on_disk INTEGER NOT NULL,
                    is_blank INTEGER NOT NULL,
                    manual_primary_asset_id INTEGER,
                    PRIMARY KEY (game_root, cdf_path)
                );
                CREATE TABLE IF NOT EXISTS equipment_wearable_cdf_secondaries (
                    game_root TEXT COLLATE NOCASE NOT NULL,
                    cdf_path TEXT COLLATE NOCASE NOT NULL,
                    secondary_asset_id INTEGER NOT NULL,
                    is_manual INTEGER NOT NULL,
                    PRIMARY KEY (game_root, cdf_path, secondary_asset_id),
                    FOREIGN KEY (game_root, cdf_path) REFERENCES equipment_wearable_cdfs(game_root, cdf_path)
                );
                """;
            command.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public (WearableInventoryRow[] Rows, string[] Missing) Sync(IReadOnlyList<WearableDiskCdf> disk, WearableCompactLinks links)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var read = db.CreateCommand();
        read.Transaction = tx;
        read.CommandText = "SELECT cdf_path, manual_primary_asset_id, on_disk, primary_asset_id, link_status FROM equipment_wearable_cdfs WHERE game_root=$root";
        read.Parameters.AddWithValue("$root", root);
        var prior = new Dictionary<string, (long? Manual, bool OnDisk, long? Primary, string Status)>(StringComparer.OrdinalIgnoreCase);
        using (var reader = read.ExecuteReader())
            while (reader.Read()) prior.Add(reader.GetString(0), (reader.IsDBNull(1) ? null : reader.GetInt64(1),
                reader.GetBoolean(2), reader.IsDBNull(3) ? null : reader.GetInt64(3), reader.GetString(4)));
        read.CommandText = "SELECT cdf_path, secondary_asset_id, is_manual FROM equipment_wearable_cdf_secondaries WHERE game_root=$root";
        var secondary = new Dictionary<string, List<(long Id, bool Manual)>>(StringComparer.OrdinalIgnoreCase);
        using (var reader = read.ExecuteReader())
            while (reader.Read())
            {
                if (!secondary.TryGetValue(reader.GetString(0), out var group)) secondary.Add(reader.GetString(0), group = []);
                group.Add((reader.GetInt64(1), reader.GetBoolean(2)));
            }

        using var save = db.CreateCommand();
        save.Transaction = tx;
        save.CommandText = """
            INSERT INTO equipment_wearable_cdfs
                (game_root,cdf_path,thumbnail_name,primary_asset_id,link_status,on_disk,is_blank,manual_primary_asset_id)
            VALUES ($root,$path,$png,$id,$status,1,$blank,$manual)
            ON CONFLICT(game_root,cdf_path) DO UPDATE SET cdf_path=excluded.cdf_path, thumbnail_name=excluded.thumbnail_name,
                primary_asset_id=excluded.primary_asset_id, link_status=excluded.link_status, on_disk=1,
                is_blank=excluded.is_blank, manual_primary_asset_id=excluded.manual_primary_asset_id
            WHERE cdf_path COLLATE BINARY IS NOT excluded.cdf_path OR thumbnail_name IS NOT excluded.thumbnail_name
                OR primary_asset_id IS NOT excluded.primary_asset_id OR link_status IS NOT excluded.link_status
                OR on_disk=0 OR is_blank IS NOT excluded.is_blank OR manual_primary_asset_id IS NOT excluded.manual_primary_asset_id;
            """;
        save.Parameters.AddWithValue("$root", root);
        var path = save.Parameters.Add("$path", SqliteType.Text);
        var png = save.Parameters.Add("$png", SqliteType.Text);
        var id = save.Parameters.Add("$id", SqliteType.Integer);
        var status = save.Parameters.Add("$status", SqliteType.Text);
        var blank = save.Parameters.Add("$blank", SqliteType.Integer);
        var manual = save.Parameters.Add("$manual", SqliteType.Integer);
        save.Prepare();
        var result = new List<WearableInventoryRow>(disk.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cdf in disk)
        {
            seen.Add(cdf.Path);
            prior.TryGetValue(cdf.Path, out var before);
            var saved = secondary.GetValueOrDefault(cdf.Path) ?? [];
            // A file that disappeared and later reuses this path must not inherit a manual link.
            long? manualId = before.OnDisk ? before.Manual : null;
            var manualIds = before.OnDisk ? saved.Where(row => row.Manual).Select(row => row.Id).ToArray() : [];
            var link = links.Find(cdf.Path, cdf.Context, manualId, manualIds);
            var reusedPath = before.Status == "path reused" ||
                before.Status == "missing file" && (before.Primary != null || saved.Count > 0);
            if (reusedPath && (manualId == null || !link.Rows.Any(row => row.Id == manualId)))
                link = link with { Status = "path reused", PrimaryId = null,
                    SecondaryIds = link.SecondaryIds.Where(manualIds.Contains).ToArray() };
            path.Value = cdf.Path;
            png.Value = DbValue(cdf.Thumbnail);
            id.Value = DbValue(links.Available || !before.OnDisk ? link.PrimaryId : before.Primary);
            status.Value = link.Status;
            blank.Value = cdf.Blank;
            manual.Value = DbValue(links.Available && !link.Rows.Any(row => row.Id == manualId) ? null : manualId);
            save.ExecuteNonQuery();
            var next = link.SecondaryIds.Select(assetId => (assetId, manualIds.Contains(assetId))).ToArray();
            // Retain an explicit secondary choice while its same-path Compact row is present,
            // even when the primary still needs review.
            if ((links.Available || !before.OnDisk) && !saved.OrderBy(row => row.Id).SequenceEqual(next.OrderBy(row => row.assetId)))
                SaveSecondaries(db, tx, cdf.Path, next);
            result.Add(new(cdf, link));
        }
        using var missing = db.CreateCommand();
        missing.Transaction = tx;
        missing.CommandText = "UPDATE equipment_wearable_cdfs SET on_disk=0, link_status='missing file' WHERE game_root=$root AND cdf_path=$path";
        missing.Parameters.AddWithValue("$root", root);
        var missingPath = missing.Parameters.Add("$path", SqliteType.Text);
        var absent = prior.Keys.Where(p => !seen.Contains(p)).ToArray();
        foreach (var absentPath in absent.Where(p => prior[p].OnDisk))
        {
            missingPath.Value = absentPath;
            missing.ExecuteNonQuery();
        }
        tx.Commit();
        return (result.ToArray(), absent);
    }

    public void SetRole(string path, long id, bool primary)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$root", root);
        cmd.Parameters.AddWithValue("$path", path);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.CommandText = primary
            ? """
              UPDATE equipment_wearable_cdfs SET manual_primary_asset_id=$id
              WHERE game_root=$root AND cdf_path=$path AND on_disk=1;
              DELETE FROM equipment_wearable_cdf_secondaries WHERE game_root=$root AND cdf_path=$path AND secondary_asset_id=$id;
              """
            : """
              UPDATE equipment_wearable_cdfs SET manual_primary_asset_id=NULL
              WHERE game_root=$root AND cdf_path=$path AND manual_primary_asset_id=$id AND on_disk=1;
              INSERT INTO equipment_wearable_cdf_secondaries (game_root,cdf_path,secondary_asset_id,is_manual)
              SELECT game_root,cdf_path,$id,1 FROM equipment_wearable_cdfs WHERE game_root=$root AND cdf_path=$path AND on_disk=1
              ON CONFLICT(game_root,cdf_path,secondary_asset_id) DO UPDATE SET is_manual=1;
              """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public void ResetRoles(string path)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$root", root);
        cmd.Parameters.AddWithValue("$path", path);
        cmd.CommandText = """
            UPDATE equipment_wearable_cdfs SET manual_primary_asset_id=NULL WHERE game_root=$root AND cdf_path=$path AND on_disk=1;
            DELETE FROM equipment_wearable_cdf_secondaries WHERE game_root=$root AND cdf_path=$path AND is_manual=1;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    private void SaveSecondaries(SqliteConnection db, SqliteTransaction tx, string path, (long Id, bool Manual)[] links)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM equipment_wearable_cdf_secondaries WHERE game_root=$root AND cdf_path=$path";
        cmd.Parameters.AddWithValue("$root", root);
        cmd.Parameters.AddWithValue("$path", path);
        cmd.ExecuteNonQuery();
        cmd.CommandText = "INSERT INTO equipment_wearable_cdf_secondaries VALUES ($root,$path,$id,$manual)";
        var id = cmd.Parameters.Add("$id", SqliteType.Integer);
        var manual = cmd.Parameters.Add("$manual", SqliteType.Integer);
        foreach (var link in links) { id.Value = link.Id; manual.Value = link.Manual; cmd.ExecuteNonQuery(); }
    }
    private static object DbValue(object? value) => value ?? DBNull.Value;
}
