// Author: AAmistAI
using Microsoft.Data.Sqlite;
using System.IO;
using System.Globalization;
using MistCore.Localisation;
using System.Text.Json.Nodes;
using System.Text.Json;
namespace MistApp.Spreadsheets;

public enum SpreadsheetSort { Name, LastModified }
public sealed record SpreadsheetEntry(string Id, string Name, long Revision,
    DateTime? ModifiedUtc = null, long? SizeBytes = null, IReadOnlyList<string>? Sheets = null)
{
    public string ModifiedDisplay => ModifiedUtc?.ToLocalTime().ToString("G", CultureInfo.CurrentUICulture) ?? "";
    public string SizeDisplay => SizeBytes is not long size ? "" : size >= 1024 * 1024 ? UiText.Format("Spreadsheets.WorkbookFileSizeMegabytes", size / (1024d * 1024)) : size >= 1024 ? UiText.Format("Spreadsheets.WorkbookFileSizeKilobytes", size / 1024d) : UiText.Format("Spreadsheets.WorkbookFileSizeBytes", size);
    public int? SheetCount => Sheets?.Count;
    public string SheetCountDisplay => SheetCount?.ToString(CultureInfo.CurrentUICulture) ?? "...";
    public string SheetNames => Sheets is null ? UiText.Get("Spreadsheets.CheckingSheetNames") : string.Join(", ", Sheets);
}
public sealed record SpreadsheetResults(List<SpreadsheetEntry> Rows, long TotalCount);

