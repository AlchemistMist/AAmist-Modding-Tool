// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Xml;

namespace MistApp.Equipment;

internal sealed record WearableAffixMatch(WearableBrowserEntry Set, WearableBrowserPiece Piece, string Chr,
    string[] OriginalNames, string[] Affixes);
internal sealed record WearableAffixOption(string Name, string[] Slots);

internal sealed class WearableAffixIndex
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private readonly ILookup<string, WearableAffixMatch> _byCdf;
    private readonly ILookup<string, WearableAffixMatch> _byAffix;
    internal IReadOnlyList<WearableAffixOption> AvailableAffixes { get; }

    private WearableAffixIndex(IEnumerable<WearableAffixMatch> rows)
    {
        var indexed = rows.ToArray();
        _byCdf = indexed.ToLookup(row => row.Piece.Path, Names);
        _byAffix = indexed.SelectMany(row => row.Affixes.Select(affix => (affix, row)))
            .ToLookup(pair => pair.affix, pair => pair.row, Names);
        AvailableAffixes = _byAffix.OrderBy(group => group.Key, Names)
            .Select(group => new WearableAffixOption(group.Key, group.Select(row => row.Piece.Slot).Distinct(Names).ToArray()))
            .ToArray();
    }

    internal static WearableAffixIndex Build(string gameRoot, IEnumerable<WearableBrowserEntry> sets,
        ChrOriginalNames originals, CancellationToken cancel)
    {
        var readChrs = WearableDependencyIndex.ChrReferenceLookup(gameRoot);
        var chrData = new Dictionary<string, (string[] Names, string[] Affixes)>(Names);
        var rows = new List<WearableAffixMatch>();
        foreach (var set in sets)
        foreach (var piece in set.Pieces)
        {
            cancel.ThrowIfCancellationRequested();
            if (piece.Blank) continue;
            string[] files;
            try { files = readChrs(piece.Path); }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { continue; }
            foreach (var chr in files)
            {
                if (!chrData.TryGetValue(chr, out var source))
                {
                    var originalsForChr = originals.Get(Path.Combine(gameRoot, chr));
                    chrData[chr] = source = (originalsForChr, ChrOriginalNames.Affixes(string.Join(' ', originalsForChr)));
                }
                if (source.Affixes.Length > 0) rows.Add(new(set, piece, chr, source.Names, source.Affixes));
            }
        }
        cancel.ThrowIfCancellationRequested();
        return new(rows);
    }

    internal string[][] AffixesFor(string cdf) => _byCdf[cdf].Select(row => row.Affixes).ToArray();

    internal WearableAffixMatch[] Search(IEnumerable<string[]> requested, bool exact, string? race,
        string? gender = null, string[]? filters = null)
    {
        var query = requested.Where(group => group.Length > 0).Select(group => group.ToHashSet(Names)).ToArray();
        var checkedAffixes = (filters ?? []).ToHashSet(Names);
        var filterOnly = query.Length == 0;
        var terms = filterOnly ? checkedAffixes : query.SelectMany(group => group).ToHashSet(Names);
        return terms.SelectMany(affix => _byAffix[affix]).Distinct()
            .Where(row => (race is null || Names.Equals(row.Piece.Race, race))
                && (gender is null || Names.Equals(row.Piece.Gender, gender))
                && (filterOnly || checkedAffixes.Count == 0 || checkedAffixes.Overlaps(row.Affixes))
                && (!exact || (filterOnly ? terms.SetEquals(row.Affixes) : query.Any(group => group.SetEquals(row.Affixes)))))
            .OrderByDescending(row => row.Affixes.Count(terms.Contains))
            .ThenBy(row => row.Set.Name, Names).ThenBy(row => row.Piece.Path, Names).ThenBy(row => row.Chr, Names).ToArray();
    }
}

public sealed partial class LiveWearableCatalogue
{
    private readonly ChrOriginalNames _originalNames = new();
    private readonly Lazy<Func<string, string[]>> _chrLinks = new(() => WearableDependencyIndex.ChrReferenceLookup(gameRoot));
    private CancellationTokenSource? _affixCancel;
    private Task<WearableAffixIndex>? _affixIndex;
    private string? _affixRevision;

    internal string[] OriginalChrNames(string relative)
    {
        if (!Path.GetExtension(relative).Equals(".chr", StringComparison.OrdinalIgnoreCase)) return [];
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(GameRoot));
        var full = Path.GetFullPath(Path.Combine(root, relative));
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? _originalNames.Get(full) : [];
    }

    internal string[] OriginalNamesForCdf(string cdf, string mainChr)
    {
        var names = OriginalChrNames(mainChr).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var chr in _chrLinks.Value(cdf))
                if (!string.Equals(chr, mainChr, StringComparison.OrdinalIgnoreCase)) names.UnionWith(OriginalChrNames(chr));
        }
        catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return names.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal Task<WearableAffixIndex> Affixes(WearableBrowserSnapshot snapshot)
    {
        lock (gate)
        {
            if (snapshot.Revision != revision.ToString()) throw new InvalidOperationException(UiText.Get("Equipment.AffixFilters.WearableListChangedDuringSearchError"));
            if (_affixRevision == snapshot.Revision && _affixIndex is { IsCanceled: false, IsFaulted: false }) return _affixIndex;
            InvalidateAffixes();
            _affixRevision = snapshot.Revision;
            _affixCancel = new();
            var token = _affixCancel.Token;
            return _affixIndex = Task.Run(() => WearableAffixIndex.Build(GameRoot, snapshot.Entries, _originalNames, token), token);
        }
    }

    private void InvalidateAffixes()
    {
        _affixCancel?.Cancel(); _affixCancel?.Dispose();
        _affixCancel = null; _affixIndex = null; _affixRevision = null;
    }
}
