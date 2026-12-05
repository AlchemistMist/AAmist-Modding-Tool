// Author: AAmistAI
using System.IO;
using System.Text.Json;

namespace MistApp.Equipment;

internal sealed record FamilyDraftReviewEntry(
    string Source, string Target, string Status, long? PrimaryAssetId, long[] SecondaryAssetIds)
{
    public IEnumerable<long> AssetIds => PrimaryAssetId is { } primary ? SecondaryAssetIds.Prepend(primary) : SecondaryAssetIds;
}

internal static class FamilyDraftReviewExport
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static async Task<string> SaveAsync(string appDatabase, PreparedEquipmentApply result, FamilyDraftReviewEntry[] moves)
    {
        var review = result.Review;
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(appDatabase))!, "equipment", "family-draft-reviews");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"family-draft-{Guid.Parse(review.PlanId):N}.json");
        var export = new
        {
            kind = "mist-family-draft-review",
            readOnly = true,
            reviewedUtc = DateTimeOffset.UtcNow,
            review.PlanId,
            review.SourceRevision,
            review.GameRoot,
            review.CompactPath,
            stagedMoves = moves,
            review.Changes,
            review.Blockers,
            result.Warnings
        };
        // This is a shareable snapshot, not the executor's temporary plan.
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        await JsonSerializer.SerializeAsync(file, export, Json);
        return path;
    }
}
