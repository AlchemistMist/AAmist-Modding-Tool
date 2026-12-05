// Author: AAmistAI
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using MistModules.Contracts;
using MistModules.Localisation;

namespace MistApp.Localisation;

public partial class TranslationEditor : UserControl, IDataWindowSessionContent
{
    private readonly TranslationService _service;
    private TranslationRow? Baseline => Fields.SelectedItem as TranslationRow;
    private bool Dirty => Baseline is { } row && TranslationInput.Text != (row.Text ?? "");
    private bool _ready;
    private bool CanEdit(string language) =>
        _service.CanEditLanguage(language)
        && LanguagePicker.Items.Cast<LocalisationWindow.LanguageChoice>().Any(choice => choice.Code == language);

    internal TranslationEditor(TranslationService service, string preferredLanguage)
    {
        _service = service;
        InitializeComponent();
        var languages = service.Languages();
        LanguagePicker.ItemsSource = languages.Select(LocalisationWindow.ToChoice).ToArray();
        LanguagePicker.SelectedValue = languages.Contains(preferredLanguage) ? preferredLanguage : languages.FirstOrDefault();
        LoadButton.IsEnabled = AddFieldButton.IsEnabled = languages.Count > 0;
        if (!LoadButton.IsEnabled) Feedback.Text = UiText.Get("GameUnavailable");
        _ready = true;
        UpdateButtons();
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetTarget(out var target) || !CanClose()) return;
        Load(target.Table, target.Id, target.Language);
    }

    private void AddField_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetTarget(out var target)) return;
        if (!_service.CanEditLanguage(target.Language))
        {
            Feedback.Text = UiText.Get("BaseReadOnly");
            return;
        }
        var field = NewFieldInput.Text.Trim();
        if (field.Length == 0)
        {
            Feedback.Text = UiText.Get("EnterField");
            return;
        }
        if (!CanClose()) return;
        try
        {
            var row = _service.AddField(target.Table, target.Id, field, target.Language);
            Load(target.Table, target.Id, target.Language, row);
        }
        catch (Exception ex) when (ex is SqliteException or ArgumentException or InvalidOperationException)
        { Feedback.Text = string.Format(UiText.Get("TranslationSaveFailed"), ex.Message); }
    }

    private bool TryGetTarget(out (string Table, long Id, string Language) target)
    {
        var table = TableInput.Text.Trim();
        if (LanguagePicker.SelectedValue is string language && table.Length > 0 &&
            long.TryParse(IdInput.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            target = (table, id, language);
            return true;
        }
        target = default;
        Feedback.Text = UiText.Get("InvalidRecord");
        return false;
    }

    private void Load(string table, long id, string language, long? selectedId = null)
    {
        try
        {
            var rows = _service.Load(table, id, language);
            Fields.ItemsSource = rows;
            Fields.SelectedItem = rows.FirstOrDefault(r => r.Id == selectedId) ?? rows.FirstOrDefault();
            Feedback.Text = rows.Count == 0 ? UiText.Get("NoTranslationRows")
                : string.Format(UiText.Get("LoadedTranslations"), table, id, LocalisationWindow.ToChoice(language).Name);
        }
        catch (SqliteException ex) { Feedback.Text = string.Format(UiText.Get("TranslationLoadFailed"), ex.Message); }
    }

    private static bool CanHandOver(TranslationRow row) => row.DraftLanguage is not null && row.Language == row.BaseLanguage
        && (row.Field is not ("name" or "title") || !string.IsNullOrWhiteSpace(row.Text));

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Baseline is not { } row || (!Dirty && !row.NeedsReview && !CanHandOver(row)) || !CanEdit(row.Language)) return;
        try
        {
            var text = Dirty ? TranslationInput.Text : row.Text;
            if (!_service.Save(row, text))
            {
                Feedback.Text = UiText.Get("TranslationConflict");
                return;
            }
            var rows = _service.Load(row.Table, row.RecordId, row.Language);
            Fields.ItemsSource = rows;
            Fields.SelectedItem = rows.FirstOrDefault(r => r.Id == row.Id);
            Feedback.Text = UiText.Get("TranslationSaved");
        }
        catch (Exception ex) when (ex is SqliteException or ArgumentException or InvalidOperationException)
        { Feedback.Text = string.Format(UiText.Get("TranslationSaveFailed"), ex.Message); }
    }

    private void Revert_Click(object sender, RoutedEventArgs e) => SetTextFromRow();
    private void Field_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) SetTextFromRow();
    }
    private void SetTextFromRow()
    {
        TranslationInput.Text = Baseline?.Text ?? "";
        UpdateButtons();
    }

    private void Translation_Changed(object sender, TextChangedEventArgs e)
    {
        if (_ready) UpdateButtons();
    }

    private void UpdateButtons()
    {
        TranslationInput.IsEnabled = Baseline is { } selected && CanEdit(selected.Language);
        RevertButton.IsEnabled = Dirty;
        var row = Baseline;
        SaveButton.IsEnabled = row is not null && (Dirty || row.NeedsReview || CanHandOver(row)) && CanEdit(row.Language);
        SaveButton.Content = UiText.Get(!Dirty && row?.NeedsReview == true ? "MarkReviewed"
            : !Dirty && row is not null && CanHandOver(row) ? "HandOverDraft" : "Save");
        ReadOnlyNote.Visibility = row is not null && !_service.CanEditLanguage(row.Language) ? Visibility.Visible : Visibility.Collapsed;
        DraftNote.Text = row?.DraftLanguage is { } language
            ? string.Format(UiText.Get("DraftOwner"), LocalisationWindow.ToChoice(language).Name) : "";
        DraftNote.Visibility = row?.DraftLanguage is not null ? Visibility.Visible : Visibility.Collapsed;
        ReviewNote.Visibility = row?.NeedsReview == true ? Visibility.Visible : Visibility.Collapsed;
        Fields.IsEnabled = !Dirty;
    }

    public bool CanClose() => !Dirty || MessageBox.Show(Window.GetWindow(this),
        UiText.Get("DiscardTranslation"), UiText.Get("EditTranslations"), MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public string CaptureState() => JsonSerializer.Serialize(new EditorState(TableInput.Text, IdInput.Text,
        LanguagePicker.SelectedValue as string, Baseline, Dirty ? TranslationInput.Text : null));

    public void RestoreState(string state)
    {
        if (JsonSerializer.Deserialize<EditorState>(state) is not { } saved) return;
        TableInput.Text = saved.Table;
        IdInput.Text = saved.Id;
        if (saved.Language is { } language) LanguagePicker.SelectedValue = language;
        if (saved.Baseline is not { } row) return;
        if (saved.Draft is { } draft)
        {
            // Preserve the original baseline so reloading cannot hide an edit conflict.
            Fields.ItemsSource = new[] { row };
            Fields.SelectedIndex = 0;
            TranslationInput.Text = draft;
            Feedback.Text = UiText.Get("DraftRestored");
        }
        else if (CanEdit(row.Language))
            Load(row.Table, row.RecordId, row.Language, row.Id);
    }

    private sealed record EditorState(string Table, string Id, string? Language, TranslationRow? Baseline, string? Draft);
}
