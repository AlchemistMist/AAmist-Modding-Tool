// Author: AAmistAI
using MistCore.Localisation;

namespace MistApp.Equipment;

public sealed partial class EquipmentStore
{
    public string CaptureApplyRequest(string compactPath, string appDatabasePath) =>
        throw new NotSupportedException(UiText.Get("Equipment.Sorter.RetiredError"));
}
