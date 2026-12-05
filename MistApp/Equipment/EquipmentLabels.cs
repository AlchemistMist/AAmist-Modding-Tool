// Author: AAmistAI
using MistCore.Localisation;

namespace MistApp.Equipment;

/// <summary>Displays translated labels without changing database, report or protocol values.</summary>
internal static class EquipmentLabels
{
    internal static string CompactStatus(string status) => status switch
    {
        "unavailable" => UiText.Get("Equipment.CompactStatus.Unavailable"),
        "unlinked" => UiText.Get("Equipment.CompactStatus.Unlinked"),
        "linked" => UiText.Get("Equipment.CompactStatus.Linked"),
        "needs review" => UiText.Get("Equipment.CompactStatus.RequiresReview"),
        "path reused" => UiText.Get("Equipment.CompactStatus.ReusedPath"),
        "missing file" => UiText.Get("Equipment.CompactStatus.MissingFile"),
        "Possible move" => UiText.Get("Equipment.CompactStatus.PossibleMove"),
        "Missing on disk" => UiText.Get("Equipment.CompactStatus.MissingOnDisk"),
        _ => status,
    };

    internal static string DependencyFinding(string status) => status switch
    {
        "Uses matching asset" => UiText.Get("Equipment.DependencyFinding.UsesMatchingAsset"),
        "Matching file" => UiText.Get("Equipment.DependencyFinding.MatchingFile"),
        "Usage unresolved" => UiText.Get("Equipment.DependencyFinding.UsageUnresolved"),
        "Only referenced by an untraced chain" => UiText.Get("Equipment.DependencyFinding.OnlyReferencedByUntracedChain"),
        "No known incoming reference" => UiText.Get("Equipment.DependencyFinding.NoKnownIncomingReference"),
        _ when status.StartsWith("Unresolved ", StringComparison.Ordinal) =>
            UiText.Format("Equipment.DependencyFinding.UnresolvedKind", DependencyKind(status[11..])),
        _ => CompactStatus(status),
    };

    internal static string DependencyKind(string kind) => kind switch
    {
        "Compact path" => UiText.Get("Equipment.DependencyKind.CompactPath"),
        "CDF model" => UiText.Get("Equipment.DependencyKind.CdfModel"),
        "CDF attachment" => UiText.Get("Equipment.DependencyKind.CdfAttachment"),
        "CDF material override" => UiText.Get("Equipment.DependencyKind.CdfMaterialOverride"),
        "Attachment material override" => UiText.Get("Equipment.DependencyKind.AttachmentMaterialOverride"),
        "Engine map" => UiText.Get("Equipment.DependencyKind.EngineMap"),
        "Texture map" => UiText.Get("Equipment.DependencyKind.TextureMap"),
        "Embedded model material" => UiText.Get("Equipment.DependencyKind.EmbeddedModelMaterial"),
        "Model LOD companion" => UiText.Get("Equipment.DependencyKind.ModelLodCompanion"),
        "Loose file reference" => UiText.Get("Equipment.DependencyKind.LooseFileReference"),
        _ => kind,
    };
}
