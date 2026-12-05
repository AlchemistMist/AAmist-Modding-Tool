// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MistApp.Equipment;

internal sealed record LiveDraftMove(string Source, string Target);
internal sealed record LiveDraftPiece(string Path, string Folder, string Entry);
internal enum LiveDraftScope { Piece, Set, Family }

internal sealed class LiveFamilyDraft
{
    private const string Root = "objects/characters/wearables/";
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly Regex FolderPattern = new(@"^(sets|cosplay|capes|loose|unsorted)/[a-z0-9][a-z0-9_]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TokenPattern = new(@"^[a-z0-9][a-z0-9_]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex StemPattern = new(@"^((?:nu|ha|el|fe|dw|wa|wb|fa|da)_[mf]_(hm|ar|gv|pt|bo|bt|cp|sh|ac|eb)_)(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex IndexPattern = new(@"^(.*?)([0-9]+)([a-z]?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly Dictionary<string, LiveDraftMove> moves = new(Paths);
    public LiveDraftMove[] Moves => moves.Values.OrderBy(move => move.Source, Paths).ToArray();

    public static LiveDraftPiece[] ReadPieces(JsonElement snapshot) =>
        snapshot.GetProperty("families").EnumerateArray().SelectMany(family =>
        {
            var folder = family.GetProperty("id").GetString()!;
            return family.GetProperty("entries").EnumerateArray().SelectMany(entry =>
            {
                var name = entry.GetProperty("name").GetString()!;
                return entry.GetProperty("cells").EnumerateObject().SelectMany(cell =>
                    cell.Value.GetProperty("parts").EnumerateArray().Select(piece =>
                        new LiveDraftPiece(piece.GetProperty("cdf").GetString()!, folder, name)));
            });
        }).ToArray();

    public void Stage(IReadOnlyList<LiveDraftPiece> pieces, LiveDraftPiece selected, LiveDraftScope scope,
        string destination, string entry)
    {
        destination = destination.Trim().Replace('\\', '/');
        entry = entry.Trim();
        if (!FolderPattern.IsMatch(destination) || !FolderPattern.IsMatch(selected.Folder) && selected.Folder != "unsorted")
            throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.UseNamedFamilyFolderError"));
        if (entry.Length > 0 && !TokenPattern.IsMatch(entry))
            throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.ValidDestinationEntryCharactersError"));
        var sourceFamily = selected.Folder.Split('/')[^1];
        var family = destination.Split('/')[^1];
        var queue = pieces.Where(piece => scope == LiveDraftScope.Piece ? Paths.Equals(piece.Path, selected.Path) :
            Paths.Equals(piece.Folder, selected.Folder) && (scope == LiveDraftScope.Family || Paths.Equals(piece.Entry, selected.Entry)))
            .Select(piece =>
            {
                var name = scope == LiveDraftScope.Family ? FamilyEntry(piece.Entry, sourceFamily, family) :
                    entry.Length == 0 ? piece.Entry : entry;
                return Destination(piece, destination, name);
            }).ToArray();
        Store(queue);
    }

    public void StageSlot(IReadOnlyList<LiveDraftPiece> pieces, LiveDraftPiece source, LiveDraftPiece destination)
    {
        if (SameSet(source, destination)) return;
        if (!FolderPattern.IsMatch(destination.Folder))
            throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.ChooseNamedWearableFolderError"));
        var context = SlotContext(source);
        if (context.Length < 3) throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.UnknownDraggedSlotError"));
        var genderSlot = context[3..];
        var from = pieces.Where(piece => SameSet(piece, source) && SlotContext(piece).EndsWith(genderSlot, StringComparison.Ordinal)).ToArray();
        var compatible = pieces.Where(piece => SameSet(piece, destination) && SlotContext(piece).EndsWith(genderSlot, StringComparison.Ordinal)).ToArray();
        if (from.GroupBy(SlotContext).Any(group => group.Count() > 1) || compatible.GroupBy(SlotContext).Any(group => group.Count() > 1))
            throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.ChooseExactMultiVariantPathsError"));
        if (compatible.Length != 0 && !FolderPattern.IsMatch(source.Folder))
            throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.SwapRequiresNamedWearableFoldersError"));
        var queue = from.Select(piece => Destination(piece, destination.Folder, destination.Entry))
            .Concat(compatible.Select(piece => Destination(piece, source.Folder, source.Entry))).ToArray();
        StageGridMoves(pieces, queue);
    }

    public void StageReorder(IReadOnlyList<LiveDraftPiece> pieces, LiveDraftPiece source, LiveDraftPiece destination)
    {
        if (!Paths.Equals(source.Folder, destination.Folder) || !FolderPattern.IsMatch(source.Folder))
            throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.ReorderWithinOneFamilyError"));
        if (SameSet(source, destination)) return;
        var sourceIndex = IndexPattern.Match(source.Entry);
        var targetIndex = IndexPattern.Match(destination.Entry);
        if (!sourceIndex.Success || !targetIndex.Success || !Paths.Equals(sourceIndex.Groups[1].Value, targetIndex.Groups[1].Value))
            throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.SamePrefixAndNumberedIndexRequired"));
        var group = pieces.Where(piece => Paths.Equals(piece.Folder, source.Folder))
            .GroupBy(piece => piece.Entry, Paths)
            .Select(set => (Set: set, Index: IndexPattern.Match(set.Key)))
            .Where(row => row.Index.Success && Paths.Equals(row.Index.Groups[1].Value, sourceIndex.Groups[1].Value))
            .OrderBy(row => row.Index.Groups[2].Value.TrimStart('0').Length)
            .ThenBy(row => row.Index.Groups[2].Value.TrimStart('0'), StringComparer.Ordinal)
            .ThenBy(row => row.Index.Groups[3].Value, Paths)
            .ThenBy(row => row.Set.Key, Paths)
            .Select(row => row.Set).ToArray();
        var order = group.ToList();
        var from = order.FindIndex(set => Paths.Equals(set.Key, source.Entry));
        var to = order.FindIndex(set => Paths.Equals(set.Key, destination.Entry));
        var selected = order[from];
        order.RemoveAt(from);
        order.Insert(to, selected);
        var queue = order.SelectMany((set, index) => Paths.Equals(set.Key, group[index].Key) ? [] :
            set.Select(piece => Destination(piece, source.Folder, group[index].Key))).ToArray();
        StageGridMoves(pieces, queue);
    }

    private static bool SameSet(LiveDraftPiece a, LiveDraftPiece b) => Paths.Equals(a.Folder, b.Folder) && Paths.Equals(a.Entry, b.Entry);
    private static string SlotContext(LiveDraftPiece piece)
    {
        var context = StemPattern.Match(Path.GetFileNameWithoutExtension(piece.Path)).Groups[1].Value.ToLowerInvariant().Replace("_bt_", "_bo_");
        return context.StartsWith("wb_", StringComparison.Ordinal) ? "wa_" + context[3..] : context;
    }

    private void StageGridMoves(IReadOnlyList<LiveDraftPiece> pieces, LiveDraftMove[] queue)
    {
        var sources = queue.Select(move => move.Source).ToHashSet(Paths);
        var targets = queue.Select(move => move.Target).ToHashSet(Paths);
        if (targets.Count != queue.Length || pieces.Any(piece => targets.Contains(piece.Path) && !sources.Contains(piece.Path)))
            throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.DestinationOccupiedError"));
        if (moves.Values.Any(move => sources.Contains(move.Source) || sources.Contains(move.Target) ||
                                     targets.Contains(move.Source) || targets.Contains(move.Target)))
            throw new InvalidOperationException(UiText.Get("Equipment.FamilyDraft.SelectedPiecesHaveExistingDraftMove"));
        Store(queue);
    }

    private static LiveDraftMove Destination(LiveDraftPiece piece, string destination, string name)
    {
        var stem = StemPattern.Match(Path.GetFileNameWithoutExtension(piece.Path));
        if (!stem.Success || !TokenPattern.IsMatch(name)) throw new InvalidOperationException(UiText.Format("Equipment.FamilyDraft.CannotStageAssetFilenameError", piece.Path));
        var slot = stem.Groups[2].Value.ToLowerInvariant();
        var directory = Paths.Equals(destination, piece.Folder) ? piece.Path[..piece.Path.LastIndexOf('/')] :
            Root + destination + (destination.StartsWith("sets/", StringComparison.OrdinalIgnoreCase) ? "/" + (slot == "bt" ? "bo" : slot) : "");
        return new(piece.Path, directory + "/" + stem.Groups[1].Value + name + Path.GetExtension(piece.Path));
    }

    private void Store(LiveDraftMove[] queue)
    {
        foreach (var move in queue)
        {
            if (move.Source == move.Target) moves.Remove(move.Source);
            else moves[move.Source] = move;
        }
    }

    private static string FamilyEntry(string value, string before, string after)
    {
        if (Paths.Equals(before, after)) return value;
        if (value.StartsWith(before, StringComparison.OrdinalIgnoreCase))
        {
            var suffix = value[before.Length..];
            if (suffix.Length == 0 || Regex.IsMatch(suffix, @"^[0-9]+[a-z]?$", RegexOptions.IgnoreCase))
                return after + suffix;
        }
        // A folder can contain differently named entries. Do not guess a
        // replacement stem for those when the user asked for a folder move.
        return value;
    }

    public void Remove(string source) => moves.Remove(source);
    public void Reset() => moves.Clear();
}
