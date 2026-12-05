// Author: AAmistAI
namespace MistApp.Equipment;

internal sealed record WearableBrowserRace(string Code, string Name);
internal sealed record WearableBrowserPiece(string Part, string Path, string Context, bool Blank, WearableCompactLink Compact)
{
    public EquipmentComment? Comment { get; init; }
    public string Slot => Part == "bt" ? "bo" : Part;
    public string Race => Context[..^2];
    public string Gender => Context[^1..];
}
internal sealed record WearableBrowserEntry(string Id, string Name, string FolderId, string Folder, string Section, WearableBrowserPiece[] Pieces)
{
    public EquipmentComment[] Comments { get; init; } = [];
    public string Label => Folder == Name ? Name : $"{Folder} / {Name}";
}
internal sealed record WearableBrowserSnapshot(string Revision, WearableBrowserRace[] Races, WearableBrowserEntry[] Entries);
internal sealed record WearableGridRow(WearableBrowserEntry Set, WearableBrowserRace Race, bool ShowRace);

public sealed partial class LiveWearableCatalogue
{
    internal WearableBrowserSnapshot BrowserSnapshot()
    {
        WearableComments comments;
        try { comments = WearableComments.Read(_annotationDatabase); }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { comments = new(); }
        lock (gate)
        {
            inventory ??= Scan();
            return new(revision.ToString(), Races.Select(r => new WearableBrowserRace(r.Code, r.Name)).ToArray(),
                inventory.Families.SelectMany(f => f.Entries.Select(e => new WearableBrowserEntry(e.Id, e.Name, f.Id, f.Name, f.Section,
                    e.Cells.SelectMany(c => c.Value.Parts.Select(p => new WearableBrowserPiece(p.Part, p.Cdf, c.Key, p.Blank,
                        inventory.Rows[p.Cdf].Compact) { Comment = comments.Piece(p.Cdf, c.Key[^1..]) })).ToArray())
                    { Comments = comments.Family(e.Id, e.Cells.SelectMany(c => c.Value.Parts.Select(p => p.Cdf))) })).ToArray());
        }
    }
}
