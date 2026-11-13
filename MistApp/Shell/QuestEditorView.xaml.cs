// Author: AAmistAI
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
        try { action(); UpdateDraftLabels(); _undo.Push(before); _redo.Clear(); RefreshChain(); RefreshDetail(); Say("Draft changed. Apply database changes when ready, or save the workspace to keep a draft."); }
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
            SearchCount.Text = $"{_results.Count:N0} of {_total:N0} quests";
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
            RefreshChain(); RefreshDetail(); Say($"{work.Quests.Count:N0} quests in this workspace. Disconnected quests stay here until you start another workspace.");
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
            Completed = new QuestAction(CompleteConnection), MoveStarted = new QuestAction(_ => Remember()), MoveCompleted = new QuestAction(_ => Say("Layout changed. Save workspace to retain node positions."))
        };
        foreach (var box in _workspace.Quests)
        {
            var draft = _workspace.Drafts.FirstOrDefault(d => d.Id == box.Id);
            var root = draft?.Records.FirstOrDefault(r => r.Table == "quest_contexts" && r.Id == box.Id);
            var node = new QuestGraphNode { Key = "quest:" + box.Id, QuestId = box.Id, Scope = "chain", Title = root == null ? box.Name : EntityValue.Format(root.Values["name"]),
                Subtitle = $"#{box.Id}  /  Level {(root == null ? box.Level : EntityValue.Number(root, "level"))}", Tags = string.Join(" · ", box.Tags.Select(QuestTagRules.Label)), Location = new(box.X, box.Y) };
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
            _chain.Connections.Add(new(source.Outputs[0], target.Inputs[0], $"{link.Kind} / {QuestsService.StageName(link.Stage)} #{link.ComponentId}" + (link.Enabled ? "" : " (disabled)"), link,
                new QuestAction(_ => Mutate(() => _service.Disconnect(_workspace, link))),
                new QuestAction(_ => { if (link.Kind != "Completed" || link.Stage != 2 || link.Table != "unit_reqs") { Say("Only Start-stage Completed requirements can be rewired here. Other relation types remain editable in their act/condition inspector."); return; }
                    _replacement = link; Say("Reconnect armed. Drag an output to the new input. Cancel the wire to keep the original relationship."); })));
        }
    }
    private void UpdateDraftLabels()
    {
        if (Current is not { } draft) return;
        var root = draft.Records.First(r => r.Table == "quest_contexts" && r.Id == draft.Id);
        var tags = _service.DraftTags(draft).ToArray(); var index = _workspace.Quests.FindIndex(q => q.Id == draft.Id);
        if (index >= 0) _workspace.Quests[index] = _workspace.Quests[index] with { Name = EntityValue.Format(root.Values["name"]), Level = EntityValue.Number(root, "level"), Tags = tags };
        var node = _chain.Nodes.FirstOrDefault(n => n.QuestId == draft.Id);
        if (node != null) { node.Title = EntityValue.Format(root.Values["name"]); node.Subtitle = $"#{draft.Id} / Level {EntityValue.Number(root, "level")}"; node.Tags = string.Join(" · ", tags.Select(QuestTagRules.Label)); }
        QuestTitle.Text = EntityValue.Format(root.Values["name"]) + $" / #{draft.Id}";
        foreach (var visual in _detail.Nodes.Where(n => n.RecordKey != null))
            if (draft.Records.FirstOrDefault(r => r.Key == visual.RecordKey) is { Table: "quest_acts" } act && Payload(draft, act) is { } payload) visual.Subtitle = PayloadSummary(payload);
    }
    private void CompleteConnection(object? target)
    {
        var start = _pending; _pending = null;
        var replace = _replacement; _replacement = null;
        if (target is not QuestGraphPort end || start == null) { Say("Connection cancelled. The original relationship is unchanged."); return; }
        if (start.Input == end.Input || start.Node.Scope != "chain" || end.Node.Scope != "chain") { Say("Connect a quest's Completed output to another quest's Requires input."); return; }
        var from = start.Input ? end.Node.QuestId : start.Node.QuestId; var to = start.Input ? start.Node.QuestId : end.Node.QuestId;
        if (!CommitFields()) return;
        long? owner = replace?.Target == to ? replace.ComponentId : null;
        try
        {
            var components = _service.Draft(_workspace, to).Records.Where(r => r.Table == "quest_components" && EntityValue.Number(r, "component_kind_id") == 2).OrderBy(r => r.Id).ToArray();
            if (owner == null && components.Length > 1)
            {
                var choices = new ComboBox { ItemsSource = components.Select(c => new QuestFilterOption(c.Id, $"Start #{c.Id} / {(QuestsService.Flag(c.Values.GetValueOrDefault("or_unit_reqs")) ? "ANY" : "ALL")} conditions")).ToArray(), DisplayMemberPath = "Label", SelectedIndex = 0, Margin = new Thickness(0, 10, 0, 10) };
                var panel = new StackPanel { Margin = new Thickness(16) }; AddText(panel, "Choose the Start component that will own this condition."); panel.Children.Add(choices);
                var dialog = new Window { Title = "Connect quest prerequisite", Content = panel, Width = 430, SizeToContent = SizeToContent.Height, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner };
                var use = new Button { Content = "Use component" }; use.Click += (_, _) => dialog.DialogResult = true; panel.Children.Add(use);
                if (dialog.ShowDialog() != true) { Say("Connection cancelled. Original relationship kept."); return; }
                owner = ((QuestFilterOption)choices.SelectedItem).Id;
            }
        }
        catch (Exception ex) { Say(ex.Message); return; }
        Mutate(() => { if (replace != null) _service.Disconnect(_workspace, replace); _service.Connect(_workspace, from, to, owner); });
    }
    private void RefreshDetail(bool preserveInspector = false)
    {
        if (!preserveInspector) { _commitFields.Clear(); Inspector.Children.Clear(); Rewards.Children.Clear(); _record = null; }
        _detail = new() { MoveStarted = new QuestAction(_ => Remember()), MoveCompleted = new QuestAction(_ => Say("Quest node positions changed; execution order is unchanged.")) };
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
            var rule = stage == 4 && QuestsService.Flag(root.Values.GetValueOrDefault("selective")) ? "ANY active component" : "ALL components";
            var heading = Node("stage:" + stage, QuestsService.StageName(stage), rule, x, 0, null);
            if (stage == 5) failure = heading;
            if (previous != null && stage is not (5 or 7)) Wire(previous, heading, "Normal stage progression; missing stages skipped");
            if (stage is not (5 or 7)) previous = heading;
            var y = 145d;
            foreach (var component in components)
            {
                var acts = draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Number(r, "quest_component_id") == component.Id).OrderBy(r => r.Id).ToArray();
                var requires = draft.Records.Count(r => r.Table == "unit_reqs" && EntityValue.Number(r, "owner_id") == component.Id);
                var node = Node(component.Key, $"Component #{component.Id}", $"{(stage is 2 or 6 ? "ANY" : "ALL")} acts / {requires} conditions ({(QuestsService.Flag(component.Values.GetValueOrDefault("or_unit_reqs")) ? "ANY" : "ALL")})", x, y, component);
                Wire(heading, node, "Component belongs to stage");
                foreach (var a in acts)
                {
                    var payload = Payload(draft, a); var label = payload == null ? "Missing payload" : PayloadSummary(payload);
                    var child = Node(a.Key, ActTitle(EntityValue.Format(a.Values["act_detail_type"])), label + (QuestsService.Flag(a.Values.GetValueOrDefault("enable")) ? "" : " (disabled)"), x + 285, y, a);
                    Wire(node, child, "Act belongs to component"); y += 140;
                }
                y += 140;
            }
        }
        var timers = draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")) == "QuestActCheckTimer" && QuestsService.Flag(r.Values.GetValueOrDefault("enable"))).ToArray();
        if (timers.Length > 0)
        {
            failure ??= Node("runtime:fail", "Fail", "Timer expiry / runtime event", 0, 600, null);
            foreach (var timer in timers)
                if (_detail.Nodes.FirstOrDefault(n => n.RecordKey == timer.Key) is { } from) _detail.Connections.Add(new(from.Outputs[0], failure.Inputs[0], "Timer expiry calls FailQuest", IsEvent: true));
        }
        if (!preserveInspector) { ShowRecord(root); RenderRewards(); }
    }
    private EntityRecord? Payload(QuestDraft draft, EntityRecord act)
    {
        var type = EntityValue.Format(act.Values.GetValueOrDefault("act_detail_type"));
        return _service.Profile.Dispatches[0].Tables.TryGetValue(type, out var table) ? draft.Records.FirstOrDefault(r => r.Table == table && r.Id == EntityValue.Number(act, "act_detail_id")) : null;
    }
    private string PayloadSummary(EntityRecord row)
    {
        using var info = _service.OpenInformation();
        foreach (var (col, table) in new[] { ("quest_monster_group_id", "quest_monster_groups"), ("npc_id", "npcs"), ("item_id", "items") })
            if (EntityValue.Number(row, col) is var id && id > 0) return info.Resolve(new(table, id)).Name + (row.Values.ContainsKey("count") ? $" × {EntityValue.Number(row, "count")}" : "");
        if (row.Values.ContainsKey("exp")) return $"{EntityValue.Number(row, "exp"):N0} XP";
        if (row.Values.ContainsKey("amount")) return Money(EntityValue.Number(row, "amount"));
        if (row.Values.ContainsKey("limit_time")) return $"{EntityValue.Number(row, "limit_time") / 1000d:N0}s / expiry fails quest";
        return row.Label;
    }
    private void ShowRecord(EntityRecord row)
    {
        _record = row; _commitFields.Clear(); Inspector.Children.Clear();
        var draft = Current!;
        AddText(Inspector, row.Table == "quest_contexts" ? "Quest settings" : row.Label, true);
        if (row.Table == "quest_components")
        {
            foreach (var requirement in draft.Records.Where(r => r.Table == "unit_reqs" && EntityValue.Number(r, "owner_id") == row.Id).ToArray())
            {
                var show = new Button { Content = QuestsService.RequirementState(EntityValue.Number(requirement, "kind_id")) + $" #{EntityValue.Number(requirement, "value1")}", Margin = new Thickness(0, 3, 0, 3) };
                show.Click += (_, _) => { if (CommitFields()) ShowRecord(requirement); }; Inspector.Children.Add(show);
            }
            foreach (var text in draft.Records.Where(r => r.Table == "quest_component_texts" && EntityValue.Number(r, "quest_component_id") == row.Id))
            {
                var button = new Button { Content = "Edit stage text #" + text.Id, Margin = new Thickness(0, 3, 0, 3) };
                button.Click += (_, _) => { if (CommitFields()) ShowRecord(text); }; Inspector.Children.Add(button);
            }
        }
        var editRows = new List<EntityRecord> { row };
        if (row.Table == "quest_acts")
        {
            if (QuestTagRules.SupportWarning(EntityValue.Format(row.Values.GetValueOrDefault("act_detail_type"))) is { } warning) AddText(Inspector, warning);
            if (Payload(draft, row) is { } payload) editRows.Add(payload); else AddText(Inspector, "Missing act payload. Inspect Browse before applying.");
            var local = new Button { Content = "Make local act copy", ToolTip = "Copies the payload so a shared act definition is not edited for other quests.", Margin = new Thickness(0, 5, 0, 5) };
            local.Click += (_, _) => Mutate(() => _service.MakeActLocal(_workspace, draft, row)); Inspector.Children.Add(local);
            var remove = new Button { Content = "Remove act", Margin = new Thickness(0, 3, 0, 5) }; remove.Click += (_, _) => Mutate(() => _service.RemoveAct(draft, row)); Inspector.Children.Add(remove);
        }
        if (row.Table == "quest_contexts")
            foreach (var text in draft.Records.Where(r => r.Table == "quest_context_texts" || r.Table == "localized_texts" && EntityValue.Format(r.Values.GetValueOrDefault("tbl_name")) == "quest_contexts"))
            {
                var button = new Button { Content = "Text / translation #" + text.Id, Margin = new Thickness(0, 3, 0, 3) };
                button.Click += (_, _) => { if (CommitFields()) ShowRecord(text); }; Inspector.Children.Add(button);
            }
        var presentations = _service.GetFieldPresentations(new(draft.Id, "", editRows, []));
        foreach (var record in editRows)
        {
            var shared = _service.Profile.Dispatches[0].Tables.Values.Contains(record.Table) && _service.IsSharedPayload(record);
            if (shared) AddText(Inspector, "Shared payload - make a local act copy to edit safely.");
            foreach (var col in record.Columns.Where(col => !_service.IsReadOnly(record, col)))
            {
                AddText(Inspector, col.Name switch { "detail_id" => "Quest kind", "degree" => "Reward degree", "selective" => "Any Progress component (selective)", "let_it_done" => "Early completion / overachievement", "or_unit_reqs" => "Match any condition", "quest_monster_group_id" => "Monster group", "limit_time" => "Time limit (milliseconds)", _ => QuestsService.InfoLabel(col.Name) });
                var value = record.Values.GetValueOrDefault(col.Name);
                var nullable = new CheckBox { Content = "NULL", IsChecked = value is null, IsEnabled = !col.NotNull && !shared, Margin = new Thickness(0, 0, 0, 4) };
                FrameworkElement input; Func<string> text;
                var presentation = presentations.GetValueOrDefault(record.Table + "." + col.Name);
                if (presentation?.Definition.EnumTable != null)
                {
                    var picker = new EnumPicker { Options = presentation.Options, Value = EntityValue.Format(value), IsEnabled = !shared };
                    input = picker; text = () => picker.Value;
                }
                else if (col.Type.Contains("bool", StringComparison.OrdinalIgnoreCase) || col.Name == "enable" || col.Name == "or_unit_reqs")
                {
                    var check = new CheckBox { Content = "Enabled", IsChecked = QuestsService.Flag(value), IsEnabled = !shared }; input = check;
                    text = () => col.Type.Contains("int", StringComparison.OrdinalIgnoreCase) ? check.IsChecked == true ? "1" : "0" : check.IsChecked == true ? "t" : "f";
                }
                else
                {
                    var box = new TextBox { Text = EntityValue.Format(value), AcceptsReturn = col.Name is "text" or "en_us", TextWrapping = TextWrapping.Wrap, MinHeight = col.Name is "text" or "en_us" ? 60 : 0, IsReadOnly = shared };
                    input = box; text = () => box.Text;
                }
                input.Margin = new Thickness(0, 0, 0, 3); input.ToolTip = presentation?.Definition.Description;
                Inspector.Children.Add(input); if (!col.NotNull) Inspector.Children.Add(nullable);
                if (input is TextBox edit) edit.TextChanged += (_, _) => nullable.IsChecked = false;
                else if (input is EnumPicker enumPicker) enumPicker.SelectionChanged += (_, _) => nullable.IsChecked = false;
                else if (input is CheckBox boolean) boolean.Click += (_, _) => nullable.IsChecked = false;
                bool Commit()
                {
                    if (shared) return true;
                    var next = text(); var isNull = nullable.IsChecked == true;
                    var previous = record.Values.GetValueOrDefault(col.Name);
                    if ((previous is null) == isNull && (isNull || EntityValue.Format(previous) == next)) return true;
                    var before = _workspace.Serialize();
                    try { _service.SetField(draft, record, col, next, isNull); _service.SynchronizeDraftLinks(_workspace, draft); UpdateDraftLabels(); RefreshConnections();
                        if (col.Name is "component_kind_id" or "selective" or "or_unit_reqs") RefreshDetail(true);
                        _undo.Push(before); _redo.Clear(); ApplyButton.IsEnabled = _workspace.Dirty; UpdateRewardNumbers(); return true; }
                    catch (Exception ex) { Say(ex.Message); return false; }
                }
                _commitFields.Add(Commit);
                input.LostKeyboardFocus += (_, _) => Commit();
                var referenceTable = presentation?.Definition.ReferenceTable;
                if (record.Table == "unit_reqs" && col.Name == "value1" && EntityValue.Number(record, "kind_id") is 31 or 32 or 33 or 36 or 37 or 72 or 73) referenceTable = "quest_contexts";
                if (referenceTable is { } table)
                {
                    var reference = new Button { Content = "Choose " + table.Replace('_', ' '), Margin = new Thickness(0, 0, 0, 6), IsEnabled = !shared };
                    if (long.TryParse(EntityValue.Format(value), out var refId) && refId > 0)
                    {
                        using var reader = _service.OpenInformation(); var info = reader.Resolve(new(table, refId)); reference.Content = info.Name + "  /  Change...";
                    }
                    reference.Click += (_, _) =>
                    {
                        if (!CommitFields()) return;
                        var dialog = new QuestReferenceWindow(_service, table) { Owner = Window.GetWindow(this) };
                        if (dialog.ShowDialog() == true && dialog.SelectedId is { } chosen)
                            Mutate(() => _service.SetField(draft, record, col, chosen.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    };
                    Inspector.Children.Add(reference);
                    if (table == "quest_monster_groups" && long.TryParse(EntityValue.Format(value), out var group))
                    {
                        using var reader = _service.OpenInformation();
                        foreach (var npc in _service.MonsterGroupMembers(group)) AddText(Inspector, "  " + reader.Resolve(new("npcs", npc)).Name + $"  #{npc}");
                    }
                }
            }
        }
    }
    private void RenderRewards()
    {
        Rewards.Children.Clear(); _rewardDefaults.Clear(); _rewardButtons.Clear(); if (Current is not { } draft) return;
        var root = draft.Records.First(r => r.Table == "quest_contexts" && r.Id == draft.Id);
        var defaults = _service.StandardReward(EntityValue.Number(root, "level"), EntityValue.Number(root, "degree"));
        var bar = new WrapPanel(); AddText(Rewards, "Rewards", true);
        foreach (var (type, amount, label) in new[] { ("QuestActSupplyExp", defaults.Xp, "XP"), ("QuestActSupplyCopper", defaults.Copper, "Money") })
        {
            var explicitActs = draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")) == type && Payload(draft, r) != null).ToArray();
            var standard = new TextBlock { Text = "Standard " + label + ": " + (amount is null ? "unavailable" : type == "QuestActSupplyExp" ? $"{amount:N0}" : Money(amount.Value)), Margin = new Thickness(0, 3, 18, 3) };
            standard.SetResourceReference(TextBlock.ForegroundProperty, explicitActs.Length > 0 ? "Theme.TextDim" : "Theme.Text");
            if (explicitActs.Length > 0) standard.TextDecorations = TextDecorations.Strikethrough;
            bar.Children.Add(standard);
            _rewardDefaults[type] = standard;
            foreach (var a in explicitActs)
            {
                var button = new Button { Content = "Explicit " + label + ": " + PayloadSummary(Payload(draft, a)!), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 3) };
                button.Click += (_, _) => { if (CommitFields()) ShowRecord(a); }; bar.Children.Add(button);
                _rewardButtons[a.Id] = button;
            }
            var add = new Button { Content = "+ " + label, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 12, 3) };
            add.Click += (_, _) => { EntityRecord? created = null; Mutate(() => { var owner = draft.Records.FirstOrDefault(r => r.Table == "quest_components" && EntityValue.Number(r, "component_kind_id") == 8) ?? _service.AddComponent(_workspace, draft, 8); created = _service.AddAct(_workspace, draft, owner.Id, type); }); ShowCreated(created); }; bar.Children.Add(add);
        }
        Rewards.Children.Add(bar);
        using var information = _service.OpenInformation();
        foreach (var a in draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")) is "QuestActSupplyItem" or "QuestActSupplySelectiveItem"))
        {
            if (Payload(draft, a) is not { } payload) continue;
            var item = information.Resolve(new("items", EntityValue.Number(payload, "item_id")));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (_icons?.Load(item.Icon) is { } bitmap) row.Children.Add(new Image { Source = MistModules.Items.Layout.DdsBitmap.Create(bitmap), Width = 22, Height = 22, Margin = new Thickness(0, 0, 6, 0) });
            var component = draft.Records.First(r => r.Table == "quest_components" && r.Id == EntityValue.Number(a, "quest_component_id"));
            row.Children.Add(new TextBlock { Text = item.Name + $" × {EntityValue.Number(payload, "count")} / {QuestsService.StageName(EntityValue.Number(component, "component_kind_id"))}" +
                (EntityValue.Format(a.Values["act_detail_type"]) == "QuestActSupplySelectiveItem" ? " / choose one" : "") + (QuestsService.Flag(a.Values.GetValueOrDefault("enable")) ? "" : " (disabled)"), VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(0, 3, 0, 0) };
            button.Click += (_, _) => { if (CommitFields()) ShowRecord(a); }; Rewards.Children.Add(button);
        }
        UpdateRewardNumbers();
    }
    private void UpdateRewardNumbers()
    {
        if (Current is not { } draft) return;
        var root = draft.Records.First(r => r.Table == "quest_contexts" && r.Id == draft.Id);
        var defaults = _service.StandardReward(EntityValue.Number(root, "level"), EntityValue.Number(root, "degree"));
        foreach (var (type, standard) in _rewardDefaults)
        {
            var acts = draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")) == type && Payload(draft, r) != null).ToArray();
            var replaced = acts.Any(a => QuestsService.Flag(a.Values.GetValueOrDefault("enable")));
            var amount = type == "QuestActSupplyExp" ? defaults.Xp : defaults.Copper;
            standard.Text = "Standard " + (type == "QuestActSupplyExp" ? "XP: " : "money: ") + (amount is null ? "unavailable" : type == "QuestActSupplyExp" ? $"{amount:N0}" : Money(amount.Value));
            standard.SetResourceReference(TextBlock.ForegroundProperty, replaced ? "Theme.TextDim" : "Theme.Text");
            standard.TextDecorations = replaced ? TextDecorations.Strikethrough : null;
            foreach (var a in acts) if (_rewardButtons.TryGetValue(a.Id, out var button)) button.Content = "Explicit " + (type == "QuestActSupplyExp" ? "XP: " : "money: ") + PayloadSummary(Payload(draft, a)!) + (QuestsService.Flag(a.Values.GetValueOrDefault("enable")) ? "" : " (disabled)");
        }
    }
    private static void AddText(Panel parent, string value, bool heading = false) => parent.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, heading ? 5 : 3, 0, 5) });
    private static string Money(long copper) => $"{copper / 10000}g {copper % 10000 / 100}s {copper % 100}c";
    private static string ActTitle(string type) => QuestsService.InfoLabel(type.Replace("QuestAct", "").Replace("Obj", "").Replace("Con", ""));
    private void New_Click(object sender, RoutedEventArgs e) => Mutate(() => _service.NewQuest(_workspace));
    private void Clone_Click(object sender, RoutedEventArgs e) { if (_workspace.SelectedId is { } id) Mutate(() => _service.CloneQuest(_workspace, id)); }
    private void Component_Click(object sender, RoutedEventArgs e) { if (Current is { } d && StageChoice.SelectedItem is QuestFilterOption { Id: { } stage }) { EntityRecord? created = null; Mutate(() => created = _service.AddComponent(_workspace, d, stage)); ShowCreated(created); } }
    private void Act_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } d || ActChoice.SelectedItem is not ActOption type) return;
        var component = _record?.Table == "quest_components" ? _record : d.Records.FirstOrDefault(r => r.Table == "quest_components" && r.Id == (_record is { Table: "quest_acts" } a ? EntityValue.Number(a, "quest_component_id") : 0));
        if (component == null) { Say("Select the component that will own the new act."); return; }
        EntityRecord? created = null; Mutate(() => created = _service.AddAct(_workspace, d, component.Id, type.Type)); ShowCreated(created);
    }
    private void ShowCreated(EntityRecord? created) { if (created != null && Current?.Records.FirstOrDefault(r => r.Key == created.Key) is { } row) ShowRecord(row); }
    private void Settings_Click(object sender, RoutedEventArgs e) { if (CommitFields() && Current is { } d) ShowRecord(d.Records.First(r => r.Table == "quest_contexts" && r.Id == d.Id)); }
    private void FitChain_Click(object sender, RoutedEventArgs e) => ChainCanvas.FitToScreen();
    private void FitDetail_Click(object sender, RoutedEventArgs e) => DetailCanvas.FitToScreen();
    private void Undo_Click(object sender, RoutedEventArgs e)
    { if (!_busy && CommitFields() && _undo.TryPop(out var state)) { _redo.Push(_workspace.Serialize()); _workspace = QuestWorkspace.Deserialize(state); RefreshChain(); RefreshDetail(); Say("Undo."); } }
    private void Redo_Click(object sender, RoutedEventArgs e)
    { if (!_busy && CommitFields() && _redo.TryPop(out var state)) { _undo.Push(_workspace.Serialize()); _workspace = QuestWorkspace.Deserialize(state); RefreshChain(); RefreshDetail(); Say("Redo."); } }
    private void SaveWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (!CommitFields()) return;
        var dialog = new SaveFileDialog { Filter = "Quest workspace (*.quest-workspace.json)|*.quest-workspace.json", FileName = "quests.quest-workspace.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) { try { File.WriteAllText(dialog.FileName, CaptureState()); Say("Workspace saved, including disconnected quests, positions and unapplied changes."); } catch (Exception ex) { Say(ex.Message); } }
    }
    private void OpenWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (!CanClose()) return;
        var dialog = new OpenFileDialog { Filter = "Quest workspace (*.quest-workspace.json)|*.quest-workspace.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) try { RestoreState(File.ReadAllText(dialog.FileName)); _undo.Clear(); _redo.Clear(); Say("Workspace restored. Apply will reject stale database snapshots."); } catch (Exception ex) { Say(ex.Message); }
    }
    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!CommitFields()) return;
        await RunAsync(async () => { var work = QuestWorkspace.Deserialize(_workspace.Serialize()); await Task.Run(() => _service.ApplyWorkspace(work)); _workspace = work; _undo.Clear(); _redo.Clear(); if (_workspace.SelectedId is { } id) _service.Draft(_workspace, id); RefreshChain(); RefreshDetail(); Say("Quest changes applied in one transaction."); });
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
    public bool CanClose() => !_busy && CommitFields() && (!_workspace.Dirty || MessageBox.Show(Window.GetWindow(this), "This workspace has unapplied quest changes. Save workspace first to keep them. Close without applying?", "Quest editor", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);
    public sealed record ActOption(string Type, string Label);
    public sealed record SavedEditorState(string Workspace, string Query, QuestSearchFilter Applied, string[] SelectedTags, bool SelectedAll, int ResultsCount = 500, string? AppliedQuery = null);
}
