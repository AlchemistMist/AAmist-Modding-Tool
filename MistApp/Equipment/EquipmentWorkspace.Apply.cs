// Author: AAmistAI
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
            throw new InvalidOperationException("Save or reset unsaved equipment changes before Apply.");
        if (blenderStartup is { IsCompleted: false })
            throw new InvalidOperationException("Wait for the Blender preview service to finish starting.");
        if (textureReviews.Count > 0)
            throw new InvalidOperationException("Close texture review windows before Apply. Their pending saves must finish before preparing a read-only plan.");
        sheet?.Close();
        if (sheet != null) throw new InvalidOperationException("Close the equipment sheet before Apply.");
        foreach (var preview in setPreviews.ToArray()) preview.Close();
        if (setPreviews.Count > 0) throw new InvalidOperationException("Close the set previews before Apply.");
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

    private async void ApplyGameAssets()
    {
        if (IsBusy) { status.Text = "Wait for pending work before Apply."; return; }
        var executionStarted = false;
        try
        {
            var interrupted = EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir);
            if (interrupted != null) throw new InvalidOperationException("Recover the interrupted operation first: " + interrupted);
            if (store == null) throw new InvalidOperationException("Open a set preview and save your sorting plan before Apply.");
            AttachMainWindow();
            CloseAssetViews();
            var source = store!;
            var request = source.CaptureApplyRequest(gameDb.FilePath, BootPaths.AppDatabase);
            applyingAssets = true;
            IsEnabled = false;
            status.Text = "Preparing the full Apply review. Checking assets, all consumers and both databases. Nothing is being applied.";
            reportingAssetProgress = true;
            var prepared = await assetApply.PrepareAsync(request);
            reportingAssetProgress = false;
            status.Text = "Review the planned changes. No game assets or databases have changed.";
            var review = new EquipmentApplyReviewWindow(prepared.Review, async () =>
            {
                if (source.Revision != prepared.Review.SourceRevision || source.HasUnsavedChanges)
                    return new[] { "Sorter data changed. Generate a fresh review." };
                return await assetApply.ValidateAsync(prepared);
            });
            if (mainWindow != null) review.Owner = mainWindow;
            if (review.ShowDialog() != true)
            {
                status.Text = "Apply cancelled. Game assets and databases were not changed. Reopen a preview to continue sorting.";
                return;
            }
            executionStarted = true;
            status.Text = "Applying the reviewed plan. Backups and recovery journal are being kept. Wait for completion.";
            if (mainWindow != null) mainWindow.IsEnabled = false;
            reportingAssetProgress = true;
            var backup = await assetApply.ApplyAsync(prepared);
            reportingAssetProgress = false;
            DiscardAssetStore();
            status.Text = "Apply completed and verified. Reopen the viewer or preview to load the new paths. Backups: " + backup;
            if (mainWindow != null) mainWindow.IsEnabled = true;
            MessageBox.Show("The reviewed changes were applied and verified.\n\nReopen the viewer or preview to load the new paths.\n\nBackups: " + backup,
                "Apply completed", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception error)
        {
            if (mainWindow != null) mainWindow.IsEnabled = true;
            if (executionStarted) DiscardAssetStore();
            status.Text = error.Message;
            MessageBox.Show(error.Message, "Apply to game assets", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            applyingAssets = false;
            reportingAssetProgress = false;
            IsEnabled = true;
            if (mainWindow != null) mainWindow.IsEnabled = true;
        }
    }

    private async void RecoverGameAssets()
    {
        if (IsBusy) { status.Text = "Wait for pending work before recovery."; return; }
        try
        {
            var directory = EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir);
            if (directory == null) { status.Text = "No interrupted asset operation needs recovery."; return; }
            using var journal = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "journal.json")));
            if (!journal.RootElement.TryGetProperty("kind", out var kind) || kind.GetString() != "equipment-apply-v2")
                throw new InvalidOperationException("This journal belongs to an earlier setup tool. Use that tool's recovery command: " + directory);
            AttachMainWindow();
            CloseAssetViews();
            if (MessageBox.Show("Restore the files and saved data changed by this interrupted Apply?\n\nLater conflicting edits will block recovery rather than be overwritten.\n\n" + directory,
                "Recover interrupted Apply", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            applyingAssets = true;
            IsEnabled = false;
            if (mainWindow != null) mainWindow.IsEnabled = false;
            status.Text = "Recovering the interrupted Apply. Wait for the file and DB verification to finish.";
            reportingAssetProgress = true;
            await assetApply.RecoverAsync(directory);
            reportingAssetProgress = false;
            DiscardAssetStore();
            status.Text = "Interrupted Apply rolled back and verified. Reopen a preview to continue. Backups: " + directory;
        }
        catch (Exception error)
        {
            if (mainWindow != null) mainWindow.IsEnabled = true;
            status.Text = error.Message;
            MessageBox.Show(error.Message, "Asset recovery", MessageBoxButton.OK, MessageBoxImage.Error);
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
