// Author: AAmistAI
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game.Editing;
using MistCore.Db.Game;
using MistModules.Localisation;
using MistTests.Helpers;
using MistTests.Items;
using MistApp.Localisation;
using MistCore.Db.App;

namespace MistTests;

[Collection(WpfApplicationTests.Name)]
public sealed class LanguagePreferencesTests
{
    [Theory]
    [InlineData("de", "fr", "Einstellungen")]
    [InlineData("fr", "de", "Param\u00e8tres")]
    public void PersistsIndependentChoicesAndLoadsTheSelectedUiResources(
        string uiLanguage, string gameLanguage, string settingsLabel)
    {
        var directory = Path.Combine(Path.GetTempPath(), "MistLanguages_" + Guid.NewGuid());
        var path = Path.Combine(directory, "app.sqlite3");
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            using var database = new AppDatabase(path);
            database.Open();
            Assert.Equal(LanguagePreferences.Default, LanguagePreferences.Read(database));
            var expected = new LanguagePreferences(uiLanguage, gameLanguage, "ko");
            expected.Save(database);
            database.Close();
            database.Open();

            var actual = LanguagePreferences.Read(database);
            Assert.Equal(expected, actual);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(actual.Interface);
            Assert.Equal(settingsLabel, UiText.Get("Settings"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
            Directory.Delete(directory, recursive: true);
        }
    }
    [Fact]
    public void TranslatedModeCaptionsDoNotChangeSavedModeKeys()
    {
        WpfTestHost.Run(() =>
        {
            var original = CultureInfo.CurrentUICulture;
            try
            {
                var descriptor = new MistModules.Items.ItemsModule().DataWindow;
                var registration = new MistApp.Shell.DataWindowContentRegistration(new()
                {
                    ["Browse"] = new() { ViewFactory = () => new TextBlock { Tag = "browse-content" } },
                    ["Asset lookup"] = new() { ViewFactory = () => new TextBlock { Tag = "asset-content" } }
                });
                static IEnumerable<Button> ModeButtons(MistApp.Shell.ModuleModeHost host) =>
                    ((DockPanel)host.Content).Children.OfType<WrapPanel>().Single().Children.OfType<Button>();

                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                var english = new MistApp.Shell.ModuleModeHost(descriptor, registration);
                var assets = ModeButtons(english).Single(button => Equals(button.Content, "Asset lookup"));
                assets.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var state = english.CaptureState();
                Assert.Contains("Asset lookup", state);

                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");
                var french = new MistApp.Shell.ModuleModeHost(descriptor, registration);
                french.RestoreState(state);
                Assert.Contains(ModeButtons(french), button => Equals(button.Content, "Recherche de ressources"));
                Assert.Equal("asset-content", french.ActiveContent.Tag);
                Assert.Contains("Asset lookup", french.CaptureState());
            }
            finally { CultureInfo.CurrentUICulture = original; }
        }, timeoutSeconds: 15);
    }

    [Fact]
    public void LocalisedFieldCatalogueUsesCompactMetadataAndReportsNonStandardRecordKeys()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var seed = connection.CreateCommand();
        seed.CommandText = """
            CREATE TABLE items(id INTEGER PRIMARY KEY,name TEXT,description TEXT);
            CREATE TABLE hotkeys(action_id INTEGER PRIMARY KEY,activation TEXT);
            CREATE TABLE localized_texts(tbl_name TEXT,tbl_column_name TEXT,idx INTEGER);
            INSERT INTO localized_texts VALUES ('items','name',1),('items','name',2),
                ('hotkeys','activation',10),('items','not_in_source',1);
            """;
        seed.ExecuteNonQuery();

        var fields = LocalisedFieldCatalog.Read(connection);
        Assert.Equal(3, fields.Count);
        Assert.Contains(new LocalisedField("items", "name", "id"), fields);
        Assert.Contains(new LocalisedField("hotkeys", "activation", "action_id"), fields);
        Assert.Contains(new LocalisedField("items", "not_in_source", null), fields);
        Assert.DoesNotContain(fields, field => field.Field == "description");
    }

    [Fact]
    public void TranslationWorkspaceLoadsAndSavesTheSelectedLanguage()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MistTranslationUi_" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "compact.sqlite3");
            ItemServiceTests.CreateDatabase(path);
            WpfTestHost.Run(() =>
            {
                using var database = new GameDatabase(path, "ko");
                database.Open();
                var service = new TranslationService(database);
                var view = new TranslationEditor(service, "ko");
                T Control<T>(string name) where T : FrameworkElement => (T)view.FindName(name);

                Control<TextBox>("IdInput").Text = "1";
                Control<ComboBox>("LanguagePicker").SelectedValue = "en_us";
                Control<Button>("LoadButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(Control<TextBox>("TranslationInput").IsEnabled);
                Control<ComboBox>("LanguagePicker").SelectedValue = "ko";
                Control<Button>("LoadButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var grid = Control<DataGrid>("Fields");
                grid.SelectedItem = grid.Items.Cast<TranslationRow>().Single(r => r.Field == "name");
                var text = Control<TextBox>("TranslationInput");
                Assert.Equal("sword ko", text.Text);
                text.Text = "test translation";
                var save = Control<Button>("SaveButton");
                Assert.True(save.IsEnabled);
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                Assert.False(save.IsEnabled);
                var name = Assert.Single(service.Load("items", 1, "ko"), r => r.Field == "name");
                Assert.Equal("Iron Sword", name.BaseText);
                Assert.Equal("test translation", name.Text);
            }, timeoutSeconds: 15);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
