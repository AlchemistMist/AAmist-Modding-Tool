// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MistModules.Contracts;
using MistModules.Quests.Services;
using MistCore.Data.Imaging;

namespace MistApp.Shell;

/// <summary>Quests owns its search filters and preserves selected and applied filters separately.</summary>
public sealed class QuestsView : UserControl, IDataWindowSessionContent, IEntityNavigationContent
{
    private readonly QuestsService _service;
    private readonly EntityEditorView _editor;
    private readonly ComboBox _category = new() { DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 8) };
    private readonly ComboBox _kind = new() { DisplayMemberPath = "Label" };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<string, CheckBox> _tags = new();
    private readonly CheckBox _allTags = new() { Content = UiText.Get("Quests.MatchAllSelectedTags"), IsChecked = true, Margin = new Thickness(0, 4, 0, 8) };
    private bool _loading, _ready, _infoLoading;
    private int _infoVersion;
    private WorkspaceState? _restore;
    public bool IsBusy => _loading || _infoLoading || _editor.IsBusy;

    public QuestsView(QuestsService service, IconLoader? icons = null, bool questInfo = false, EntityInspectorHost? inspector = null)
    {
        _service = service;
        _editor = new(service, browseOnly: questInfo);
        var filters = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        filters.Children.Add(new TextBlock { Text = UiText.Get("Quests.QuestCategoryFilterLabel"), Margin = new Thickness(0, 0, 0, 4) });
        filters.Children.Add(_category);
        filters.Children.Add(new TextBlock { Text = UiText.Get("Quests.QuestKindFilterLabel"), Margin = new Thickness(0, 0, 0, 4) });
        filters.Children.Add(_kind); filters.Children.Add(_status);
        var tagPanel = new StackPanel();
        tagPanel.Children.Add(_allTags);
        foreach (var tag in QuestTagRules.Options)
        {
            var check = new CheckBox { Content = tag.Label, Margin = new Thickness(0, 2, 0, 2), ToolTip = UiText.Get("Quests.QuestTagFilterHint") };
            _tags[tag.Id] = check; tagPanel.Children.Add(check);
        }
        filters.Children.Add(new Expander { Header = UiText.Get("Quests.QuestTagsFilterHeading"), Content = new ScrollViewer { Content = tagPanel, MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Margin = new Thickness(0, 8, 0, 0) });
        _editor.SetSearchFilters(filters); Content = _editor;
        if (questInfo)
        {
            var panel = new QuestInfoPanel(inspector is null ? null : reference => inspector.Open(Window.GetWindow(this), reference), icons); panel.Clear();
            _editor.SetDetailContent(panel);
            _editor.DetailLoaded += async detail =>
            {
                var version = ++_infoVersion;
                panel.Clear(detail is null ? UiText.Get("Quests.SelectQuestInfoHint") : UiText.Get("Quests.LoadingQuestInformation"));
                if (detail is null) { _infoLoading = false; return; }
                _infoLoading = true; _editor.IsEnabled = false;
                try
                {
                    var loaded = await Task.Run(() =>
                    {
                        var info = _service.GetInfo(detail);
                        return (Info: info, Icons: QuestInfoPanel.LoadIcons(info, icons));
                    });
                    if (version == _infoVersion) panel.Show(loaded.Info, loaded.Icons);
                }
                catch (Exception ex) { if (version == _infoVersion) panel.Clear(UiText.Format("Quests.QuestInformationLoadError", ex.Message)); }
                finally
                {
                    if (version == _infoVersion)
                    {
                        _infoLoading = false; _editor.IsEnabled = true;
                        _category.IsEnabled = _kind.IsEnabled = !IsBusy;
                    }
                }
            };
        }
        else
        {
            var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
            _editor.SetUsageContent(summary);
            _editor.DetailLoaded += detail =>
            {
                if (detail is null) { summary.Text = ""; return; }
                var root = detail.Records.First(r => r.Table == "quest_contexts");
                var stages = detail.Records.Where(r => r.Table == "quest_components")
                    .OrderBy(r => MistCore.Db.Game.Editing.EntityValue.Number(r, "component_kind_id"))
                    .ThenBy(r => r.Id)
                    .Select(r => $"{QuestsService.StageName(MistCore.Db.Game.Editing.EntityValue.Number(r, "component_kind_id"))} (#{r.Id})");
                summary.Text = UiText.Format("Quests.QuestKindSummary", QuestsService.KindName(MistCore.Db.Game.Editing.EntityValue.Number(root, "detail_id"))) + "\n"
                    + UiText.Format("Quests.QuestStagesSummary", string.Join(", ", stages))
                    + "\n" + string.Join("\n", _service.Diagnose(detail).Select(d => d.DisplayText));
            };
        }
        _editor.SearchStarting += () => _service.Filter = Selected;
        _editor.BusyChanged += () => _category.IsEnabled = _kind.IsEnabled = !IsBusy;
        _editor.IsEnabled = false;
        Loaded += OnLoaded;
    }
    private QuestSearchFilter Selected => new((_category.SelectedItem as QuestFilterOption)?.Id, (_kind.SelectedItem as QuestFilterOption)?.Id,
        _tags.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToArray(), _allTags.IsChecked == true);
    private static long? Reconcile(ComboBox combo, long? id) => combo.Items.Cast<QuestFilterOption>().Any(o => o.Id == id) ? id : null;
    private static void Select(ComboBox combo, long? id) => combo.SelectedItem = combo.Items.Cast<QuestFilterOption>().First(o => o.Id == Reconcile(combo, id));
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _loading = true; _editor.IsEnabled = false;
        try
        {
            if (!_ready)
            {
                var options = await Task.Run(_service.GetFilterOptions);
                _category.ItemsSource = options.Categories; _kind.ItemsSource = options.Kinds;
                Select(_category, null); Select(_kind, null); _ready = true;
            }
            if (_restore is { } saved)
            {
                _restore = null;
                Select(_category, saved.Selected.CategoryId); Select(_kind, saved.Selected.KindId);
                foreach (var (id, check) in _tags) check.IsChecked = saved.Selected.Tags?.Contains(id) == true;
                _allTags.IsChecked = saved.Selected.MatchAllTags;
                _service.Filter = saved.Applied with { CategoryId = Reconcile(_category, saved.Applied.CategoryId), KindId = Reconcile(_kind, saved.Applied.KindId) };
                _editor.RestoreState(saved.Editor);
            }
            _status.Text = ""; _editor.IsEnabled = !_infoLoading;
        }
        catch (Exception ex) { _status.Text = UiText.Format("Quests.OpenQuestSearchError", ex.Message); }
        finally { _loading = false; _category.IsEnabled = _kind.IsEnabled = !IsBusy; }
    }
    public bool CanClose() => !IsBusy && _editor.CanClose();
    public Task NavigateToAsync(long id) => _editor.NavigateToAsync(id);
    public string CaptureState() => JsonSerializer.Serialize(_restore ?? new WorkspaceState(Selected, _service.Filter, _editor.CaptureState()));
    public void RestoreState(string state)
    {
        using var json = JsonDocument.Parse(state);
        _restore = json.RootElement.TryGetProperty("Editor", out _)
            ? JsonSerializer.Deserialize<WorkspaceState>(state)
            : new(new(), new(), state);
        if (IsLoaded) OnLoaded(this, new RoutedEventArgs());
    }
    public sealed record WorkspaceState(QuestSearchFilter Selected, QuestSearchFilter Applied, string Editor);
}