// Workbook files are the source of truth. SQLite stores the search cache and editor revisions.
public sealed class SpreadsheetStore
{
    private readonly string path;
    public IReadOnlyList<string> IndexErrors { get; private set; } = [];
    public string Folder { get; }
    public SpreadsheetStore(string path, bool synchronize = true)
    {
        this.path = path;
        Folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "spreadsheets");
        Directory.CreateDirectory(Folder);
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = """
            CREATE TABLE IF NOT EXISTS spreadsheet_workbooks(id TEXT PRIMARY KEY,name TEXT NOT NULL,snapshot TEXT NOT NULL,search_text TEXT NOT NULL,revision INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS spreadsheet_file_index(id TEXT PRIMARY KEY,modified_ticks INTEGER NOT NULL,byte_length INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS spreadsheet_details(id TEXT PRIMARY KEY,sheet_names_json TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS spreadsheet_workbooks_name ON spreadsheet_workbooks(name COLLATE NOCASE,id);
            """;
        q.ExecuteNonQuery();
        if (synchronize) Synchronize();
    }
    private SqliteConnection Open()
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()); c.Open(); return c;
    }
    public List<SpreadsheetEntry> Search(string text, int offset = 0, bool synchronize = true,
        SpreadsheetSort sort = SpreadsheetSort.Name, bool descending = false)
        => SearchPage(text, offset, synchronize, sort, descending).Rows;

    public SpreadsheetResults SearchPage(string text, int offset = 0, bool synchronize = true,
        SpreadsheetSort sort = SpreadsheetSort.Name, bool descending = false)
    {
        if (synchronize && offset == 0) Synchronize();
        using var c = Open(); using var q = c.CreateCommand();
        var filter = text.Trim();
        var where = filter.Length == 0 ? "" : "WHERE instr(lower(w.name || char(10) || w.search_text),lower($text))>0 ";
        var order = sort == SpreadsheetSort.LastModified ? "f.modified_ticks" : "w.name COLLATE NOCASE";
        q.CommandText = "SELECT w.id,w.name,w.revision,f.modified_ticks,f.byte_length,d.sheet_names_json,COUNT(*) OVER() "
            + "FROM spreadsheet_workbooks w LEFT JOIN spreadsheet_file_index f ON f.id=w.id LEFT JOIN spreadsheet_details d ON d.id=w.id "
            + where + "ORDER BY " + order + (descending ? " DESC" : " ASC") + ",w.id LIMIT 500 OFFSET $offset";
        if (filter.Length != 0) q.Parameters.AddWithValue("$text", filter);
        q.Parameters.AddWithValue("$offset", offset);
        var result = new List<SpreadsheetEntry>(); long count = 0;
        using (var r = q.ExecuteReader())
            while (r.Read())
            {
                count = r.GetInt64(6);
                result.Add(new(r.GetString(0), r.GetString(1), r.GetInt64(2),
                    r.IsDBNull(3) ? null : new DateTime(r.GetInt64(3), DateTimeKind.Utc),
                    r.IsDBNull(4) ? null : r.GetInt64(4),
                    r.IsDBNull(5) ? null : JsonSerializer.Deserialize<string[]>(r.GetString(5))));
            }
        if (result.Count == 0 && offset != 0)
        {
            q.CommandText = "SELECT COUNT(*) FROM spreadsheet_workbooks w " + where;
            q.Parameters.RemoveAt("$offset"); count = (long)q.ExecuteScalar()!;
        }
        return new(result, count);
    }
    public string Read(string id)
    {
        return File.ReadAllText(WorkbookPath(id));
    }
    private string WorkbookPath(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || id is "." or "..")
            throw new ArgumentException(UiText.Get("Spreadsheets.InvalidWorkbookId"));
        return Path.Combine(Folder, id + ".univer.json");
    }
    private static void WriteAtomic(string file, string json)
    {
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(json);
                stream.Write(bytes); stream.Flush(true);
            }
            File.Move(temporary, file, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    // Runs under SQLite's writer lock so other library windows cannot race migration or indexing.
    public void Synchronize()
    {
        using var c = Open(); using var transaction = c.BeginTransaction();
        using var q = c.CreateCommand(); q.Transaction = transaction;
        q.CommandText = "CREATE TABLE IF NOT EXISTS spreadsheet_storage(key TEXT PRIMARY KEY); SELECT count(*) FROM spreadsheet_storage WHERE key='files-v1'";
        var migrated = Convert.ToInt64(q.ExecuteScalar()) != 0;
        if (!migrated)
        {
            q.CommandText = "SELECT id,snapshot FROM spreadsheet_workbooks";
            var legacy = new List<(string Id, string Snapshot)>();
            using (var r = q.ExecuteReader()) while (r.Read()) legacy.Add((r.GetString(0), r.GetString(1)));
            foreach (var row in legacy) if (!File.Exists(WorkbookPath(row.Id))) WriteAtomic(WorkbookPath(row.Id), row.Snapshot);
            q.CommandText = "INSERT INTO spreadsheet_storage VALUES('files-v1')"; q.ExecuteNonQuery();
        }
        var present = new HashSet<string>(StringComparer.Ordinal);
        var indexedFiles = new Dictionary<string, (long Modified, long Length)>(StringComparer.Ordinal);
        var errors = new List<string>();
        var detailsKnown = new HashSet<string>(StringComparer.Ordinal);
        q.CommandText = "SELECT f.id,f.modified_ticks,f.byte_length,d.id FROM spreadsheet_file_index f JOIN spreadsheet_workbooks w ON w.id=f.id LEFT JOIN spreadsheet_details d ON d.id=f.id";
        using (var r = q.ExecuteReader()) while (r.Read())
        {
            indexedFiles[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2));
            if (!r.IsDBNull(3)) detailsKnown.Add(r.GetString(0));
        }
        foreach (var file in Directory.EnumerateFiles(Folder, "*.univer.json"))
        {
            var id = Path.GetFileName(file)[..^".univer.json".Length];
            try
            {
                var info = new FileInfo(file); var stamp = (info.LastWriteTimeUtc.Ticks, info.Length);
                if (indexedFiles.TryGetValue(id, out var previous) && previous == stamp)
                {
                    if (!detailsKnown.Contains(id))
                    {
                        // One-time metadata upgrade reads the cached snapshot, never the workbook file.
                        q.Parameters.Clear(); q.CommandText = "SELECT snapshot FROM spreadsheet_workbooks WHERE id=$id"; q.Parameters.AddWithValue("$id", id);
                        SetDetails(q, id, NamesFromSnapshot((string)q.ExecuteScalar()!));
                    }
                    present.Add(id); continue;
                }
                var json = File.ReadAllText(file);
                // Upgrade an existing cache, or handle a timestamp-only change, without parsing it again.
                q.Parameters.Clear(); q.CommandText = "SELECT snapshot=$snapshot FROM spreadsheet_workbooks WHERE id=$id";
                q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$snapshot", json);
                if (q.ExecuteScalar() is long same && same == 1)
                {
                    SetFileStamp(q, id, stamp);
                    if (!detailsKnown.Contains(id)) SetDetails(q, id, NamesFromSnapshot(json));
                    present.Add(id); continue;
                }
                var data = Parse(json);
                var name = data["name"]?.ToString();
                if (string.IsNullOrWhiteSpace(name)) name = id;
                q.Parameters.Clear();
                q.CommandText = "INSERT INTO spreadsheet_workbooks VALUES($id,$name,$snapshot,$text,1) ON CONFLICT(id) DO UPDATE SET name=$name,snapshot=$snapshot,search_text=$text,revision=revision+1 WHERE snapshot<>$snapshot OR name<>$name";
                q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$name", name); q.Parameters.AddWithValue("$snapshot", json); q.Parameters.AddWithValue("$text", SearchText(data)); q.ExecuteNonQuery();
                SetFileStamp(q, id, stamp); SetDetails(q, id, Names(data)); present.Add(id);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                errors.Add(UiText.Format("Spreadsheets.FileIndexErrorDetail", Path.GetFileName(file), ex.Message));
            }
        }
        q.Parameters.Clear(); q.CommandText = "SELECT id FROM spreadsheet_workbooks";
        var indexed = new List<string>(); using (var r = q.ExecuteReader()) while (r.Read()) indexed.Add(r.GetString(0));
        foreach (var id in indexed.Where(id => !present.Contains(id)))
        {
            q.Parameters.Clear(); q.CommandText = "DELETE FROM spreadsheet_workbooks WHERE id=$id"; q.Parameters.AddWithValue("$id", id); q.ExecuteNonQuery();
        }
        q.Parameters.Clear(); q.CommandText = "DELETE FROM spreadsheet_file_index WHERE id NOT IN (SELECT id FROM spreadsheet_workbooks); DELETE FROM spreadsheet_details WHERE id NOT IN (SELECT id FROM spreadsheet_workbooks)"; q.ExecuteNonQuery();
        transaction.Commit();
        IndexErrors = errors;
    }
    private static void SetFileStamp(SqliteCommand q, string id, (long Modified, long Length) stamp)
    {
        q.Parameters.Clear();
        q.CommandText = "INSERT INTO spreadsheet_file_index VALUES($id,$modified,$length) ON CONFLICT(id) DO UPDATE SET modified_ticks=$modified,byte_length=$length";
        q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$modified", stamp.Modified); q.Parameters.AddWithValue("$length", stamp.Length); q.ExecuteNonQuery();
    }
    private static string[] Names(JsonObject data) => data["sheetOrder"]!.AsArray()
        .Select(id => data["sheets"]![id!.GetValue<string>()]!["name"]?.ToString() ?? "").ToArray();
    private static string[] NamesFromSnapshot(string json)
    {
        using var data = JsonDocument.Parse(json);
        var sheets = data.RootElement.GetProperty("sheets");
        return data.RootElement.GetProperty("sheetOrder").EnumerateArray()
            .Select(id => sheets.GetProperty(id.GetString()!).TryGetProperty("name", out var name) ? name.GetString() ?? "" : "").ToArray();
    }
    private static void SetDetails(SqliteCommand q, string id, string[] names)
    {
        q.Parameters.Clear(); q.CommandText = "INSERT INTO spreadsheet_details VALUES($id,$names) ON CONFLICT(id) DO UPDATE SET sheet_names_json=$names";
        q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$names", JsonSerializer.Serialize(names)); q.ExecuteNonQuery();
    }
    private static JsonObject Parse(string snapshot)
    {
        var data = JsonNode.Parse(snapshot) as JsonObject ?? throw new ArgumentException(UiText.Get("Spreadsheets.InvalidWorkbookSnapshot"));
        if (data["sheets"] is not JsonObject sheets || sheets.Count == 0 || data["sheetOrder"] is not JsonArray order || order.Count == 0 || order.Any(x => x is null || sheets[x.GetValue<string>()] is null))
            throw new ArgumentException(UiText.Get("Spreadsheets.InvalidWorkbookSheetOrder"));
        return data;
    }
    public SpreadsheetEntry Save(string id, string name, string snapshot, long revision)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(UiText.Get("Spreadsheets.WorkbookNameRequired"));
        var file = WorkbookPath(id);
        var data = Parse(snapshot);
        data["id"] = id; data["name"] = name.Trim();
        var json = data.ToJsonString();
        using var c = Open(); using var transaction = c.BeginTransaction(); using var q = c.CreateCommand(); q.Transaction = transaction;
        if (revision != 0)
        {
            q.CommandText = "SELECT snapshot FROM spreadsheet_workbooks WHERE id=$id AND revision=$revision";
            q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$revision", revision);
            if (q.ExecuteScalar() is not string cached || !File.Exists(file) || File.ReadAllText(file) != cached)
                throw new InvalidOperationException(UiText.Get("Spreadsheets.WorkbookChangedOutsideEditor"));
            q.Parameters.Clear();
        }
        else if (File.Exists(file)) throw new InvalidOperationException(UiText.Get("Spreadsheets.WorkbookAlreadyExists"));
        q.CommandText = revision == 0
            ? "INSERT INTO spreadsheet_workbooks VALUES($id,$name,$snapshot,$text,1)"
            : "UPDATE spreadsheet_workbooks SET name=$name,snapshot=$snapshot,search_text=$text,revision=revision+1 WHERE id=$id AND revision=$revision";
        q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$name", name.Trim()); q.Parameters.AddWithValue("$snapshot", json); q.Parameters.AddWithValue("$text", SearchText(data));
        if (revision != 0) q.Parameters.AddWithValue("$revision", revision);
        if (q.ExecuteNonQuery() != 1) throw new InvalidOperationException(UiText.Get("Spreadsheets.WorkbookSavedByAnotherWindow"));
        WriteAtomic(file, json);
        var info = new FileInfo(file);
        SetFileStamp(q, id, (info.LastWriteTimeUtc.Ticks, info.Length));
        SetDetails(q, id, Names(data));
        transaction.Commit();
        return new(id, name.Trim(), revision + 1);
    }
    private static string SearchText(JsonObject data)
    {
        var search = new List<string>();
        foreach (var sheet in data["sheets"]!.AsObject().Select(p => p.Value).OfType<JsonObject>())
        {
            search.Add(sheet["name"]?.ToString() ?? "");
            if (sheet["cellData"] is JsonObject rows)
                foreach (var row in rows.Select(p => p.Value).OfType<JsonObject>())
                foreach (var cell in row.Select(p => p.Value).OfType<JsonObject>())
                {
                    search.Add(cell["v"]?.ToString() ?? ""); search.Add(cell["f"]?.ToString() ?? "");
                    search.Add(cell["p"]?["body"]?["dataStream"]?.ToString() ?? "");
                }
        }
        return string.Join('\n', search);
    }
}
