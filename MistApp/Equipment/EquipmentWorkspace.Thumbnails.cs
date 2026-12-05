// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
using System.Windows;
using MistCore.Blender;
using MistModules.Items.Services;
using MistUi.Blender;

namespace MistApp.Equipment;

public sealed partial class EquipmentWorkspace
{
    private static string WeaponCache => Path.Combine(EquipmentCacheRoot, "images", "weapons");
    private WeaponAssetWindow? weaponWindow;
    private bool cleaningThumbnails;

    internal void OpenWeaponAssetManager(Window? owner)
    {
        if (closing) return;
        AttachMainWindow(owner);
        if (weaponWindow is { } existing)
        {
            existing.WindowState = WindowState.Normal; existing.Activate();
            return;
        }
        var interrupted = EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir);
        if (interrupted is not null)
            throw new InvalidOperationException(UiText.Format("Equipment.Manager.RecoverBeforeOpeningEquipmentError", interrupted));
        blenderSessions ??= new BlenderSessionPool();
        var preferred = BlenderExecutablePicker.PreferredPath;
        var executable = blenderExecutable ?? (BlenderRuntime.IsExecutablePath(preferred)
            ? preferred : BlenderRuntime.FindInstalledExecutable());
        var window = new WeaponAssetWindow(this, BootPaths.GameAssetsDir, EquipmentCacheRoot,
            new ItemService(gameDb).ReadItemModelLinks, blenderSessions, executable);
        weaponWindow = window;
        window.Closed += (_, _) => weaponWindow = null;
        window.Show();
    }

    internal void GenerateWeaponThumbnails() => Generate(ThumbnailKind.Weapon);
    internal void CancelThumbnailGeneration() => renderer?.Cancel();

    private JsonElement WeaponRenderCatalogue(bool requireLinks = false)
    {
        var interrupted = EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir);
        if (interrupted is not null) throw new InvalidOperationException(UiText.Format("Equipment.Thumbnails.RecoverBeforeReadingModelsError", interrupted));
        var links = gameDb.IsOpen || requireLinks ? new ItemService(gameDb).ReadItemModelLinks() : [];
        var assets = WeaponAssetCatalogue.Scan(BootPaths.GameAssetsDir, links);
        return JsonSerializer.SerializeToElement(WeaponAssetCatalogue.RenderCatalogue(assets,
            requireLinks ? WeaponThumbnailPoses.Defaults : WeaponThumbnailPoses.Load(Path.Combine(EquipmentCacheRoot, "weapon-thumbnail-poses.json"))));
    }

    private void ReportThumbnailStatus(string message)
    {
        status.Text = message;
        weaponWindow?.Report(message);
    }

    internal async void CleanUnusedThumbnails()
    {
        if (closing || IsBusy) { ReportThumbnailStatus(UiText.Get("Equipment.Thumbnails.WaitForCurrentEquipmentOperation")); return; }
        cleaningThumbnails = true;
        ReportThumbnailStatus(UiText.Get("Equipment.Thumbnails.CheckUnusedImagesStatus"));
        try
        {
            var removed = await Task.Run(() =>
            {
                var interrupted = EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir);
                if (interrupted is not null) throw new InvalidOperationException(UiText.Format("Equipment.Thumbnails.RecoverBeforeCleaningImagesError", interrupted));
                var pieces = Path.Combine(EquipmentCacheRoot, "images", "pieces");
                var count = 0;
                if (Directory.Exists(WeaponCache))
                {
                    var weapons = WeaponRenderCatalogue(requireLinks: true);
                    count += WeaponThumbnailCache.Prune(WeaponCache, weapons, armour: false);
                }
                if (Directory.Exists(pieces))
                {
                    using var live = new LiveWearableCatalogue(BootPaths.GameAssetsDir, EquipmentCacheRoot, gameDb, BootPaths.AppDatabase).Snapshot();
                    var armour = JsonSerializer.SerializeToElement(PiecePreviewCache.Catalogue(live.RootElement, publishByCdf: true));
                    count += WeaponThumbnailCache.Prune(pieces, armour, armour: true);
                }
                return count + WeaponThumbnailCache.PruneUnreferencedEquipmentImages(EquipmentCacheRoot);
            });
            foreach (var preview in setPreviews) preview.RefreshPieceCache();
            weaponWindow?.RefreshThumbnails();
            ReportThumbnailStatus(UiText.Format("Equipment.Thumbnails.RemovedUnusedImagesStatus", removed));
        }
        catch (Exception ex) { ReportThumbnailStatus(UiText.Format("Equipment.Thumbnails.CleanupStoppedError", ex.Message)); }
        finally { cleaningThumbnails = false; }
    }
}
