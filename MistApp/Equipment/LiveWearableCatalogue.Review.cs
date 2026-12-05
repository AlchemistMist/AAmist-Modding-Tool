// Author: AAmistAI
using MistCore.Localisation;
using System.IO;

namespace MistApp.Equipment;

public sealed partial class LiveWearableCatalogue
{
    private Task<WearableDependencyIndex>? dependencyScan;
    private CancellationTokenSource? dependencyCancellation;
    private string? linkStoreError;

    private void InvalidateDependencies()
    {
        InvalidateAffixes();
        dependencyCancellation?.Cancel();
        dependencyCancellation?.Dispose();
        dependencyCancellation = null;
        dependencyScan = null;
    }

    internal Task<WearableDependencyIndex> Dependencies()
    {
        lock (gate)
        {
            if (dependencyScan is { IsCanceled: false, IsFaulted: false }) return dependencyScan;
            dependencyCancellation?.Dispose();
            dependencyCancellation = new();
            var token = dependencyCancellation.Token;
            return dependencyScan = Task.Run(() => WearableDependencyIndex.Build(GameRoot, database, token), token);
        }
    }

    internal void StopDependencyScan() { lock (gate) InvalidateDependencies(); }

    internal (WearableFinding[] Findings, string Note) CompactReview(bool includeLinked)
    {
        lock (gate)
        {
            inventory ??= Scan();
            var missing = compact.Paths.Keys.Concat(inventory.Missing)
                .Where(path => !inventory.Rows.ContainsKey(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var missingNames = missing.ToLookup(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
            var findings = new List<WearableFinding>();
            foreach (var row in inventory.Rows.Values)
            {
                var cdf = row.Cdf;
                var link = row.Compact;
                var status = link.Status;
                var notes = new List<string>();
                var hold = false;
                if (cdf.Blank) notes.Add(UiText.Get("Equipment.WearableReview.BlankCdfReservedWarning"));
                if (cdf.Context.Length == 0) { notes.Add(UiText.Get("Equipment.WearableReview.UnrecognizedCdfContextWarning")); hold = true; }
                if (inventory.ThumbnailConflicts.Contains(cdf.Path)) { notes.Add(UiText.Get("Equipment.WearableReview.ConflictingThumbnailNameWarning")); hold = true; }
                if (status == "unlinked")
                {
                    var possible = missingNames[Path.GetFileName(cdf.Path)].ToArray();
                    if (possible.Length > 0)
                    {
                        status = "Possible move";
                        notes.Add(UiText.Get("Equipment.WearableReview.PossibleMoveFilenameEvidence"));
                        notes.AddRange(possible);
                    }
                    else notes.Add(UiText.Get("Equipment.WearableReview.NoExactCompactPathMatchEvidence"));
                }
                if (link.Status == "needs review") notes.Add(UiText.Get("Equipment.WearableReview.ReviewExactCurrentCompactCandidatesHint"));
                if (link.Status == "path reused") notes.Add(UiText.Get("Equipment.WearableReview.PathReuseRequiresCurrentIdConfirmation"));
                if (cdf.Thumbnail != null) notes.Add(UiText.Format("Equipment.WearableReview.ThumbnailNameEvidence", cdf.Thumbnail));
                if (includeLinked || link.Status != "linked" || hold)
                    findings.Add(new(cdf.Path, status, string.Join(Environment.NewLine, notes), link));
            }
            foreach (var path in missing)
            {
                var rows = compact.Paths.TryGetValue(path, out var matching) ? matching : [];
                findings.Add(new(path, "Missing on disk", rows.Length > 0
                    ? UiText.Get("Equipment.WearableReview.CompactStillReferencesMissingFileEvidence")
                    : UiText.Get("Equipment.WearableReview.PreviouslySeenFileHistoryEvidence"),
                    new("missing file", null, [], rows)));
            }
            var note = compact.Available
                ? UiText.Get("Equipment.WearableReview.LiveFilesAndReadOnlyCompactHint")
                : UiText.Get("Equipment.WearableReview.UnavailableCompactNoMissingLinksHint");
            if (linkStoreError != null) note += UiText.Format("Equipment.WearableReview.AppLinkStoreUnavailableHint", linkStoreError);
            return (findings.OrderBy(f => f.Status == "linked").ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray(), note);
        }
    }

    internal void SetCompactRole(string path, long? assetId, bool primary)
    {
        lock (gate)
        {
            if (inventoryDb == null) throw new InvalidOperationException(UiText.Get("Equipment.WearableReview.AppDatabaseUnavailableError"));
            inventory ??= Scan();
            if (!inventory.Rows.ContainsKey(path) || !File.Exists(Path.Combine(GameRoot, path)))
                throw new InvalidOperationException(UiText.Get("Equipment.WearableReview.CdfNoLongerOnDiskError"));
            compact.Refresh();
            if (!compact.Paths.TryGetValue(path, out var candidates) || assetId.HasValue && !candidates.Any(row => row.Id == assetId))
                throw new InvalidOperationException(UiText.Get("Equipment.WearableReview.CompactIdDoesNotPointToCdfError"));
            if (assetId.HasValue) inventoryDb.SetRole(path, assetId.Value, primary);
            else inventoryDb.ResetRoles(path);
            inventory = Scan();
            revision++;
            raceData.Clear();
            fullData = null;
        }
    }

    internal bool IsBlankCdf(string path)
    {
        lock (gate)
        {
            inventory ??= Scan();
            return inventory.Rows.TryGetValue(path, out var row) && row.Cdf.Blank;
        }
    }

    internal bool HasPreviewableCdf(string path)
    {
        lock (gate)
        {
            inventory ??= Scan();
            return inventory.Rows.TryGetValue(path, out var row) && !row.Cdf.Blank;
        }
    }

    internal LiveDraftPiece[] DraftPieces(string expectedRevision)
    {
        lock (gate)
        {
            if (!string.Equals(revision.ToString(), expectedRevision, StringComparison.Ordinal))
                throw new InvalidOperationException(UiText.Get("Equipment.WearableReview.WearableListChangedDuringDraftEdit"));
            using var snapshot = Snapshot();
            return LiveFamilyDraft.ReadPieces(snapshot.RootElement);
        }
    }
}
