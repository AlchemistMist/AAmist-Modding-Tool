// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Windows;

namespace MistApp.Equipment;

public sealed partial class EquipmentWorkspace
{
    private bool applyingAssets;
    private bool reportingAssetProgress;
    private readonly EquipmentApplyService assetApply = new();

    private void CloseAssetViews()
    {
        if (store?.HasUnsavedChanges == true || sheet?.HasUnsavedChanges == true)
            throw new InvalidOperationException(UiText.Get("Equipment.Apply.SaveOrResetEquipmentChangesError"));
        if (blenderStartup is { IsCompleted: false })
            throw new InvalidOperationException(UiText.Get("Equipment.Apply.WaitForBlenderStartupError"));
        if (textureReviews.Count > 0)
            throw new InvalidOperationException(UiText.Get("Equipment.Apply.CloseTextureReviewWindowsError"));
        sheet?.Close();
        if (sheet != null) throw new InvalidOperationException(UiText.Get("Equipment.Apply.CloseEquipmentSheetError"));
        foreach (var preview in setPreviews.ToArray()) preview.Close();
        if (setPreviews.Count > 0) throw new InvalidOperationException(UiText.Get("Equipment.Apply.CloseSetPreviewsError"));
        viewer?.Close();
        blenderSessions?.Dispose();
        blenderSessions = null;
        blenderStartup = null;
    }

    private void DiscardAssetStore()
    {
        host?.Dispose();
        host = null;
        store = null;
    }

    private async void RecoverGameAssets()
    {
        if (IsBusy) { status.Text = UiText.Get("Equipment.AssetRecovery.WaitForPendingWorkStatus"); return; }
        try
        {
            var directory = EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir);
            if (directory == null) { status.Text = UiText.Get("Equipment.AssetRecovery.NoInterruptedOperationStatus"); return; }
            using var journal = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "journal.json")));
            if (!journal.RootElement.TryGetProperty("kind", out var kind) || kind.GetString() != "equipment-apply-v2")
                throw new InvalidOperationException(UiText.Format("Equipment.AssetRecovery.EarlierToolJournalError", directory));
            AttachMainWindow();
            CloseAssetViews();
            if (MessageBox.Show(UiText.Format("Equipment.AssetRecovery.RestoreInterruptedApplyConfirmation", directory),
                UiText.Get("Equipment.Manager.RecoverInterruptedApplyButton"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            applyingAssets = true;
            IsEnabled = false;
            if (mainWindow != null) mainWindow.IsEnabled = false;
            status.Text = UiText.Get("Equipment.AssetRecovery.VerificationInProgressStatus");
            reportingAssetProgress = true;
            await assetApply.RecoverAsync(directory);
            reportingAssetProgress = false;
            DiscardAssetStore();
            if (EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir) == null)
                EquipmentDatabase.RemoveRetiredSorterTables(BootPaths.AppDatabase);
            status.Text = UiText.Format("Equipment.AssetRecovery.RestoredWithBackupStatus", directory);
        }
        catch (Exception error)
        {
            if (mainWindow != null) mainWindow.IsEnabled = true;
            status.Text = error.Message;
            MessageBox.Show(error.Message, UiText.Get("Equipment.AssetRecovery.ErrorDialogTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            applyingAssets = false;
            reportingAssetProgress = false;
            IsEnabled = true;
            if (mainWindow != null) mainWindow.IsEnabled = true;
        }
    }
}
