// Author: AAmistAI
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows;
using MistCore.Db.Game.Editing;
using MistCore.Localisation;
using MistModules.Contracts;

namespace MistApp.Shell;

/// <summary>Shared shell presentation for definition modules, with independent drafts per window.</summary>
public partial class EntityEditorView : UserControl, IDataWindowSessionContent, IEntityNavigationContent
{
    private readonly EntityService _service;
    private readonly bool _browseOnly;
    private readonly ObservableCollection<SearchResult> _results = [];
    private readonly Func<IReadOnlyList<long>, IReadOnlyDictionary<long, ImageSource?>>? _searchIcons;
    private readonly Dictionary<string, List<FieldEditor>> _fields = [];
    private readonly Dictionary<string, ICollectionView> _fieldViews = [];
    private readonly bool _compactColumns;
    private IReadOnlyDictionary<string, FieldPresentation> _presentations = new Dictionary<string, FieldPresentation>();
    private bool _customDetailContent;
    private EntityDetail? _detail;
    private bool _busy, _loadingMore, _hasMore, _editing, _setting, _conflicted, _searched;
    private bool _loadingSelection;
    private long? _pendingSelection;
    private long _total;
    private string _query = "", _selectedRecord = "";
    private int _version;
    private EditorState? _restore;
    private EditorState? _conflictState;
    public event Action<EntityDetail?>? DetailLoaded;
    public event Action? SearchStarting;
    public event Action? BusyChanged;
    private bool _notifiedBusy;
    public bool IsBusy => _busy || _loadingMore;
    public async Task NavigateToAsync(long id)
    {
        if (IsBusy || !CanLeave()) return;
        await LoadAsync(id);
    }
    public void SetSearchFilters(FrameworkElement filters) => SearchFilters.Content = filters;
    public void SetUsageContent(FrameworkElement content) => UsageContent.Content = content;
    public void SetDetailContent(FrameworkElement content)
    {
        if (!_browseOnly) throw new InvalidOperationException(UiText.Get("Entities.CustomInformationRequiresReadOnlyBrowserError"));
        _customDetailContent = true;
        DefinitionContent.Children.Clear();
        DefinitionContent.ColumnDefinitions.Clear();
        DefinitionContent.Children.Add(content);
        NotesExpander.Visibility = Visibility.Collapsed;
        DiscardButton.Content = UiText.Get("Entities.ReloadDefinitionButton");
    }
    public async Task<bool> SearchWithFilterAsync(Action configure)
    {
        if (IsBusy || !CanLeave()) return false;
        configure(); _query = SearchText.Text; await SearchAsync(); return true;
    }
    public EntityEditorView(EntityService service, bool compactColumns = false,
        Func<IReadOnlyList<long>, IReadOnlyDictionary<long, ImageSource?>>? searchIcons = null, bool browseOnly = false)
    {
        InitializeComponent(); _service = service; _searchIcons = searchIcons; _browseOnly = browseOnly; _compactColumns = compactColumns;
        InstallPromptContext();
        if (browseOnly)
        {
            EditToggle.Visibility = ApplyButton.Visibility = Visibility.Collapsed;
            SharedDefinitionNotice.Visibility = Visibility.Collapsed;
        }
        if (searchIcons is not null) { SearchIconColumn.Visibility = Visibility.Visible; Results.RowHeight = 38; }
        if (compactColumns)
        {
            SearchPaneColumn.Width = new GridLength(250);
            RecordsPaneColumn.Width = new GridLength(160);
        }
        SearchTitle.Text = service.Profile.Title; Title.Text = UiText.Get("Entities.SelectDefinitionEmptyState");
        Results.ItemsSource = _results;
        Results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Results_ScrollChanged));
        Loaded += OnLoaded;
        Update();
    }
    private void ShowFailure(string key, Exception exception)
        => Status.Text = UiText.Format("Entities.ExceptionWithTechnicalDetails", UiText.Get(key), exception.Message);
    private bool Dirty => _fields.Values.SelectMany(f => f).Any(f => f.Dirty);
    private (IReadOnlyList<SearchResult> Rows, long Total) SearchRows(string query, long? after = null, bool includeTotal = true)
    {
        var page = _service.Search(query, after, includeTotal);
        var icons = _searchIcons?.Invoke(page.Rows.Select(r => r.Id).ToArray());
        return (page.Rows.Select(r => new SearchResult(r.Id, r.Name, icons?.GetValueOrDefault(r.Id), r.DiagnosticState, r.DiagnosticText)).ToArray(), page.Total);
    }
    public sealed record SearchResult(long Id, string Name, ImageSource? Icon, string DiagnosticState = "", string DiagnosticText = "");
    private void Update()
    {
        if (_browseOnly) _editing = false;
        SearchButton.IsEnabled = SearchText.IsEnabled = !_busy;
        // Keep keyboard focus/current-cell navigation intact while a selected row loads.
        // Disabling the grid from SelectionChanged interrupts DataGrid.OnKeyDown.
        Results.IsEnabled = !_busy || _loadingSelection;
        Records.IsEnabled = !_busy;
        Count.Text = _searched
            ? UiText.Format(_loadingMore ? "Entities.SearchResultCountWhileLoading" : "Entities.SearchResultCount", _results.Count, _total)
            : UiText.Get("Entities.NoSearchYetStatus");
        EditToggle.IsEnabled = !_busy && !_conflicted && _detail is not null;
        EditToggle.IsChecked = _editing;
        EditToggle.Content = UiText.Get(_editing ? "Common.Edit" : "Common.View");
        ApplyButton.IsEnabled = !_busy && !_conflicted && _editing && Dirty;
        DiscardButton.IsEnabled = !_busy && _detail is not null;
        foreach (var field in _fields.Values.SelectMany(f => f)) field.SetEditing(_editing && !_busy && !_conflicted);
        if (_notifiedBusy != IsBusy) { _notifiedBusy = IsBusy; BusyChanged?.Invoke(); }
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_restore is not { } state) return;
        _restore = null; SearchText.Text = state.Query; _query = state.Query;
        if (state.Searched) await SearchAsync();
        if (state.Id is not { } id) return;
        _busy = true; Update();
        try
        {
            while (_hasMore && _results.Count < state.ResultsCount)
            {
                var after = _results[^1].Id;
                var page = await Task.Run(() => SearchRows(_query, after, false));
                foreach (var row in page.Rows) _results.Add(row);
                _hasMore = page.Rows.Count == 500 && _results.Count < _total;
            }
            Show(await LoadForViewAsync(id));
            _setting = true; Results.SelectedItem = _results.FirstOrDefault(row => row.Id == id); _setting = false;
            // A clean workspace reloads current data, without restoring stale values.
            if (!state.Conflicted && !state.Fields.Values.SelectMany(f => f).Any(f =>
                f.Value != f.Original || f.IsNull != f.OriginalNull))
            {
                _editing = state.Editing; RestoreRecordPresentation(state); Status.Text = UiText.Get("Entities.WorkspaceRefreshedStatus"); return;
            }
            _conflicted = state.Conflicted;
            foreach (var row in state.Fields)
                foreach (var saved in row.Value)
                {
                    var field = _fields.GetValueOrDefault(row.Key)?.FirstOrDefault(f => f.Name == saved.Name);
                    if (field is null) { _conflicted = true; continue; }
                    if (field.OriginalText != saved.Original || field.OriginalNull != saved.OriginalNull) _conflicted = true;
                    field.Value = saved.Value; field.IsNull = saved.IsNull;
                }
            // Removed related rows also make a restored draft unsafe to apply.
            if (state.Fields.Count != _fields.Count) _conflicted = true;
            if (state.Fields.Any(row => _fields.GetValueOrDefault(row.Key)?.Count != row.Value.Count)) _conflicted = true;
            if (_conflicted) _conflictState = state with { Conflicted = true };
            _editing = state.Editing;
            RestoreRecordPresentation(state);
            Status.Text = UiText.Get(_conflicted ? "Entities.RestoredDraftConflictStatus" : "Entities.WorkspaceRestoredStatus");
        }
        catch (Exception ex) { ShowFailure("Entities.WorkspaceLoadFailedStatus", ex); }
        finally { _busy = false; Update(); }
    }
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (!CanLeave()) return;
        SearchStarting?.Invoke();
        _query = SearchText.Text; await SearchAsync();
    }
    private void SearchText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_busy) { Search_Click(sender, e); e.Handled = true; }
    }
    private async Task SearchAsync()
    {
        var version = ++_version; _busy = true; _loadingMore = _hasMore = false; Update();
        Status.Text = UiText.Get("Entities.SearchingDefinitionsStatus");
        try
        {
            var page = await Task.Run(() => SearchRows(_query));
            if (version != _version) return;
            _setting = true; _results.Clear(); foreach (var row in page.Rows) _results.Add(row); _setting = false;
            _total = page.Total; _searched = true; _hasMore = page.Rows.Count == 500 && _results.Count < _total;
            Show(null); if (_results.Count > 0) Results.ScrollIntoView(_results[0]);
            Status.Text = UiText.Get(page.Total == 0 ? "Entities.NoMatchingDefinitionsStatus" : "Entities.SelectDefinitionResultStatus");
        }
        catch (Exception ex) { ShowFailure("Entities.DefinitionSearchFailedStatus", ex); }
        finally { _setting = false; _busy = false; Update(); }
    }
    private async void Results_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_busy || _loadingMore || !_hasMore || _results.Count == 0 || e.ViewportHeight <= 0
            || e.VerticalOffset + e.ViewportHeight < e.ExtentHeight - 5) return;
        var version = _version; var query = _query; var after = _results[^1].Id;
        _loadingMore = true; Update();
        try
        {
            var page = await Task.Run(() => SearchRows(query, after, false));
            if (version != _version) return;
            foreach (var row in page.Rows) _results.Add(row);
            _hasMore = page.Rows.Count == 500 && _results.Count < _total;
        }
        catch (Exception ex) { if (version == _version) { ShowFailure("Entities.DefinitionSearchFailedStatus", ex); _hasMore = false; } }
        finally { if (version == _version) { _loadingMore = false; Update(); } }
    }
    private async void Results_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_setting || (_busy && !_loadingSelection) || Results.SelectedItem is not SearchResult row) return;
        if (!CanLeave())
        {
            _setting = true; Results.SelectedItem = _results.FirstOrDefault(r => r.Id == _detail?.Id); _setting = false; return;
        }
        _pendingSelection = row.Id;
        if (_loadingSelection) return;
        _loadingSelection = _busy = true; Update();
        try
        {
            while (_pendingSelection is { } id)
            {
                _pendingSelection = null;
                Status.Text = UiText.Get("Entities.LoadingRelatedDefinitionsStatus");
                try
                {
                    var detail = await LoadForViewAsync(id);
                    // Arrow keys may have moved again while the database was reading.
                    // Only display the latest selection; do not refocus an older row.
                    if (_pendingSelection is not null) continue;
                    Show(detail);
                    Status.Text = UiText.Get(_customDetailContent ? "Entities.QuestInformationLoadedStatus" : _browseOnly ? "Entities.SelectRelatedDefinitionStatus" : "Entities.ViewModeEditHint");
                }
                catch (Exception ex)
                {
                    if (_pendingSelection is not null) continue;
                    Show(null); ShowFailure("Entities.DefinitionLoadFailedStatus", ex);
                }
            }
        }
        finally { _loadingSelection = _busy = false; Update(); }
    }
    private async Task LoadAsync(long id)
    {
        _busy = true; Update(); Status.Text = UiText.Get("Entities.LoadingRelatedDefinitionsStatus");
        try { Show(await LoadForViewAsync(id)); Status.Text = UiText.Get(_customDetailContent ? "Entities.QuestInformationLoadedStatus" : _browseOnly ? "Entities.SelectRelatedDefinitionStatus" : "Entities.ViewModeEditHint"); }
        catch (Exception ex) { Show(null); ShowFailure("Entities.DefinitionLoadFailedStatus", ex); }
        finally { _busy = false; Update(); }
    }
    private async Task<EntityDetail> LoadForViewAsync(long id)
    {
        var loaded = await Task.Run(() => { var detail = _service.Load(id); return (Detail: detail, Fields: _service.GetFieldPresentations(detail)); });
        _presentations = loaded.Fields;
        return loaded.Detail;
    }
    private void Show(EntityDetail? detail)
    {
        _detail = detail; _editing = _conflicted = false; _conflictState = null; _fields.Clear(); Records.Items.Clear(); RecordPanels.Children.Clear(); _fieldViews.Clear();
        _selectedRecord = "";
        Title.Text = detail is null ? UiText.Get("Entities.SelectDefinitionEmptyState") : UiText.Format("Entities.DefinitionTitleWithId", detail.Id, detail.Name);
        Notes.ItemsSource = detail?.Notes; NotesExpander.Header = UiText.Format("Entities.RelationshipsAndUsageCount", detail?.Notes.Count ?? 0);
        foreach (var group in (detail?.Records ?? []).GroupBy(r => r.Table))
        {
            var node = new TreeViewItem { Header = UiText.Format("Entities.RecordTableCount", group.Key, group.Count()), Tag = group.Key };
            foreach (var row in group)
            {
                var editors = row.Columns.Select(col => new FieldEditor(col, row.Values[col.Name], _service.IsReadOnly(row, col),
                    _presentations.GetValueOrDefault(row.Table + "." + col.Name))).ToList();
                foreach (var field in editors) field.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(FieldEditor.Value) or nameof(FieldEditor.IsNull)) Update(); };
                _fields.Add(row.Key, editors);

            }
            Records.Items.Add(node);
        }
        if (detail is not null) SelectRecord($"{_service.Profile.Root}:{detail.Id}");
        DetailLoaded?.Invoke(detail);
        Update();
    }
    private void SelectRecord(string key)
    {
        // Older workspaces stored a row key. Select its table in the new table list.
        var table = key.Split(':')[0];
        foreach (TreeViewItem group in Records.Items)
            if ((string)group.Tag == table) { group.IsSelected = true; return; }
    }
    private void RestoreRecordPresentation(EditorState state)
    {
        SelectRecord(state.Record);
        FieldFilter.Text = state.FieldFilter;
        foreach (Expander panel in RecordPanels.Children)
            panel.IsExpanded = state.CollapsedRecords?.Contains((string)panel.Tag) != true;
    }
    private void Records_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (Records.SelectedItem is not TreeViewItem { Tag: string table } || _detail is null) return;
        _selectedRecord = table;
        RecordPanels.Children.Clear(); _fieldViews.Clear();
        foreach (var row in _detail.Records.Where(r => r.Table == table))
        {
            var view = new ListCollectionView(_fields[row.Key]);
            view.Filter = item => item is FieldEditor f && f.Name.Contains(FieldFilter.Text, StringComparison.OrdinalIgnoreCase);
            _fieldViews.Add(row.Key, view);
            var grid = (DataGrid)((DataTemplate)FindResource("RecordFieldsTemplate")).LoadContent();
            InstallRecordPromptContext(grid, row);
            grid.ItemsSource = view;
            if (_compactColumns)
            {
                grid.Columns[0].Width = new DataGridLength(140);
                grid.Columns[2].Width = new DataGridLength(45);
            }
            // Let the table's outer scroll viewer handle wheel input across row sections.
            grid.PreviewMouseWheel += (_, args) =>
            {
                RecordScroll.ScrollToVerticalOffset(RecordScroll.VerticalOffset - args.Delta);
                args.Handled = true;
            };
            RecordPanels.Children.Add(new Expander
            {
                Header = $"{row.Table}.id {row.Id}", Tag = row.Key, IsExpanded = true,
                Content = grid, Margin = new Thickness(0, 0, 0, 8)
            });
        }
        RecordScroll.ScrollToTop();
    }
    private void FieldFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        foreach (var view in _fieldViews.Values) view.Refresh();
    }
    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (EditToggle.IsChecked == true)
        {
            _editing = true; Update();
            Status.Text = UiText.Get("Entities.EditingDraftSaveHint");
        }
        else if (CanLeave() && _detail is not null) await LoadAsync(_detail.Id);
        else Update();
    }
    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_detail is null || _busy || _conflicted) return;
        var original = _detail;
        List<EntityRecord> edited;
        try
        {
            edited = original.Records.Select(row => row with { Values = _fields[row.Key].ToDictionary(f => f.Name, f => f.Capture()) }).ToList();
        }
        catch (Exception ex) { ShowFailure("Entities.DefinitionSaveFailedStatus", ex); return; }
        _busy = true; Update();
        try
        {
            var key = _selectedRecord;
            var applied = await Task.Run(() => _service.Apply(original, edited));
            _presentations = await Task.Run(() => _service.GetFieldPresentations(applied));
            Show(applied); SelectRecord(key);
            Status.Text = UiText.Get("Entities.DefinitionChangesSavedStatus");
            var root = _results.FirstOrDefault(r => r.Id == _detail!.Id);
            if (root is not null)
            {
                var id = _detail!.Id;
                var icon = _searchIcons is null ? null : await Task.Run(() => _searchIcons([id]).GetValueOrDefault(id));
                _setting = true; _results[_results.IndexOf(root)] = new(id, _detail.Name, icon); _setting = false;
            }
        }
        catch (Exception ex) { ShowFailure("Entities.DefinitionSaveFailedStatus", ex); }
        finally { _busy = false; Update(); }
    }
    private async void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_detail is null || !CanLeave()) return;
        await LoadAsync(_detail.Id);
    }
    private bool CanLeave() => !Dirty || MessageBox.Show(Window.GetWindow(this), UiText.Get("Entities.DiscardUnappliedDefinitionChangesPrompt"), _service.Profile.Title,
        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    public bool CanClose() => !_busy && CanLeave();
    public string CaptureState() => JsonSerializer.Serialize(_restore ?? _conflictState ?? new EditorState(_query, _searched, _detail?.Id, _selectedRecord, _editing,
        _fields.ToDictionary(p => p.Key, p => p.Value.Select(f => new SavedField(f.Name, f.OriginalText, f.OriginalNull, f.Value, f.IsNull)).ToList()), _conflicted, _results.Count, FieldFilter.Text,
            RecordPanels.Children.OfType<Expander>().Where(p => !p.IsExpanded).Select(p => (string)p.Tag).ToList()));
    public void RestoreState(string state)
    {
        _restore = JsonSerializer.Deserialize<EditorState>(state);
        if (IsLoaded) OnLoaded(this, new RoutedEventArgs());
    }
    public sealed record EditorState(string Query, bool Searched, long? Id, string Record, bool Editing, Dictionary<string, List<SavedField>> Fields, bool Conflicted = false, int ResultsCount = 500, string FieldFilter = "", List<string>? CollapsedRecords = null);
    public sealed record SavedField(string Name, string Original, bool OriginalNull, string Value, bool IsNull);
    public sealed class FieldEditor : INotifyPropertyChanged
    {
        private readonly EntityColumn column;
        private readonly object? original;
        private readonly bool locked;
        private readonly FieldPresentation? presentation;
        private string _value;
        private bool _isNull, _editing;
        public FieldEditor(EntityColumn column, object? original, bool locked, FieldPresentation? presentation = null)
        {
            this.column = column; this.original = original; this.locked = locked; this.presentation = presentation;
            _value = EntityValue.Format(original); _isNull = original is null;
            EnumOptions = new(presentation?.Options ?? []);
            EnsureEnumValue();
        }
        public ObservableCollection<EnumOption> EnumOptions { get; }
        public bool HasEnum => presentation?.Definition.EnumTable is not null;
        public bool CanChooseEnum => !IsReadOnly && HasValue;
        public EnumOption? EnumChoice
        {
            get => long.TryParse(Value, out var id) ? EnumOptions.FirstOrDefault(o => o.Id == id) : null;
            set { if (value is not null) Value = value.Id.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        }
        private void EnsureEnumValue()
        {
            if (HasEnum && long.TryParse(Value, out var id) && EnumOptions.All(o => o.Id != id))
                EnumOptions.Add(new(id, UiText.Get("Entities.UnknownEnumValueRetainedLabel")));
        }
        public string Name => column.Name;
        public string OriginalText => EntityValue.Format(original);
        public bool OriginalNull => original is null;
        public bool Dirty => IsNull != OriginalNull || (!IsNull && Value != OriginalText);
        public bool IsReadOnly => locked || !_editing;
        public bool CanSetNull => !IsReadOnly && !column.NotNull;
        public bool HasValue => !IsNull;
        public string Hint => (presentation?.Definition.Description ?? UiText.Get("Entities.NoFieldDescriptionHint"))
            + "\n" + UiText.Format(locked ? "Entities.FieldSchemaAndReadOnlyReasonHint" : "Entities.FieldSchemaAndTypeHint", Name, column.Type);
        public string Value { get => _value; set { if (_value == value) return; _value = value; EnsureEnumValue(); Changed(nameof(Value)); Changed(nameof(EnumChoice)); } }
        public bool IsNull { get => _isNull; set { if (_isNull == value) return; _isNull = value; Changed(nameof(IsNull)); Changed(nameof(HasValue)); Changed(nameof(CanChooseEnum)); } }
        public void SetEditing(bool editing)
        {
            if (_editing == editing) return; _editing = editing; Changed(nameof(IsReadOnly)); Changed(nameof(CanSetNull)); Changed(nameof(CanChooseEnum));
        }
        public object? Capture() => !Dirty ? original : EntityValue.Parse(column, Value, IsNull, original);
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
    }
}
