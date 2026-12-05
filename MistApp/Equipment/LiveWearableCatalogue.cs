// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using MistCore.Db.Game;

namespace MistApp.Equipment;

/// <summary>The physical Armour Asset Manager inventory. It never loads or saves a sorter plan.</summary>
public sealed partial class LiveWearableCatalogue(string gameRoot, string cacheRoot, GameDatabase? database = null, string? appDatabase = null)
{
    private static readonly (string Code, string Name)[] Races =
        [("nu", "Nuian"), ("ha", "Harani"), ("el", "Elf"), ("fe", "Ferre"), ("dw", "Dwarf"),
         ("wa", "Warborn"), ("fa", "Fairy"), ("da", "Daru")];
    private static readonly Regex CdfName = new(
        @"^(nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_(ar|hm|gv|pt|bo|bt|cp|sh|ac|eb)_(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed record Piece(string Part, string Cdf, bool Blank, WearableCompactLink Compact);
    private sealed record Cell(List<Piece> Parts);
    private sealed record Entry(string Id, string Name, Dictionary<string, Cell> Cells);
    private sealed record Family(string Id, string Name, string Section, List<Entry> Entries);
    private sealed record Inventory(Family[] Families, Dictionary<string, (string Entry, string Part, string Context)> Paths,
        HashSet<string> ThumbnailConflicts, Dictionary<string, WearableInventoryRow> Rows, string[] Missing);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly object RaceData = Races.Select(r => new { r.Code, r.Name }).ToArray();

    private readonly object gate = new();
    private readonly WearableCompactLinks compact = new(database);
    private readonly WearableInventoryDb? inventoryDb = appDatabase == null ? null : new(appDatabase, gameRoot);
    private readonly string? _annotationDatabase = appDatabase;
    private readonly Dictionary<string, byte[]> raceData = new();
    private Inventory? inventory;
    private byte[]? fullData;
    private int revision;

    public string GameRoot { get; } = gameRoot;
    public string CacheRoot { get; } = cacheRoot;
    public SharedAssetFamilies SharedAssets { get; } = new();

    public void Refresh()
    {
        lock (gate)
        {
            inventory = Scan();
            InvalidateDependencies();
            revision++;
            raceData.Clear();
            fullData = null;
        }
    }

    public JsonDocument Snapshot()
    {
        lock (gate)
        {
            inventory ??= Scan();
            fullData ??= JsonSerializer.SerializeToUtf8Bytes(new { races = RaceData, inventory.Families }, Json);
            return JsonDocument.Parse(fullData);
        }
    }

    public AssetOwnershipDetails Ownership(string path, AssetHoverDetails details)
    {
        lock (gate)
        {
            inventory ??= Scan();
            return inventory.Paths.TryGetValue(path, out var piece)
                && !inventory.Rows[path].Cdf.Blank
                ? AssetOwnership.Read(path, piece.Entry, piece.Part == "bt" ? "bo" : piece.Part, details) : new(false, false);
        }
    }

    public (string Image, string[] Warnings)? Thumbnail(string path)
    {
        (string Entry, string Part, string Context) piece;
        lock (gate)
        {
            inventory ??= Scan();
            if (!inventory.Paths.TryGetValue(path, out piece) || inventory.ThumbnailConflicts.Contains(path) || inventory.Rows[path].Cdf.Blank) return null;
        }
        return PiecePreviewCache.Find(CacheRoot, piece.Context, new(piece.Part, path));
    }

    public WearableCompactLink CompactLink(string path)
    {
        lock (gate)
        {
            inventory ??= Scan();
            return inventory.Rows.TryGetValue(path, out var row) ? row.Compact : new(UiText.Get("Equipment.CompactStatus.Unlinked"), null, [], []);
        }
    }

    public byte[] UiData(string race)
    {
        if (!Races.Any(r => r.Code == race)) throw new ArgumentException(UiText.Get("Equipment.ArmourBrowser.UnknownRaceError"));
        lock (gate)
        {
            if (raceData.TryGetValue(race, out var cached)) return cached;
            inventory ??= Scan();
            var families = inventory.Families.Select(f => new
            {
                f.Id, f.Name, f.Section,
                entries = f.Entries.Select(e => new
                {
                    e.Id, e.Name, rowId = e.Id, empty = false,
                    cells = e.Cells.Where(c => c.Key.StartsWith(race + "_", StringComparison.Ordinal))
                        .ToDictionary(c => c.Key, c => c.Value),
                    availability = e.Cells.Where(c => c.Key.StartsWith("da_", StringComparison.Ordinal) == (race == "da"))
                        .ToDictionary(c => c.Key, c => c.Value)
                })
            });
            return raceData[race] = JsonSerializer.SerializeToUtf8Bytes(new
            {
                liveFiles = true, revision = revision.ToString(),
                catalogue = new { races = RaceData, families }
            }, Json);
        }
    }

    private Inventory Scan()
    {
        var root = Path.Combine(GameRoot, "objects", "characters", "wearables");
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(UiText.Format("Equipment.ArmourBrowser.WearableFolderMissingError", root));
        compact.Refresh();

        var groups = new Dictionary<string, (Family Family, Dictionary<string, Entry> Entries)>(StringComparer.OrdinalIgnoreCase);
        var paths = new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase);
        var disk = new List<WearableDiskCdf>();
        var cells = new List<(Cell Cell, string Part, string Path)>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(root, "*.cdf", options).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!Path.GetExtension(file).Equals(".cdf", StringComparison.OrdinalIgnoreCase)) continue;
            var match = CdfName.Match(Path.GetFileNameWithoutExtension(file));
            var path = Path.GetRelativePath(GameRoot, file).Replace('\\', '/');
            var blank = new FileInfo(file).Length == 0;
            if (!match.Success) { disk.Add(new(path, "", blank, null)); continue; }

