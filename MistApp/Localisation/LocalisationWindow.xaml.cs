// Author: AAmistAI
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MistCore.Db.App;
using MistCore.Db.Game;

namespace MistApp.Localisation;

public partial class LocalisationWindow : Window
{
    private readonly AppDatabase _database;
    private readonly LanguagePreferences _saved;
    private bool _ready;

    internal LocalisationWindow(AppDatabase database, IReadOnlyList<string> gameColumns)
    {
        _database = database;
        _saved = LanguagePreferences.Read(database);
        InitializeComponent();

        InterfacePicker.ItemsSource = LanguagePreferences.InterfaceLanguages.Select(ToChoice).ToArray();
        InterfacePicker.SelectedValue = _saved.Interface;
        GamePicker.ItemsSource = gameColumns.Select(ToChoice).ToArray();
        GamePicker.SelectedValue = _saved.Game;
        GamePicker.IsEnabled = gameColumns.Count > 0;
        BasePicker.ItemsSource = GamePicker.ItemsSource;
        BasePicker.SelectedValue = _saved.Base;
        BaseLanguageLockButton.IsEnabled = gameColumns.Count > 0;
        UnavailableNote.Visibility = GamePicker.IsEnabled ? Visibility.Collapsed : Visibility.Visible;
        _ready = true;
        SaveButton.IsEnabled = false;
    }

    internal static LanguageChoice ToChoice(string code)
    {
        var culture = CultureInfo.GetCultureInfo(code == "ind" ? "id" : code.Replace('_', '-'));
        return new(code, culture.NativeName);
    }

    private LanguagePreferences Selected => new(
        InterfacePicker.SelectedValue as string ?? _saved.Interface,
        GamePicker.SelectedValue as string ?? _saved.Game,
        BasePicker.SelectedValue as string ?? _saved.Base);

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) SaveButton.IsEnabled = Selected != _saved;
    }

    private void BaseLanguageLock_Click(object sender, RoutedEventArgs e)
    {
        if (!BaseLanguageLockButton.IsEnabled) return;

        if (BasePicker.IsEnabled)
        {
            BasePicker.IsEnabled = false;
            BaseLanguageLockButton.Content = UiText.Get("UnlockCompactBaseLanguageButton");
            return;
        }

        var confirmation = MessageBox.Show(this, UiText.Get("ConfirmCompactBaseLanguageUnlock"),
            UiText.Get("CompactBaseLanguageUnlockTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (confirmation != MessageBoxResult.Yes) return;

        BasePicker.IsEnabled = true;
        BaseLanguageLockButton.Content = UiText.Get("LockCompactBaseLanguageButton");
        BasePicker.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Selected.Save(_database);
            DialogResult = true;
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            MessageBox.Show(this, string.Format(UiText.Get("SaveFailed"), ex.Message),
                UiText.Get("Settings"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public sealed record LanguageChoice(string Code, string Name);
}
