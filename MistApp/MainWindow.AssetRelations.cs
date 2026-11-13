// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MistCore.Data.Assets;

namespace MistApp;

public partial class MainWindow
{
    private async void UpdateAssetRelations_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Choose extracted game files or the characters folder" };
        if (picker.ShowDialog(this) != true) return;
        var menu = (MenuItem)sender;
        menu.IsEnabled = false;
        var progress = new Progress<int>(count => StatusText.Text = $"Scanning asset relations: {count:N0} CDF files...");
        StatusText.Text = "Scanning asset relations...";
        try
        {
            var result = await Task.Run(() => AssetRelations.Default.Rebuild(picker.FolderName, progress));
            StatusText.Text = $"Asset relations updated: {result.Links:N0} links from {result.Files:N0} CDF files; {result.Failed:N0} unreadable files skipped.";
        }
        catch (Exception ex) { StatusText.Text = "Could not update asset relations: " + ex.Message; }
        finally { menu.IsEnabled = true; }
    }
}