            var folders = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var section = folders[0].ToLowerInvariant();
            // Only a named family folder counts as sorted. A slot folder under
            // unsorted is just a container, not a family.
            var sorted = folders.Length >= 3 && section is "sets" or "cosplay" or "capes" or "loose";
            var familyName = sorted ? folders[1] : "Unsorted";
            if (!sorted) section = "unsorted";
            var groupId = sorted ? (section + "/" + familyName).ToLowerInvariant() : section;
            if (!groups.TryGetValue(groupId, out var group))
            {
                group = (new Family(groupId, familyName, section, []), new(StringComparer.OrdinalIgnoreCase));
                groups.Add(groupId, group);
            }

            var entryName = match.Groups[4].Value;
            if (!group.Entries.TryGetValue(entryName, out var entry))
            {
                entry = new(groupId + "/" + entryName.ToLowerInvariant(), entryName, new());
                group.Entries.Add(entryName, entry);
                group.Family.Entries.Add(entry);
            }

            var race = match.Groups[1].Value.ToLowerInvariant();
            var context = (race == "wb" ? "wa" : race) + "_" + match.Groups[2].Value.ToLowerInvariant();
            if (!entry.Cells.TryGetValue(context, out var cell)) entry.Cells[context] = cell = new([]);
            var part = match.Groups[3].Value.ToLowerInvariant();
            disk.Add(new(path, context, blank, PiecePreviewCache.PublishedImage(new(part, path))));
            cells.Add((cell, part, path));
            paths.Add(path, (entryName, part, context));
        }
        var families = groups.Values.Select(g => g.Family)
            .OrderBy(g => g.Section == "unsorted").ThenBy(g => g.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        var conflicts = disk.Where(cdf => cdf.Thumbnail != null).GroupBy(cdf => cdf.Thumbnail, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).SelectMany(group => group.Select(cdf => cdf.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var eligible = disk.Select(cdf => cdf.Blank || conflicts.Contains(cdf.Path) ? cdf with { Thumbnail = null } : cdf).ToArray();
        (WearableInventoryRow[] linked, string[] missing) = ([], []);
        if (inventoryDb != null)
        {
            try { (linked, missing) = inventoryDb.Sync(eligible, compact); linkStoreError = null; }
            catch (Microsoft.Data.Sqlite.SqliteException error) { linkStoreError = error.Message; }
        }
        if (linked.Length == 0 && eligible.Length > 0)
            linked = eligible.Select(cdf => new WearableInventoryRow(cdf, compact.Find(cdf.Path, cdf.Context))).ToArray();
        var rows = linked.ToDictionary(row => row.Cdf.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var (cell, part, path) in cells)
        {
            var row = rows[path];
            cell.Parts.Add(new(part, path, row.Cdf.Blank, row.Compact));
        }
        return new(families, paths, conflicts, rows, missing);
    }
}
