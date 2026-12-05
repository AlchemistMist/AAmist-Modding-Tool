// Author: AAmistAI
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MistApp.Localisation;
using MistApp.Settings;
using MistCore.Db.App;
using MistModules.Localisation;

namespace MistApp;

public partial class MainWindow
{
    private void AddSettingsMenu(AppDatabase database)
    {
        var settings = new MenuItem { Header = UiText.Get("Settings") };
        var languages = new MenuItem { Header = UiText.Get("LocalisationMenu") };
        AutomationProperties.SetAutomationId(settings, "SettingsMenu");
        AutomationProperties.SetAutomationId(languages, "OpenLocalisationSettings");
        languages.Click += (_, _) =>
        {
            try
            {
                var columns = new TranslationService(_gameDb).Languages();
                var dialog = new LocalisationWindow(database, columns) { Owner = this };
                if (dialog.ShowDialog() == true) StatusText.Text = UiText.Get("Saved");
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex)
            {
                MessageBox.Show(this, string.Format(UiText.Get("LoadFailed"), ex.Message),
                    UiText.Get("Settings"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
        settings.Items.Add(languages);
        var blender = new MenuItem { Header = UiText.Get("BlenderSettingsMenu") };
        AutomationProperties.SetAutomationId(blender, "OpenBlenderSettings");
        blender.Click += (_, _) =>
        {
            try
            {
                var dialog = new BlenderSettingsWindow(database) { Owner = this };
                if (dialog.ShowDialog() == true) StatusText.Text = UiText.Get("BlenderSettingsSaved");
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex)
            {
                MessageBox.Show(this, string.Format(UiText.Get("BlenderSettingsLoadFailed"), ex.Message),
                    UiText.Get("BlenderSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
        settings.Items.Add(blender);
        MainMenu.Items.Add(settings);
    }
}
