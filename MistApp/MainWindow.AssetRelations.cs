// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MistCore.Data.Assets;

namespace MistApp;

public partial class MainWindow
{
    private async void UpdateAssetRelations_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = UiText.Get("Shell.ChooseExtractedAssetsFolderTitle") };
        if (picker.ShowDialog(this) != true) return;
        var menu = (MenuItem)sender;
        menu.IsEnabled = false;
        var progress = new Progress<int>(count => StatusText.Text = UiText.Format("Shell.AssetRelationsScanProgressStatus", count));
        StatusText.Text = UiText.Get("Shell.AssetRelationsScanStartingStatus");
        try
        {
            var result = await Task.Run(() => AssetRelations.Default.Rebuild(picker.FolderName, progress));
            StatusText.Text = UiText.Format("Shell.AssetRelationsScanCompleteStatus", result.Links, result.Files, result.Failed);
        }
        catch (Exception ex) { StatusText.Text = UiText.Format("Shell.AssetRelationsScanFailedStatus", ex.Message); }
        finally { menu.IsEnabled = true; }
    }
}
