// Author: AAmistAI
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using MistCore.Data.Imaging;
using MistCore.Localisation;
using MistModules.Contracts;
using MistModules.Skills.Services;

namespace MistApp.Shell;

/// <summary>Skills owns its search filters and preserves selected and applied filters separately.</summary>
public sealed class SkillsView : UserControl, IDataWindowSessionContent
{
    private readonly SkillsService _service;
    private readonly EntityEditorView _editor;
    private readonly ComboBox _ability = new() { DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 8) };
    private readonly ComboBox _tag = new() { DisplayMemberPath = "Label" };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private bool _loading, _ready;
    private WorkspaceState? _restore;
    public bool IsBusy => _loading || _editor.IsBusy;

    public SkillsView(SkillsService service, IconLoader? icons = null)
    {
        _service = service;
        _editor = new(service, searchIcons: icons is null ? null : ids =>
        {
            var filenames = service.GetSimulationSkillIcons(ids);
            return ids.ToDictionary(id => id, id => icons.Load(filenames.GetValueOrDefault(id)) is { } image
                ? (ImageSource?)MistUi.MapViewport.DdsBitmap.Create(image) : null);
        });
        var filters = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        filters.Children.Add(new TextBlock { Text = UiText.Get("Entities.SkillAbilityFilterLabel"), Margin = new Thickness(0, 0, 0, 4) });
        filters.Children.Add(_ability);
        filters.Children.Add(new TextBlock { Text = UiText.Get("Entities.SkillTagFilterLabel"), Margin = new Thickness(0, 0, 0, 4) });
        filters.Children.Add(_tag); filters.Children.Add(_status);
        _editor.SetSearchFilters(filters); Content = _editor;
        _editor.SearchStarting += () => _service.Filter = Selected;
        _editor.BusyChanged += () => _ability.IsEnabled = _tag.IsEnabled = !IsBusy;
        _editor.IsEnabled = false;
        Loaded += OnLoaded;
    }
    private SkillSearchFilter Selected => new((_ability.SelectedItem as SkillFilterOption)?.Id, (_tag.SelectedItem as SkillFilterOption)?.Id);
    private static long? Reconcile(ComboBox combo, long? id) => combo.Items.Cast<SkillFilterOption>().Any(o => o.Id == id) ? id : null;
    private static void Select(ComboBox combo, long? id) => combo.SelectedItem = combo.Items.Cast<SkillFilterOption>().First(o => o.Id == Reconcile(combo, id));
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _loading = true; _editor.IsEnabled = false;
        try
        {
            if (!_ready)
            {
                var options = await Task.Run(_service.GetFilterOptions);
                _ability.ItemsSource = options.Abilities; _tag.ItemsSource = options.Tags;
                Select(_ability, null); Select(_tag, null); _ready = true;
            }
            if (_restore is { } saved)
            {
                _restore = null;
                Select(_ability, saved.Selected.AbilityId); Select(_tag, saved.Selected.TagId);
                _service.Filter = new(Reconcile(_ability, saved.Applied.AbilityId), Reconcile(_tag, saved.Applied.TagId));
                _editor.RestoreState(saved.Editor);
            }
            _status.Text = ""; _editor.IsEnabled = true;
        }
        catch (Exception ex) { _status.Text = UiText.Format("Entities.ExceptionWithTechnicalDetails", UiText.Get("Entities.SkillFiltersLoadFailedStatus"), ex.Message); }
        finally { _loading = false; _ability.IsEnabled = _tag.IsEnabled = !IsBusy; }
    }
    public bool CanClose() => !IsBusy && _editor.CanClose();
    public string CaptureState() => JsonSerializer.Serialize(_restore ?? new WorkspaceState(Selected, _service.Filter, _editor.CaptureState()));
    public void RestoreState(string state)
    {
        using var json = JsonDocument.Parse(state);
        _restore = json.RootElement.TryGetProperty("Editor", out _)
            ? JsonSerializer.Deserialize<WorkspaceState>(state)
            : new(new(), new(), state);
        if (IsLoaded) OnLoaded(this, new RoutedEventArgs());
    }
    public sealed record WorkspaceState(SkillSearchFilter Selected, SkillSearchFilter Applied, string Editor);
}
