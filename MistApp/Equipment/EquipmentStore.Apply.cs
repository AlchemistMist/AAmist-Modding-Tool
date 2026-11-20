// Author: AAmistAI
using System.Text.Json;

namespace MistApp.Equipment;

public sealed partial class EquipmentStore
{
    public string CaptureApplyRequest(string compactPath, string appDatabasePath)
    {
        lock (sessionGate)
        {
            if (HasUnsavedChanges || IsSessionBusy)
                throw new InvalidOperationException("Save changes and wait for pending edits before Apply.");
            EquipmentAssetPlanning.Validate(Rows, BaselineRows, SourceIndex);
            return JsonSerializer.Serialize(new
            {
                root = GameRoot,
                compact = compactPath,
                appDatabase = appDatabasePath,
                revision = Revision,
                assets = AssetPlan(),
                owners = ChrOwnershipPlans(),
                rows = Rows
            });
        }
    }
}
