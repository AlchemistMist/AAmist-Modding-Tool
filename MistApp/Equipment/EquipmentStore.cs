// Author: AAmistAI
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;

namespace MistApp.Equipment;

public sealed class EquipmentRow
{
    public string RowId { get; set; } = "";
    public string SourceParts { get; set; } = "{}";
    public string Family { get; set; } = "";
    public string SetName { get; set; } = "";
    public string Ilvl { get; set; } = "";
    public string Head { get; set; } = "";
    public string Chest { get; set; } = "";
    public string Gloves { get; set; } = "";
    public string Legs { get; set; } = "";
    public string Feet { get; set; } = "";
    public string Comment { get; set; } = "";
    public string AgentComment { get; set; } = "";
    public string Action { get; set; } = "";
}

public sealed partial class EquipmentStore
{
    public SharedAssetFamilies SharedAssets { get; } = new();
    public string Root { get; }
    public string GameRoot { get; }
    private readonly EquipmentDatabase edits;
    private readonly JsonDocument sourceCatalogue;
    public JsonDocument Catalogue { get; private set; }
    public List<EquipmentRow> Rows { get; }
    public Dictionary<string, HashSet<string>> AssetItemNames { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string[]> ItemNames { get; } = new(StringComparer.OrdinalIgnoreCase);
    public EquipmentStore(string gameRoot, GameDatabase database, string appDatabasePath)
    {
        GameRoot = Path.GetFullPath(gameRoot);
        Root = Path.Combine(Path.GetDirectoryName(appDatabasePath)!, "equipment");
        Directory.CreateDirectory(Root);
        edits = new EquipmentDatabase(appDatabasePath);
        sourceCatalogue = EquipmentCatalogue.Scan(database, GameRoot);
        Catalogue = sourceCatalogue;
        var items = new Dictionary<string, Dictionary<long, (string Name, string Level)>>(StringComparer.OrdinalIgnoreCase);
        // The application database can still contain the pre-restructure filenames.
        // Use the asset index's proved consumer links, not fuzzy name matching.
        var assetAliases = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var aliases = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var indexPath = Path.GetFullPath(Path.Combine(Root, "..", "..", "asset-index", "wearable-assets.sqlite3"));
        if (File.Exists(indexPath))
        {
            using var index = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = indexPath, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly }.ConnectionString);
            index.Open();
            using var mapping = index.CreateCommand();
            mapping.CommandText = "SELECT s.filename,o.filename FROM consumer_mappings m JOIN files s ON s.id=m.source_consumer_id JOIN files o ON o.id=m.output_consumer_id";
            using var mapped = mapping.ExecuteReader();
            while (mapped.Read())
            {
                var source = Path.GetFileName(mapped.GetString(0));
                if (!aliases.TryGetValue(source, out var targets)) aliases[source] = targets = new(StringComparer.OrdinalIgnoreCase);
                targets.Add(FamilyOf(mapped.GetString(1)));
                if(!assetAliases.TryGetValue(source,out var files))assetAliases[source]=files=new(StringComparer.OrdinalIgnoreCase);
                files.Add(Path.GetFileName(mapped.GetString(1).Replace('\\','/')));
            }
        }
        if (database.IsOpen)
        {
            using var connection = database.OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = """
                WITH names AS MATERIALIZED (
                  SELECT idx, MAX(NULLIF(en_us,'')) name FROM localized_texts
                  WHERE tbl_name='items' AND tbl_column_name='name' GROUP BY idx),
                links AS (SELECT armor_asset_id,asset_id FROM item_armor_assets UNION
                  SELECT id,default_asset_id FROM armor_assets),
                armor_items AS (SELECT item_id,asset_id FROM item_armors UNION
                  SELECT item_id,asset2_id FROM item_armors WHERE asset2_id > 0)
                SELECT DISTINCT i.id,COALESCE(n.name,i.name),i.level,a.path
                FROM items i JOIN armor_items ar ON ar.item_id=i.id
                JOIN links l ON l.armor_asset_id=ar.asset_id
                JOIN item_assets a ON a.id=l.asset_id LEFT JOIN names n ON n.idx=i.id
                WHERE i.category_id NOT IN (83,86)
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var path = reader.GetString(3);
                var filename=Path.GetFileName(path.Replace('\\','/'));
                foreach(var asset in (assetAliases.TryGetValue(filename,out var mappedFiles)?mappedFiles:[]).Append(filename))
                {
                    if(!AssetItemNames.TryGetValue(asset,out var linked))AssetItemNames[asset]=linked=new(StringComparer.OrdinalIgnoreCase);
                    linked.Add(reader.GetString(1));
                }
                var keys = aliases.TryGetValue(Path.GetFileName(path.Replace('\\','/')), out var targets)
                    ? targets : new HashSet<string> { FamilyOf(path) };
                foreach (var key in keys)
                {
                    if (!items.TryGetValue(key, out var matches)) items[key] = matches = [];
                    matches[reader.GetInt64(0)] = (reader.GetString(1), reader.GetValue(2).ToString()!);
                }
            }
        }
        Rows = [];
        foreach (var family in Catalogue.RootElement.GetProperty("families").EnumerateArray())
        foreach (var entry in family.GetProperty("entries").EnumerateArray())
        {
            var id = entry.GetProperty("id").GetString()!;
            var row = new EquipmentRow { RowId = id, Family = id, SourceParts = entry.GetProperty("cells").GetRawText() };
            var parts = entry.GetProperty("cells").EnumerateObject().SelectMany(c => c.Value.GetProperty("parts").EnumerateArray()).ToList();
            string Tokens(string code) => string.Join(";", parts.Where(p => code.Split(',').Contains(p.GetProperty("part").GetString()))
                .Select(p => Path.GetFileNameWithoutExtension(p.GetProperty("cdf").GetString()!).Substring(5)).Distinct().Order());
            row.Head = Tokens("hm"); row.Chest = Tokens("ar"); row.Gloves = Tokens("gv"); row.Legs = Tokens("pt"); row.Feet = Tokens("bo,bt");
            var matches = parts.Select(p => FamilyOf(p.GetProperty("cdf").GetString()!)).Append(id)
                .Distinct().Where(items.ContainsKey).SelectMany(k => items[k]).DistinctBy(p => p.Key).Select(p => p.Value).ToArray();
            ItemNames[id] = matches.Select(m => m.Name).Distinct().Order().ToArray();
            row.SetName = matches.Length == 1 ? matches[0].Name : matches.Select(m => StripSlot(m.Name)).GroupBy(n => n)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault()?.Key ?? "";
            var levels = matches.Select(m => m.Level).Distinct().ToArray();
            row.Ilvl = levels.Length > 1 ? "mixed" : levels.FirstOrDefault() ?? "";
            if (matches.Length == 0) row.AgentComment = "No linked non-NPC item found in the loaded database and available asset-index mappings.";
            Rows.Add(row);
        }
        edits.RefreshBaseline(Rows);
        Rows = edits.LoadEdited();
        RefreshCatalogue();InitializeSession();
    }
    public void RefreshCatalogue()
    {
        lock(sessionGate){
            var next=EquipmentCatalogue.Compose(Rows,sourceCatalogue,GameRoot,Root,ThumbnailSummary());
            if(!ReferenceEquals(Catalogue,sourceCatalogue))Catalogue.Dispose();Catalogue=next;cachedPlan=null;uiData=null;sorterData.Clear();
        }
    }
    public static string FamilyOf(string path) => Regex.Replace(Path.GetFileNameWithoutExtension(path.Replace('\\','/')), @"^(?:nu|ha|el|fe|dw|wa|wb|fa|da)_[mf]_", "") is var name
        ? Regex.Replace(name, @"^(?:ar|hm|gv|pt|bo|bt|cp|sh|ac|eb)_", "") : "";
    public static string StripSlot(string name) => Regex.Replace(name,
        @"\s+(?:hood|cap|hat|helm|helmet|headdress|shirt|chestpiece|jerkin|cuirass|robe|robes|tunic|gloves|gauntlets|fists|sleeves|pants|trousers|breeches|greaves|chausses|shoes|boots|sabatons)$", "", RegexOptions.IgnoreCase);
    public string Revision{get{lock(sessionGate)return currentRevision??=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(SnapshotRows()+SnapshotComments()+SnapshotOwners())));}}
    public void AssertRevision(string? revision){if(revision!=Revision)throw new InvalidOperationException("Equipment changed in another view. Reopen this view before saving so its edits are not overwritten.");}
    public List<EquipmentAssetPlan> AssetPlan(){lock(sessionGate)return cachedPlan??=EquipmentAssetPlanning.Create(Rows,BaselineRows,SourceIndex);}
    public List<EquipmentChange> Changes(long before=long.MaxValue)=>edits.Changes(before);
    public void Organize(string operation,string rowId,string? assetId,string? targetRowId,string? name,bool swap,string? gender=null,string? placement=null)
    {
        lock(sessionGate){
        var before=SnapshotRows();var next=JsonSerializer.Deserialize<List<EquipmentRow>>(before)!;
        EquipmentRow Row(string id)=>next.FirstOrDefault(r=>r.RowId==id)??throw new ArgumentException("That family no longer exists. Reload the grid.");
        if(operation is "movePiece" or "moveVariant" or "renamePiece")MaterializeGenderTokens(next,next.Where(r=>r.RowId==rowId||r.RowId==targetRowId||r.Family.Equals(name,StringComparison.OrdinalIgnoreCase)));
        if(operation=="insertRow")InsertFamilyRow(next,Row(rowId),placement);
        else if(operation=="reorderFamily")ReorderGenderFamily(next,Row(rowId),Row(targetRowId??""),gender,placement);
        else if(operation=="renameSet"&&gender is "m" or "f")RenameGenderFamily(next,Row(rowId),name??"",gender,swap);
        else if(operation=="createSet")next.Add(new(){RowId=Guid.NewGuid().ToString("N"),Family=name??""});
        else if(operation=="renameSet")
        {
            var row=Row(rowId);var target=next.FirstOrDefault(r=>r.RowId!=row.RowId&&r.Family.Equals(name,StringComparison.OrdinalIgnoreCase));
            if(target!=null){if(!swap)throw new ArgumentException("That set name already exists. Choose Swap occupied names to reorder both sets.");target.Family=row.Family;}
            row.Family=name??"";
        }
        else
        {
            var plan=EquipmentAssetPlanning.Create(next,BaselineRows,SourceIndex);var asset=plan.FirstOrDefault(p=>p.AssetId==assetId&&p.RowId==rowId&&(gender==null||p.Gender==gender))??throw new ArgumentException("That source piece is no longer in this family.");
            var source=Row(rowId);EquipmentRow target;
            if(operation=="renamePiece")
            {
                target=next.FirstOrDefault(r=>r.Family.Equals(name,StringComparison.OrdinalIgnoreCase))!;
                if(target==null){target=new(){RowId=Guid.NewGuid().ToString("N"),Family=name??""};next.Add(target);}
            }
            else if(operation is "movePiece" or "moveVariant")target=Row(targetRowId??"");
            else throw new ArgumentException("Unknown organization operation.");
            if(source.RowId==target.RowId){Saved?.Invoke();return;}
            var occupants=operation=="moveVariant"?Array.Empty<EquipmentAssetPlan>():plan.Where(p=>p.RowId==target.RowId&&p.Slot==asset.Slot&&p.Gender==asset.Gender).ToArray();
            if(occupants.Length>1)throw new ArgumentException("The target contains multiple variants. Hold Shift while dropping to add a variant instead of swapping.");
            if(occupants.Length>0&&!swap)throw new ArgumentException("The target slot is occupied. Use Swap occupied names or drag-and-drop to swap the pieces.");
            var taken=Take(source,asset.SourceToken,asset.Gender);
            (string Token,List<(string Context,JsonNode Part)> Extra)? other=occupants.Length==0?null:Take(target,occupants[0].SourceToken,occupants[0].Gender);
            Put(target,taken);if(other is {} value)Put(source,value);
        }
        EquipmentAssetPlanning.Validate(next,BaselineRows,SourceIndex);CommitSession(before,next,operation);
        }
    }
    private static System.Reflection.PropertyInfo? Property(string slot)=>typeof(EquipmentRow).GetProperty(slot switch{"hm"=>"Head","ar"=>"Chest","gv"=>"Gloves","pt"=>"Legs","bo"=>"Feet",_=>""});
    private static (string Token,List<(string Context,JsonNode Part)> Extra) Take(EquipmentRow row,string token,string gender)
    {
        var property=Property(EquipmentAssetPlanning.Slot(token));var extra=new List<(string,JsonNode)>();
        if(property!=null)
        {
            var tokens=((string)property.GetValue(row)!).Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);var actual=tokens.First(t=>EquipmentAssetPlanning.Normalize(t).Equals(token,StringComparison.OrdinalIgnoreCase)&&EquipmentAssetPlanning.Scope(t)==gender);
            property.SetValue(row,string.Join(';',tokens.Where(t=>!(EquipmentAssetPlanning.Normalize(t).Equals(token,StringComparison.OrdinalIgnoreCase)&&EquipmentAssetPlanning.Scope(t)==gender))));return(actual,extra);
        }
        var cells=JsonNode.Parse(row.SourceParts)!.AsObject();
        foreach(var cell in cells)
        {
            var parts=cell.Value!["parts"]!.AsArray();foreach(var part in parts.ToArray())if(EquipmentAssetPlanning.Normalize(part!["cdf"]!.GetValue<string>()).Equals(token,StringComparison.OrdinalIgnoreCase)&&EquipmentAssetPlanning.PathGender(part["cdf"]!.GetValue<string>())==gender){extra.Add((cell.Key,part.DeepClone()));parts.Remove(part);}
        }
        row.SourceParts=cells.ToJsonString();return(token,extra);
    }
    private static void Put(EquipmentRow row,(string Token,List<(string Context,JsonNode Part)> Extra) value)
    {
        var property=Property(EquipmentAssetPlanning.Slot(value.Token));
        if(property!=null){var existing=(string)property.GetValue(row)!;property.SetValue(row,existing.Length==0?value.Token:existing+";"+value.Token);return;}
        var cells=JsonNode.Parse(row.SourceParts)!.AsObject();
        foreach(var part in value.Extra)
        {if(cells[part.Context] is not JsonObject cell)cells[part.Context]=cell=new JsonObject{["parts"]=new JsonArray()};cell["parts"]!.AsArray().Add(part.Part.DeepClone());}
        row.SourceParts=cells.ToJsonString();
    }
    public event Action? Saved;
    public void Save()
    {
        lock(sessionGate){foreach(var row in Rows)if(string.IsNullOrEmpty(row.RowId))row.RowId=Guid.NewGuid().ToString("N");EquipmentAssetPlanning.Validate(Rows,BaselineRows,SourceIndex);var prepared=EquipmentCatalogue.Compose(Rows,sourceCatalogue,GameRoot,Root,ThumbnailSummary());try{edits.SaveEdited(Rows,true,owners:chrOwners);}catch{prepared.Dispose();throw;}PublishCatalogue(prepared);InitializeSession(false);Saved?.Invoke();}
    }
}
