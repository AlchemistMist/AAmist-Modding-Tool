// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using MistCore.Data.Imaging;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;
using MistModules.Quests.Services;
using MistUi.Information;

namespace MistApp.Shell;

/// <summary>Native graph workspace. Membership, layout and gameplay links have separate lifetimes.</summary>
public partial class QuestEditorView : UserControl, IDataWindowSessionContent, IEntityNavigationContent
{
    private readonly QuestsService _service;
    private readonly IconLoader? _icons;
    private QuestWorkspace _workspace = new();
    private QuestGraphPresentation _chain = new(), _detail = new();
    private readonly ObservableCollection<QuestEditorSearchRow> _results = [];
    private readonly Dictionary<string, CheckBox> _tags = [];
    private readonly List<Func<bool>> _commitFields = [];
    private readonly Dictionary<string, TextBlock> _rewardDefaults = [];
    private readonly Dictionary<long, Button> _rewardButtons = [];
    private readonly Stack<string> _undo = new(), _redo = new();
    private QuestGraphPort? _pending;
    private QuestGraphLink? _replacement;
    private EntityRecord? _record;
    private bool _busy, _hasMore, _rendering;
    private string _query = "";
    private QuestSearchFilter _appliedFilter = new();
    private long _total;
    private bool _searched;
    private int _restoreResults;
    private QuestDraft? Current => _workspace.SelectedId is { } id ? _workspace.Drafts.FirstOrDefault(d => d.Id == id) : null;
    public bool IsBusy => _busy;
    public QuestWorkspace Workspace => _workspace;
    public QuestEditorView(QuestsService service, IconLoader? icons = null)
    {
        InitializeComponent(); _service = service; _icons = icons;
        ApplyPalette();
        SearchResults.ItemsSource = _results;
        foreach (var tag in QuestTagRules.Options)
        {
            var choice = new CheckBox { Content = tag.Label, Margin = new Thickness(0, 2, 0, 2) };
            _tags[tag.Id] = choice; TagChoices.Children.Add(choice);
        }
        StageChoice.ItemsSource = Enumerable.Range(1, 8).Select(i => new QuestFilterOption(i, QuestsService.StageName(i))).ToArray(); StageChoice.SelectedIndex = 3;
        ActChoice.ItemsSource = new[] { "QuestActConAcceptNpc", "QuestActConReportNpc", "QuestActObjMonsterHunt", "QuestActObjMonsterGroupHunt", "QuestActObjNpcKill",
            "QuestActObjItemGather", "QuestActObjTalk", "QuestActObjCraft", "QuestActObjCinema", "QuestActCheckTimer", "QuestActSupplyExp", "QuestActSupplyCopper", "QuestActSupplyItem", "QuestActSupplySelectiveItem" }
            .Select(type => new ActOption(type, ActTitle(type))).ToArray(); ActChoice.SelectedIndex = 2;
        RefreshChain();
        Loaded += async (_, _) => { if (_restoreResults > 0) await RestoreSearchAsync(); };
    }
    private void ApplyPalette()
    {
        // Nodify's color resources are supplied from the app palette, never from a competing theme.
        var groups = new[] { "NodifyEditor", "ItemContainer", "Node", "StateNode", "GroupingNode", "KnotNode", "Connector", "NodeInput", "NodeOutput", "Connection", "LineConnection", "CircuitConnection", "StepConnection", "PendingConnection", "Minimap", "MinimapItem", "HotKey" };
        var slots = new[] { "Background", "Foreground", "Border", "Header", "Content", "Footer", "HeaderForeground", "Selected", "Highlight", "Stroke", "SelectionRectangle", "PushedArea", "CuttingLine", "ViewportStroke", "ViewportBackground" };
        foreach (var group in groups) foreach (var slot in slots)
        {
            var resource = slot.Contains("Foreground") ? "Theme.Text" : slot is "Border" or "Stroke" or "Selected" or "Highlight" or "SelectionRectangle" or "CuttingLine" ? "Theme.Link" : "Theme.PanelBackground";
            if (TryFindResource(resource) is SolidColorBrush brush) Resources[$"{group}.{slot}Color"] = brush.Color;
        }
    }
    private void Say(string text) { Status.Text = text; ApplyButton.IsEnabled = !_busy && _workspace.Dirty; }
    private bool CommitFields() => _commitFields.ToArray().All(commit => commit());
    private void Remember() { _undo.Push(_workspace.Serialize()); _redo.Clear(); }
    private void Mutate(Action action)
    {
        if (_busy || !CommitFields()) return;
        var before = _workspace.Serialize();
        try { action(); UpdateDraftLabels(); _undo.Push(before); _redo.Clear(); RefreshChain(); RefreshDetail(); Say(UiText.Get("Quests.WorkspaceDraftChanged")); }
        catch (Exception ex) { _workspace = QuestWorkspace.Deserialize(before); RefreshChain(); RefreshDetail(); Say(ex.Message); }
    }
    private async Task RunAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true; IsEnabled = false;
        try { await action(); } catch (Exception ex) { Say(ex.Message); }
        finally { _busy = false; IsEnabled = true; ApplyButton.IsEnabled = _workspace.Dirty; }
    }
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        _query = SearchText.Text;
        _appliedFilter = new(Tags: _tags.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToArray(), MatchAllTags: MatchAll.IsChecked == true);
        await SearchAsync(false);
    }
    private async Task SearchAsync(bool more)
    {
        await RunAsync(async () =>
        {
            _service.Filter = _appliedFilter;
            var after = more && _results.Count > 0 ? _results[^1].Id : (long?)null;
            var page = await Task.Run(() => _service.SearchEditor(_query, after, !more));
            if (!more) { _results.Clear(); _total = page.Total; }
            _searched = true;
            foreach (var row in page.Rows) _results.Add(row);
            _hasMore = page.Rows.Count == 500 && _results.Count < _total;
            SearchCount.Text = UiText.Format("Quests.WorkspaceQuestResultCount", _results.Count, _total);
        });
    }
    private void Search_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { Search_Click(sender, e); e.Handled = true; } }
    private async void Results_ScrollChanged(object sender, ScrollChangedEventArgs e)
    { if (_hasMore && !_busy && e.VerticalChange > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 120) await SearchAsync(true); }
    private async void Include_Click(object sender, RoutedEventArgs e)
    { if (SearchResults.SelectedItem is QuestEditorSearchRow row) await NavigateToAsync(row.Id); }
    public async Task NavigateToAsync(long id)
    {
        if (!CommitFields()) return;
        var before = _workspace.Serialize();
        await RunAsync(async () =>
        {
            // Work on a copy off the UI thread, so session capture cannot observe half-loaded membership.
            var work = QuestWorkspace.Deserialize(before);
            await Task.Run(() => { _service.IncludeChain(work, id); _service.Draft(work, id); });
            _undo.Push(before); _redo.Clear(); _workspace = work;
            RefreshChain(); RefreshDetail(); Say(UiText.Format("Quests.WorkspaceQuestCountAndDisconnectedHint", work.Quests.Count));
        });
    }
    private void SelectQuest(QuestGraphNode node)
    {
        if (_rendering || _busy || node.QuestId == _workspace.SelectedId || !CommitFields()) return;
        try { _service.Draft(_workspace, node.QuestId); _workspace.SelectedId = node.QuestId; RefreshDetail(); }
        catch (Exception ex) { Say(ex.Message); }
    }
    private void RefreshChain()
    {
        _rendering = true;
        _chain = new()
        {
            Started = new QuestAction(p => _pending = p as QuestGraphPort),
            Completed = new QuestAction(CompleteConnection), MoveStarted = new QuestAction(_ => Remember()), MoveCompleted = new QuestAction(_ => Say(UiText.Get("Quests.WorkspaceLayoutChanged")))
        };
        foreach (var box in _workspace.Quests)
        {
            var draft = _workspace.Drafts.FirstOrDefault(d => d.Id == box.Id);
            var root = draft?.Records.FirstOrDefault(r => r.Table == "quest_contexts" && r.Id == box.Id);
            var node = new QuestGraphNode { Key = "quest:" + box.Id, QuestId = box.Id, Scope = "chain", Title = root == null ? box.Name : EntityValue.Format(root.Values["name"]),
                Subtitle = UiText.Format("Quests.ChainNodeLevelPadded", box.Id, root == null ? box.Level : EntityValue.Number(root, "level")), Tags = string.Join(" · ", box.Tags.Select(QuestTagRules.Label)), Location = new(box.X, box.Y) };
            node.AddPorts(); node.Select = SelectQuest;
            node.Move = n => { var i = _workspace.Quests.FindIndex(q => q.Id == n.QuestId); if (i >= 0) _workspace.Quests[i] = _workspace.Quests[i] with { X = n.Location.X, Y = n.Location.Y }; };
            _chain.Nodes.Add(node);
        }
        RefreshConnections();
        ChainCanvas.DataContext = _chain; _rendering = false; ApplyButton.IsEnabled = _workspace.Dirty;
    }
    private void RefreshConnections()
    {
        _chain.Connections.Clear();
        var nodes = _chain.Nodes.ToDictionary(n => n.QuestId);
        foreach (var link in _workspace.Links)
        {
            if (!nodes.TryGetValue(link.Source, out var source) || !nodes.TryGetValue(link.Target, out var target)) continue;
            _chain.Connections.Add(new(source.Outputs[0], target.Inputs[0], UiText.Format("Quests.ChainRelationshipSummary", QuestsService.DisplayLinkKind(link.Kind), QuestsService.StageName(link.Stage), link.ComponentId, link.Enabled ? "" : UiText.Get("Quests.DisabledSuffix")), link,
                new QuestAction(_ => Mutate(() => _service.Disconnect(_workspace, link))),
                new QuestAction(_ => { if (link.Kind != "Completed" || link.Stage != 2 || link.Table != "unit_reqs") { Say(UiText.Get("Quests.OnlyStartCompletedRelationshipCanReconnect")); return; }
                    _replacement = link; Say(UiText.Get("Quests.ReconnectRelationshipArmed")); })));
        }
    }
    private void UpdateDraftLabels()
    {
        if (Current is not { } draft) return;
        var root = draft.Records.First(r => r.Table == "quest_contexts" && r.Id == draft.Id);
        var tags = _service.DraftTags(draft).ToArray(); var index = _workspace.Quests.FindIndex(q => q.Id == draft.Id);
        if (index >= 0) _workspace.Quests[index] = _workspace.Quests[index] with { Name = EntityValue.Format(root.Values["name"]), Level = EntityValue.Number(root, "level"), Tags = tags };
        var node = _chain.Nodes.FirstOrDefault(n => n.QuestId == draft.Id);
        if (node != null) { node.Title = EntityValue.Format(root.Values["name"]); node.Subtitle = UiText.Format("Quests.ChainNodeLevel", draft.Id, EntityValue.Number(root, "level")); node.Tags = string.Join(" · ", tags.Select(QuestTagRules.Label)); }
        QuestTitle.Text = EntityValue.Format(root.Values["name"]) + $" / #{draft.Id}";
        foreach (var visual in _detail.Nodes.Where(n => n.RecordKey != null))
            if (draft.Records.FirstOrDefault(r => r.Key == visual.RecordKey) is { Table: "quest_acts" } act && Payload(draft, act) is { } payload) visual.Subtitle = PayloadSummary(payload);
    }
    private void CompleteConnection(object? target)
    {
        var start = _pending; _pending = null;
        var replace = _replacement; _replacement = null;
        if (target is not QuestGraphPort end || start == null) { Say(UiText.Get("Quests.ConnectionCancelledUnchanged")); return; }
        if (start.Input == end.Input || start.Node.Scope != "chain" || end.Node.Scope != "chain") { Say(UiText.Get("Quests.ConnectCompletedToRequires")); return; }
        var from = start.Input ? end.Node.QuestId : start.Node.QuestId; var to = start.Input ? start.Node.QuestId : end.Node.QuestId;
        if (!CommitFields()) return;
        long? owner = replace?.Target == to ? replace.ComponentId : null;
        try
        {
            var components = _service.Draft(_workspace, to).Records.Where(r => r.Table == "quest_components" && EntityValue.Number(r, "component_kind_id") == 2).OrderBy(r => r.Id).ToArray();
            if (owner == null && components.Length > 1)
            {
                var choices = new ComboBox { ItemsSource = components.Select(c => new QuestFilterOption(c.Id, UiText.Format("Quests.StartComponentConditionChoice", c.Id, UiText.Get(QuestsService.Flag(c.Values.GetValueOrDefault("or_unit_reqs")) ? "Quests.MatchAnyLabel" : "Quests.MatchAllLabel")))).ToArray(), DisplayMemberPath = "Label", SelectedIndex = 0, Margin = new Thickness(0, 10, 0, 10) };
                var panel = new StackPanel { Margin = new Thickness(16) }; AddText(panel, UiText.Get("Quests.ChooseStartComponentHint")); panel.Children.Add(choices);
                var dialog = new Window { Title = UiText.Get("Quests.ConnectPrerequisiteDialogTitle"), Content = panel, Width = 430, SizeToContent = SizeToContent.Height, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner };
                var use = new Button { Content = UiText.Get("Quests.UseComponentButton") }; use.Click += (_, _) => dialog.DialogResult = true; panel.Children.Add(use);
                if (dialog.ShowDialog() != true) { Say(UiText.Get("Quests.ConnectionCancelledKept")); return; }
                owner = ((QuestFilterOption)choices.SelectedItem).Id;
            }
        }
        catch (Exception ex) { Say(ex.Message); return; }
        Mutate(() => { if (replace != null) _service.Disconnect(_workspace, replace); _service.Connect(_workspace, from, to, owner); });
    }
    private void RefreshDetail(bool preserveInspector = false)
    {
        if (!preserveInspector) { _commitFields.Clear(); Inspector.Children.Clear(); Rewards.Children.Clear(); _record = null; }
        _detail = new() { MoveStarted = new QuestAction(_ => Remember()), MoveCompleted = new QuestAction(_ => Say(UiText.Get("Quests.QuestNodesMoved"))) };
        DetailCanvas.DataContext = _detail;
        var draft = Current; if (draft == null) return;
        var root = draft.Records.Single(r => r.Table == "quest_contexts" && r.Id == draft.Id);
        QuestTitle.Text = EntityValue.Format(root.Values.GetValueOrDefault("name")) + $"  /  #{draft.Id}";
        var stages = new[] { 2L, 1L, 3L, 4L, 6L, 8L, 5L, 7L }.Where(stage => draft.Records.Any(r => r.Table == "quest_components" && EntityValue.Number(r, "component_kind_id") == stage)).ToArray();
        QuestGraphNode Node(string key, string title, string subtitle, double x, double y, EntityRecord? row)
        {
            var locationKey = $"{draft.Id}:{key}"; var position = _workspace.InternalPositions.GetValueOrDefault(locationKey);
            var node = new QuestGraphNode { Key = key, QuestId = draft.Id, Title = title, Subtitle = subtitle, RecordKey = row?.Key, Location = position is { Length: 2 } ? new(position[0], position[1]) : new(x, y) };
            node.AddPorts(); node.Select = _ => { if (!_rendering && CommitFields()) ShowRecord(row ?? root); };
            node.Move = n => _workspace.InternalPositions[locationKey] = [n.Location.X, n.Location.Y]; _detail.Nodes.Add(node); return node;
        }
        void Wire(QuestGraphNode a, QuestGraphNode b, string label) => _detail.Connections.Add(new(a.Outputs[0], b.Inputs[0], label));
        QuestGraphNode? previous = null;
        QuestGraphNode? failure = null;
        for (var i = 0; i < stages.Length; i++)
        {
            var stage = stages[i]; var x = i * 570; var components = draft.Records.Where(r => r.Table == "quest_components" && EntityValue.Number(r, "component_kind_id") == stage).OrderBy(r => r.Id).ToArray();
            var rule = stage == 4 && QuestsService.Flag(root.Values.GetValueOrDefault("selective")) ? UiText.Get("Quests.AnyActiveComponentRule") : UiText.Get("Quests.AllComponentsRule");
            var heading = Node("stage:" + stage, QuestsService.StageName(stage), rule, x, 0, null);
            if (stage == 5) failure = heading;
            if (previous != null && stage is not (5 or 7)) Wire(previous, heading, UiText.Get("Quests.NormalStageProgressionWire"));
            if (stage is not (5 or 7)) previous = heading;
            var y = 145d;
            foreach (var component in components)
            {
                var acts = draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Number(r, "quest_component_id") == component.Id).OrderBy(r => r.Id).ToArray();
                var requires = draft.Records.Count(r => r.Table == "unit_reqs" && EntityValue.Number(r, "owner_id") == component.Id);
                var node = Node(component.Key, UiText.Format("Quests.QuestComponentNumber", component.Id), UiText.Format("Quests.QuestComponentActsAndConditions", UiText.Get(stage is 2 or 6 ? "Quests.MatchAnyLabel" : "Quests.MatchAllLabel"), requires, UiText.Get(QuestsService.Flag(component.Values.GetValueOrDefault("or_unit_reqs")) ? "Quests.MatchAnyLabel" : "Quests.MatchAllLabel")), x, y, component);
                Wire(heading, node, UiText.Get("Quests.ComponentBelongsToStageWire"));
                foreach (var a in acts)
                {
                    var payload = Payload(draft, a); var label = payload == null ? UiText.Get("Quests.MissingActPayload") : PayloadSummary(payload);
                    var child = Node(a.Key, ActTitle(EntityValue.Format(a.Values["act_detail_type"])), label + (QuestsService.Flag(a.Values.GetValueOrDefault("enable")) ? "" : UiText.Get("Quests.DisabledSuffix")), x + 285, y, a);
                    Wire(node, child, UiText.Get("Quests.ActBelongsToComponentWire")); y += 140;
                }
                y += 140;
            }
        }
        var timers = draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")) == "QuestActCheckTimer" && QuestsService.Flag(r.Values.GetValueOrDefault("enable"))).ToArray();
        if (timers.Length > 0)
        {
            failure ??= Node("runtime:fail", QuestsService.StageName(5), UiText.Get("Quests.TimerExpiryRuntimeEvent"), 0, 600, null);
            foreach (var timer in timers)
                if (_detail.Nodes.FirstOrDefault(n => n.RecordKey == timer.Key) is { } from) _detail.Connections.Add(new(from.Outputs[0], failure.Inputs[0], UiText.Get("Quests.TimerTriggersFailQuestWire"), IsEvent: true));
        }
        if (!preserveInspector) { ShowRecord(root); RenderRewards(); }
    }
    private void New_Click(object sender, RoutedEventArgs e) => Mutate(() => _service.NewQuest(_workspace));
    private void Clone_Click(object sender, RoutedEventArgs e) { if (_workspace.SelectedId is { } id) Mutate(() => _service.CloneQuest(_workspace, id)); }
    private void Component_Click(object sender, RoutedEventArgs e) { if (Current is { } d && StageChoice.SelectedItem is QuestFilterOption { Id: { } stage }) { EntityRecord? created = null; Mutate(() => created = _service.AddComponent(_workspace, d, stage)); ShowCreated(created); } }
    private void Act_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } d || ActChoice.SelectedItem is not ActOption type) return;
        var component = _record?.Table == "quest_components" ? _record : d.Records.FirstOrDefault(r => r.Table == "quest_components" && r.Id == (_record is { Table: "quest_acts" } a ? EntityValue.Number(a, "quest_component_id") : 0));
        if (component == null) { Say(UiText.Get("Quests.SelectActOwnerHint")); return; }
        EntityRecord? created = null; Mutate(() => created = _service.AddAct(_workspace, d, component.Id, type.Type)); ShowCreated(created);
    }
    private void ShowCreated(EntityRecord? created) { if (created != null && Current?.Records.FirstOrDefault(r => r.Key == created.Key) is { } row) ShowRecord(row); }
    private void Settings_Click(object sender, RoutedEventArgs e) { if (CommitFields() && Current is { } d) ShowRecord(d.Records.First(r => r.Table == "quest_contexts" && r.Id == d.Id)); }
    private void FitChain_Click(object sender, RoutedEventArgs e) => ChainCanvas.FitToScreen();
    private void FitDetail_Click(object sender, RoutedEventArgs e) => DetailCanvas.FitToScreen();
    private void Undo_Click(object sender, RoutedEventArgs e)
    { if (!_busy && CommitFields() && _undo.TryPop(out var state)) { _redo.Push(_workspace.Serialize()); _workspace = QuestWorkspace.Deserialize(state); RefreshChain(); RefreshDetail(); Say(UiText.Get("Quests.UndoStatus")); } }
    private void Redo_Click(object sender, RoutedEventArgs e)
    { if (!_busy && CommitFields() && _redo.TryPop(out var state)) { _undo.Push(_workspace.Serialize()); _workspace = QuestWorkspace.Deserialize(state); RefreshChain(); RefreshDetail(); Say(UiText.Get("Quests.RedoStatus")); } }
    private void SaveWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (!CommitFields()) return;
        var dialog = new SaveFileDialog { Filter = UiText.Format("Quests.QuestWorkspaceFileFilterLabel", "*.quest-workspace.json") + "|*.quest-workspace.json", FileName = "quests.quest-workspace.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) { try { File.WriteAllText(dialog.FileName, CaptureState()); Say(UiText.Get("Quests.WorkspaceSaved")); } catch (Exception ex) { Say(ex.Message); } }
    }
    private void OpenWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (!CanClose()) return;
        var dialog = new OpenFileDialog { Filter = UiText.Format("Quests.QuestWorkspaceFileFilterLabel", "*.quest-workspace.json") + "|*.quest-workspace.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) try { RestoreState(File.ReadAllText(dialog.FileName)); _undo.Clear(); _redo.Clear(); Say(UiText.Get("Quests.WorkspaceRestored")); } catch (Exception ex) { Say(ex.Message); }
    }
    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!CommitFields()) return;
        await RunAsync(async () => { var work = QuestWorkspace.Deserialize(_workspace.Serialize()); await Task.Run(() => _service.ApplyWorkspace(work)); _workspace = work; _undo.Clear(); _redo.Clear(); if (_workspace.SelectedId is { } id) _service.Draft(_workspace, id); RefreshChain(); RefreshDetail(); Say(UiText.Get("Quests.QuestChangesApplied")); });
    }
    public string CaptureState()
    {
        CommitFields(); return JsonSerializer.Serialize(new SavedEditorState(_workspace.Serialize(), SearchText.Text, _appliedFilter,
            _tags.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToArray(), MatchAll.IsChecked == true, _searched ? Math.Max(500, _results.Count) : 0, _query));
    }
    public void RestoreState(string state)
    {
        using var json = JsonDocument.Parse(state);
        if (json.RootElement.TryGetProperty("Workspace", out _))
        {
            var saved = JsonSerializer.Deserialize<SavedEditorState>(state)!; _workspace = QuestWorkspace.Deserialize(saved.Workspace);
            SearchText.Text = saved.Query; _query = saved.AppliedQuery ?? saved.Query; _appliedFilter = saved.Applied;
            foreach (var (id, choice) in _tags) choice.IsChecked = saved.SelectedTags.Contains(id); MatchAll.IsChecked = saved.SelectedAll;
            _restoreResults = saved.ResultsCount;
        }
        else _workspace = QuestWorkspace.Deserialize(state);
        _undo.Clear(); _redo.Clear(); RefreshChain(); RefreshDetail();
        if (IsLoaded && _restoreResults > 0) _ = RestoreSearchAsync();
    }
    private async Task RestoreSearchAsync()
    {
        var count = _restoreResults; _restoreResults = 0; await SearchAsync(false);
        while (_hasMore && _results.Count < count) await SearchAsync(true);
    }
    public bool CanClose() => !_busy && CommitFields() && (!_workspace.Dirty || MessageBox.Show(Window.GetWindow(this), UiText.Get("Quests.CloseUnappliedQuestPrompt"), UiText.Get("Quests.QuestEditorDialogTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);
    public sealed record ActOption(string Type, string Label);
    public sealed record SavedEditorState(string Workspace, string Query, QuestSearchFilter Applied, string[] SelectedTags, bool SelectedAll, int ResultsCount = 500, string? AppliedQuery = null);
}
