// Author: AAmistAI
using System.Windows;
using MistApp.Localisation;
using MistCore.Blender;
using MistCore.Db.App;
using MistUi.Blender;

namespace MistApp.Settings;

public partial class BlenderSettingsWindow : Window
{
    private readonly AppDatabase _database;

    internal BlenderSettingsWindow(AppDatabase database)
    {
        _database = database;
        InitializeComponent();
        ExecutablePath.Text = BlenderPreferences.ReadExecutable(database);
        Workers.ItemsSource = BlenderPreferences.WorkerChoices;
        Workers.SelectedItem = BlenderPreferences.ReadWorkers(database);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (BlenderExecutablePicker.Browse(this) is { } path)
            ExecutablePath.Text = path;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var path = ExecutablePath.Text.Trim();
        if (path.Length > 0 && !BlenderRuntime.IsExecutablePath(path))
        {
            MessageBox.Show(this, UiText.Get("BlenderExecutableInvalid"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            ExecutablePath.Focus();
            return;
        }

        try
        {
            BlenderPreferences.SaveWorkers(_database, (int)Workers.SelectedItem);
            _database.WriteMeta(BlenderPreferences.ExecutableKey, path);
            DialogResult = true;
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            MessageBox.Show(this, string.Format(UiText.Get("BlenderSettingsSaveFailed"), ex.Message),
                Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
