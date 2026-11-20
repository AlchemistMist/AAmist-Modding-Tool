// Author: AAmistAI
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistCore.Db.App;
using MistModules.Contracts;
using MistModules.Items.Layout;
using MistModules.Npcs.Services;
using MistUi.Blender;

namespace MistApp.Shell;

public sealed class SummonsView : UserControl, IDataWindowSessionContent
{
    private const int BatchSize = 500;
    private static readonly string[] TypeLabels = ["All types", "Mounts", "Battle Pets", "NPCs"];
    private readonly SummonCatalogue catalogue;
    private readonly AppDatabase appDb;
    private readonly IconLoader icons;
    private readonly TextBox search = new() { ToolTip = "Search models, NPC names, summon items, groups, or notes" };
    private readonly ComboBox type = new(), family = new(), groups = new();
    private readonly DataGrid list = new() { AutoGenerateColumns = false, IsReadOnly = true,
        CanUserAddRows = false, CanUserReorderColumns = false, SelectionMode = DataGridSelectionMode.Single,
        SelectionUnit = DataGridSelectionUnit.FullRow, HeadersVisibility = DataGridHeadersVisibility.Column };
    private readonly ObservableCollection<ModelRow> rows = [];
    private readonly TextBlock count = new(), title = new() { FontWeight = FontWeights.SemiBold },
        armourStatus = new() { TextWrapping = TextWrapping.Wrap },
        annotationStatus = new() { TextWrapping = TextWrapping.Wrap },
        previewStatus = new() { Text = "Select a model, then open the Blender preview.", TextWrapping = TextWrapping.Wrap };
    private readonly TextBox groupName = new() { IsEnabled = false }, notes = new() { IsEnabled = false, AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap, Height = 75, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Button save = new() { Content = "Save group and notes", IsEnabled = false },
        openPreview = new() { Content = "Open Blender preview", IsEnabled = false },
        bare = new() { Content = "Show bare model", IsEnabled = false };
    private readonly StackPanel armour = new();
    private readonly BlenderFrameView viewport = new() { Visibility = Visibility.Hidden };
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private readonly Dictionary<long, SummonModelAnnotation> annotations = [], drafts = [];
    private readonly Dictionary<long, SummonArmour> equipped = [];
    private readonly Dictionary<SummonArmour, ToggleButton> armourButtons = [];
    private IReadOnlyList<SummonModel> models = [];
    private ModelRow[] matches = [];
    private SummonModel? selected;
    private NativeBlenderSession? native;
    private string? executable;
    private long? lastRenderedModel;
    private int selectionVersion, renderVersion;
    private bool initialized, changing, filling, rendering, syncingArmour;
    private SessionState? pendingState;
    private ResultColumn sortColumn;
    private bool sortDescending;

    public SummonsView(SummonCatalogue catalogue, AppDatabase appDb, IconLoader icons)
    {
        this.catalogue = catalogue;
        this.appDb = appDb;
        this.icons = icons;

        var root = new Grid { Margin = new Thickness(8) };
        root.ColumnDefinitions.Add(new() { Width = new GridLength(380), MinWidth = 235 });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(5) });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(2, GridUnitType.Star), MinWidth = 225 });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(5) });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(280), MinWidth = 170 });
        Content = root;

        var browser = new DockPanel();
        var filters = new StackPanel();
        AddField(filters, "Search", search);
        AddField(filters, "Type", type);
        AddField(filters, "Family", family);
        AddField(filters, "Group", groups);
        filters.Margin = new Thickness(0, 0, 0, 6);
        DockPanel.SetDock(filters, Dock.Top);
        browser.Children.Add(filters);
        count.Margin = new Thickness(2, 5, 2, 0);
        DockPanel.SetDock(count, Dock.Bottom);
        browser.Children.Add(count);
        MakeList();
        browser.Children.Add(list);
        Place(root, browser, 0);

        var preview = new DockPanel { Margin = new Thickness(7, 0, 7, 0) };
        var previewBar = new StackPanel();
        previewBar.Children.Add(title);
        var actions = new WrapPanel { Margin = new Thickness(0, 5, 0, 5) };
        actions.Children.Add(openPreview);
        bare.Margin = new Thickness(5, 0, 0, 0);
        actions.Children.Add(bare);
        previewBar.Children.Add(actions);
        previewBar.Children.Add(previewStatus);
        DockPanel.SetDock(previewBar, Dock.Top);
        preview.Children.Add(previewBar);
        preview.Children.Add(viewport);
        Place(root, preview, 2);

        var side = new DockPanel();
        var editor = new StackPanel();
        AddField(editor, "Model group (blank = Ungrouped)", groupName);
        AddField(editor, "Model notes", notes);
        editor.Children.Add(save);
        editor.Children.Add(annotationStatus);
        DockPanel.SetDock(editor, Dock.Bottom);
        side.Children.Add(editor);
        var armourHeader = new StackPanel { Margin = new Thickness(0, 0, 0, 5) };
        armourHeader.Children.Add(new TextBlock { Text = "Pet armour", FontWeight = FontWeights.SemiBold });
        armourStatus.Text = "Select a model to see its armour.";
        armourHeader.Children.Add(armourStatus);
        DockPanel.SetDock(armourHeader, Dock.Top);
        side.Children.Add(armourHeader);
        side.Children.Add(new ScrollViewer { Content = armour, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Place(root, side, 4);
        foreach (var column in new[] { 1, 3 })
        {
            var splitter = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Columns };
            splitter.SetResourceReference(BackgroundProperty, "Theme.PanelBackground");
            Place(root, splitter, column);
        }

        type.ItemsSource = TypeLabels;
        search.TextChanged += (_, _) => Refresh();
        type.SelectionChanged += (_, _) => Refresh();
        family.SelectionChanged += (_, _) => Refresh();
        groups.SelectionChanged += (_, _) => Refresh();
        list.SelectionChanged += async (_, _) => { if (!changing) await SelectAsync((list.SelectedItem as ModelRow)?.Model); };
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (!filling && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 10) AppendBatch();
        }));
        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(list, source) is DataGridRow { IsSelected: true })
                ClearArmour();
        };
        groupName.TextChanged += (_, _) => DraftAnnotation();
        notes.TextChanged += (_, _) => DraftAnnotation();
        saveTimer.Tick += (_, _) => FlushAnnotations();
        save.Click += (_, _) => FlushAnnotations();
        openPreview.Click += (_, _) =>
        {
            executable ??= BlenderExecutablePicker.SelectExecutable();
            if (executable != null) QueuePreview(forceFit: true);
        };
        bare.Click += (_, _) => ClearArmour();
        Loaded += async (_, _) =>
        {
            if (!initialized) await InitializeAsync();
            if (executable != null && IsLoaded && native == null) QueuePreview();
        };
        Unloaded += (_, _) => ReleasePreview();
    }

    private void MakeList()
    {
        list.ItemsSource = rows;
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(list, true);
        AddColumn("Name", nameof(ModelRow.Label), new(2, DataGridLengthUnitType.Star), 100);
        AddColumn("Model ID", nameof(ModelRow.ModelId), new(66), 59);
        AddColumn("Group", nameof(ModelRow.GroupLabel), new(1, DataGridLengthUnitType.Star), 72);
        AddColumn("Family", nameof(ModelRow.FamilyLabel), new(1, DataGridLengthUnitType.Star), 64);
        list.LoadingRow += (_, e) =>
        {
            e.Row.SetBinding(ToolTipProperty, new Binding(nameof(ModelRow.Hover)));
            ToolTipService.SetShowDuration(e.Row, 30000);
        };
        list.Sorting += (_, e) =>
        {
            e.Handled = true;
            var column = (ResultColumn)e.Column.DisplayIndex;
            sortDescending = column == sortColumn && !sortDescending;
            sortColumn = column;
            Refresh();
        };
    }

    private void AddColumn(string header, string property, DataGridLength width, double minimum)
    {
        var text = new Style(typeof(TextBlock));
        text.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        list.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(property), SortMemberPath = property,
            ElementStyle = text, Width = width, MinWidth = minimum });
    }

    private async Task InitializeAsync()
    {
        initialized = true;
        count.Text = "Loading models...";
        try
        {
            models = await Task.Run(catalogue.ReadModels);
            foreach (var pair in appDb.ReadSummonModelAnnotations()) annotations.Add(pair.Key, pair.Value);
            ApplyState(pendingState ?? new("", "Mounts", null, null, null));
            pendingState = null;
        }
        catch (Exception error)
        {
            count.Text = "Could not load models.";
            previewStatus.Text = error.Message;
        }
    }

    private void SetChoices()
    {
        var oldFamily = (family.SelectedItem as FilterChoice)?.Value;
        var oldGroup = (groups.SelectedItem as FilterChoice)?.Value;
        family.ItemsSource = new[] { new FilterChoice("All families", null) }.Concat(models.SelectMany(m => m.Families)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Select(s => new FilterChoice(s, s))).ToArray();
        groups.ItemsSource = new[] { new FilterChoice("All groups", null), new FilterChoice("Ungrouped", "") }
            .Concat(models.Select(m => Annotation(m.Id).Group).Where(s => s.Length != 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
                .Select(s => new FilterChoice(s == "Ungrouped" ? "Ungrouped (named group)" : s, s))).ToArray();
        PickChoice(family, oldFamily);
        PickChoice(groups, oldGroup);
    }

    private void Refresh(long? keepId = null)
    {
        if (changing) return;
        keepId ??= selected?.Id;
        changing = true;
        try
        {
            var kind = type.SelectedIndex switch { 1 => SummonKind.Mount, 2 => SummonKind.BattlePet, 3 => SummonKind.Npc, _ => (SummonKind)0 };
            var group = (groups.SelectedItem as FilterChoice)?.Value;
            var familyName = (family.SelectedItem as FilterChoice)?.Value;
            var query = search.Text.Trim();
            var filtered = models.Where(m => (kind == 0 || (m.Kinds & kind) != 0) &&
                    (familyName == null || m.Families.Contains(familyName, StringComparer.OrdinalIgnoreCase)))
                .Select(m => new ModelRow(m, Annotation(m.Id).Group))
                .Where(r => (group == null || r.Group.Equals(group, StringComparison.OrdinalIgnoreCase)) &&
                    r.Matches(query, Annotation(r.Model.Id).Notes));
            IOrderedEnumerable<ModelRow> SortText(Func<ModelRow, string> key) => sortDescending
                ? filtered.OrderByDescending(key, StringComparer.OrdinalIgnoreCase)
                : filtered.OrderBy(key, StringComparer.OrdinalIgnoreCase);
            var sorted = sortColumn switch
            {
                ResultColumn.ModelId => sortDescending ? filtered.OrderByDescending(r => r.ModelId) : filtered.OrderBy(r => r.ModelId),
                ResultColumn.Group => SortText(r => r.GroupLabel),
                ResultColumn.Family => SortText(r => r.FamilyLabel),
                _ => SortText(r => r.Label)
            };
            matches = sorted.ThenBy(r => r.Label, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.ModelId).ToArray();
            foreach (var column in list.Columns)
                column.SortDirection = column.DisplayIndex == (int)sortColumn
                    ? sortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending : null;
            list.SelectedIndex = -1;
            rows.Clear();
            AppendBatch();
            var index = keepId == null ? -1 : Array.FindIndex(matches, r => r.Model.Id == keepId);
            while (index >= rows.Count) AppendBatch();
            if (index >= 0)
            {
                list.SelectedIndex = index;
                list.ScrollIntoView(rows[index]);
            }
            else if (rows.Count > 0) list.ScrollIntoView(rows[0]);
        }
        finally { changing = false; }
        var next = (list.SelectedItem as ModelRow)?.Model;
        if (next?.Id != selected?.Id) _ = SelectAsync(next);
    }

    private void AppendBatch()
    {
        filling = true;
        try
        {
            var end = Math.Min(rows.Count + BatchSize, matches.Length);
            while (rows.Count < end) rows.Add(matches[rows.Count]);
            count.Text = rows.Count < matches.Length ? $"{rows.Count:N0} of {matches.Length:N0} models" : $"{matches.Length:N0} models";
        }
        finally { filling = false; }
    }

    private async Task SelectAsync(SummonModel? model)
    {
        var request = ++selectionVersion;
        var hadSelection = selected != null;
        selected = model;
        var value = model == null ? SummonModelAnnotation.Empty : Annotation(model.Id);
        changing = true;
        groupName.IsEnabled = notes.IsEnabled = model != null;
        groupName.Text = value.Group;
        notes.Text = value.Notes;
        changing = false;
        save.IsEnabled = drafts.Count > 0;
        title.Text = model == null ? "" : $"{model.Name}  |  Model #{model.Id}";
        title.ToolTip = model?.Path;
        openPreview.IsEnabled = !string.IsNullOrEmpty(model?.Path);
        equipped.Clear();
        armourButtons.Clear();
        armour.Children.Clear();
        bare.IsEnabled = false;
        armourStatus.Text = model == null ? "Select a model to see its armour." : "Loading armour...";
        if (executable != null) QueuePreview();
        else if (model != null || hadSelection) previewStatus.Text = PreviewPrompt();
        if (model == null) return;
        try
        {
            var pieces = await Task.Run(() => catalogue.ReadArmour(model.Id));
            if (request != selectionVersion) return;
            armourStatus.Text = pieces.Count == 0 ? "No compatible pet armour assets." :
                "Select an icon to equip or remove it. Hover to see which items use it.";
            BuildArmourSlots(armour, pieces);
        }
        catch (Exception error)
        {
            if (request == selectionVersion) armourStatus.Text = $"Could not load armour: {error.Message}";
        }
    }

    private void BuildArmourSlots(Panel panel, IEnumerable<SummonArmour> pieces)
    {
        foreach (var slot in pieces.GroupBy(p => (p.Slot, p.SlotName)))
        {
            panel.Children.Add(new TextBlock { Text = Capitalize(slot.Key.SlotName), Margin = new Thickness(0, 7, 0, 2) });
            var options = new WrapPanel();
            panel.Children.Add(options);
            foreach (var piece in slot) AddArmourButton(options, piece);
        }
    }

    private void AddArmourButton(Panel options, SummonArmour piece)
    {
        var tooltip = $"Asset #{piece.AssetId}\nItems:\n{string.Join("\n", piece.Items.Select(i => i.Label))}";
        var button = new ToggleButton { Content = $"#{piece.AssetId}", ToolTip = tooltip,
            MinWidth = 38, MinHeight = 38, Padding = new Thickness(3), Margin = new Thickness(0, 0, 4, 4) };
        button.SetResourceReference(StyleProperty, "Theme.CompactFilterToggle");
        ToolTipService.SetShowDuration(button, 30000);
        System.Windows.Automation.AutomationProperties.SetName(button, $"Armour asset {piece.AssetId}: {piece.Items[0].Name}");
        if (icons.Load(piece.Icon) is { } icon)
        {
            try { button.Content = new Image { Source = DdsBitmap.Create(icon), Width = 32, Height = 32 }; }
            catch (NotSupportedException) { /* Keep the asset ID when the icon cannot be rendered. */ }
        }
        button.Click += (_, _) =>
        {
            if (syncingArmour) return;
            if (equipped.GetValueOrDefault(piece.Slot) == piece) equipped.Remove(piece.Slot);
            else equipped[piece.Slot] = piece;
            SyncArmourButtons();
            if (executable != null) QueuePreview();
        };
        armourButtons.Add(piece, button);
        options.Children.Add(button);
    }

    private void SyncArmourButtons()
    {
        syncingArmour = true;
        foreach (var (piece, button) in armourButtons) button.IsChecked = equipped.GetValueOrDefault(piece.Slot) == piece;
        syncingArmour = false;
        bare.IsEnabled = equipped.Count > 0;
    }

    private void ClearArmour()
    {
        if (equipped.Count == 0) return;
        equipped.Clear();
        SyncArmourButtons();
        if (executable != null) QueuePreview();
    }

    private string PreviewPrompt() => selected == null ? "Select a model to preview it." :
        selected.Path.Length == 0 ? "This model has no supported Blender asset." : "Open Blender to preview this model.";

    private void QueuePreview(bool forceFit = false)
    {
        if (forceFit) lastRenderedModel = null;
        ++renderVersion;
        if (IsLoaded && !rendering) _ = RenderAsync();
    }

    private async Task RenderAsync()
    {
        rendering = true;
        try
        {
            int request;
            do
            {
                request = renderVersion;
                var model = selected;
                var hasBody = !string.IsNullOrEmpty(model?.Path);
                if (!hasBody)
                {
                    viewport.Visibility = Visibility.Hidden;
                    previewStatus.Text = PreviewPrompt();
                    if (native == null || !native.IsOpen) continue;
                }
                if (native == null)
                {
                    native = new();
                    viewport.Attach(native.Frames);
                }
                var session = native;
                List<BlenderAsset> parts = [];
                if (hasBody)
                {
                    parts.Add(new(model!.Path, "body"));
                    foreach (var piece in equipped.Values)
                        parts.AddRange(piece.Paths.Select(path => new BlenderAsset(path, piece.SlotName)));
                    previewStatus.Text = "Updating Blender preview...";
                }
                var fit = model?.Id != lastRenderedModel;
                if (fit) viewport.Visibility = Visibility.Hidden;
                viewport.PrepareFrame();
                try
                {
                    string[] warnings = [];
                    await session.UpdateAsync(executable!, BootPaths.GameAssetsDir, parts, fit, w => warnings = w,
                        snapshot: false, stableOrbit: true);
                    if (!IsLoaded || request != renderVersion) continue;
                    var visible = hasBody && session.HasVisibleGeometry &&
                        !warnings.Any(w => w.StartsWith($"Skipped {System.IO.Path.GetFileName(model!.Path)}:",
                            StringComparison.OrdinalIgnoreCase));
                    if (visible)
                        await session.Frames.WaitForGenerationAsync(session.LastSceneGeneration, TimeSpan.FromSeconds(8),
                            workerAlive: () => session.IsOpen);
                    if (!IsLoaded || request != renderVersion) continue;
                    viewport.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
                    lastRenderedModel = visible ? model?.Id : null;
                    previewStatus.Text = !hasBody ? PreviewPrompt() : visible
                        ? (warnings.Length == 0 ? "Drag to rotate. Scroll to zoom." : "Drag to rotate. Scroll to zoom. Hover here for preview notes.")
                        : warnings.Length > 0
                        ? string.Join("; ", warnings.Take(3)) + (warnings.Length > 3 ? $" (+{warnings.Length - 3} more)" : "")
                        : "No visible geometry for this model.";
                    previewStatus.ToolTip = warnings.Length > 0 ? string.Join("\n", warnings) : null;
                }
                catch (Exception error)
                {
                    if (!IsLoaded || request != renderVersion) continue;
                    viewport.Visibility = Visibility.Hidden;
                    lastRenderedModel = null;
                    previewStatus.Text = error.Message;
                    previewStatus.ToolTip = null;
                }
                finally { viewport.FinishFrame(); }
            } while (IsLoaded && request != renderVersion);
        }
        finally { rendering = false; }
    }

    private SummonModelAnnotation Annotation(long id) =>
        drafts.GetValueOrDefault(id) ?? annotations.GetValueOrDefault(id) ?? SummonModelAnnotation.Empty;

    private void DraftAnnotation()
    {
        if (changing || selected == null) return;
        drafts[selected.Id] = new(groupName.Text.Trim(), notes.Text);
        save.IsEnabled = true;
        annotationStatus.Text = "Saving...";
        saveTimer.Stop();
        saveTimer.Start();
    }

    private bool FlushAnnotations()
    {
        saveTimer.Stop();
        if (drafts.Count == 0) return true;
        var updateGroups = false;
        try
        {
            foreach (var (id, value) in drafts.ToArray())
            {
                appDb.WriteSummonModelAnnotation(id, value);
                updateGroups |= value.Group != (annotations.GetValueOrDefault(id)?.Group ?? "");
                annotations[id] = value;
                drafts.Remove(id);
            }
            annotationStatus.Text = "Saved.";
            save.IsEnabled = false;
            return true;
        }
        catch (Exception error)
        {
            annotationStatus.Text = $"Not saved: {error.Message}";
            return false;
        }
        finally
        {
            if (updateGroups)
            {
                changing = true;
                SetChoices();
                changing = false;
            }
            if (updateGroups || !string.IsNullOrWhiteSpace(search.Text)) Refresh();
        }
    }

    public bool IsBusy => false;
    public bool CanClose() => FlushAnnotations();
    public string CaptureState() => JsonSerializer.Serialize(pendingState ?? new SessionState(search.Text,
        type.SelectedItem as string ?? "Mounts", (family.SelectedItem as FilterChoice)?.Value,
        (groups.SelectedItem as FilterChoice)?.Value, selected?.Id, sortColumn, sortDescending));

    public void RestoreState(string state)
    {
        var restored = JsonSerializer.Deserialize<SessionState>(state);
        if (restored == null) return;
        if (!initialized || type.SelectedIndex < 0) pendingState = restored;
        else ApplyState(restored);
    }

    private void ApplyState(SessionState state)
    {
        changing = true;
        search.Text = state.Search;
        type.SelectedItem = TypeLabels.Contains(state.Type) ? state.Type : "Mounts";
        SetChoices();
        PickChoice(family, state.Family);
        PickChoice(groups, state.Group);
        sortColumn = Enum.IsDefined(state.SortColumn) ? state.SortColumn : ResultColumn.Name;
        sortDescending = state.SortDescending;
        changing = false;
        Refresh(state.ModelId);
    }

    private void ReleasePreview()
    {
        ++renderVersion;
        lastRenderedModel = null;
        viewport.Visibility = Visibility.Hidden;
        viewport.Attach(null);
        native?.Dispose();
        native = null;
    }

    private static void PickChoice(ComboBox combo, string? value)
        => combo.SelectedItem = combo.Items.OfType<FilterChoice>().FirstOrDefault(c => string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase)) ?? combo.Items[0];

    private static void AddField(Panel panel, string label, FrameworkElement input)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 4, 0, 2) });
        panel.Children.Add(input);
    }

    private static void Place(Grid grid, UIElement element, int column)
    {
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static string Capitalize(string value) => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];
    private sealed record FilterChoice(string Label, string? Value) { public override string ToString() => Label; }
    private enum ResultColumn { Name, ModelId, Group, Family }
    private sealed record SessionState(string Search, string Type, string? Family, string? Group, long? ModelId,
        ResultColumn SortColumn = ResultColumn.Name, bool SortDescending = false);
    private sealed record ModelRow(SummonModel Model, string Group)
    {
        public string Label => Model.Name;
        public long ModelId => Model.Id;
        public string GroupLabel => Group.Length == 0 ? "Ungrouped" : Group;
        public string FamilyLabel => string.Join(", ", Model.Families);
        public string Hover => $"{Model.ModelName} (model #{Model.Id})\n" + (Model.Items.Count == 0
            ? "No linked summon items." : "Summon items:\n" + string.Join("\n", Model.Items.Select(i => i.Label)));
        public bool Matches(string query, string notes)
        {
            bool Contains(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
            return query.Length == 0 ||
                new[] { Model.Name, Model.ModelName, Model.Path, Group, notes, Model.Id.ToString() }.Any(Contains) ||
                Model.NpcNames.Any(Contains) || Model.Families.Any(Contains) || Model.Items.Any(i => Contains(i.Label));
        }
    }
}
