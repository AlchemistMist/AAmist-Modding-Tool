// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PromptTargetContext = MistUi.PromptContext.PromptContext;

namespace MistApp.Equipment;

internal enum WearableReviewMode { Dependencies, Compact, Warnings }

internal sealed class WearableReviewWindow : Window
{
    private const int BatchSize = 500;
    private readonly LiveWearableCatalogue catalogue;
    private readonly WearableReviewMode mode;
    private readonly TextBox search = new() { MinWidth = 290, Margin = new Thickness(5, 0, 12, 0) };
    private readonly CheckBox includeLinked = new() { Content = UiText.Get("Equipment.WearableReview.IncludeLinkedCdfsToggle"), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock coverage = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBlock count = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly ObservableCollection<WearableFinding> shown = [];
    private readonly ListBox list = new() { DisplayMemberPath = nameof(WearableFinding.Label) };
    private readonly TextBox details = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, AcceptsReturn = true };
    private readonly ComboBox candidates = new() { MinWidth = 140 };
    private readonly Button makePrimary = new() { Content = UiText.Get("Equipment.WearableReview.SetPrimaryLinkButton"), Margin = new Thickness(6, 0, 0, 0) };
    private readonly Button makeSecondary = new() { Content = UiText.Get("Equipment.WearableReview.SetSecondaryLinkButton"), Margin = new Thickness(6, 0, 0, 0) };
    private readonly Button resetRoles = new() { Content = UiText.Get("Equipment.WearableReview.ClearManualChoicesButton"), Margin = new Thickness(6, 0, 0, 0) };
    private readonly DockPanel roles = new() { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private WearableFinding[] results = [];
    private WearableDependencyIndex? graph;
    private CancellationTokenSource? searchCancellation;
    private bool ready, closed, appending, assigning;
    private string? pendingSelection;
    private Task<WearableFinding[]>? warnings;
    public event Action? LinksChanged;

    public WearableReviewWindow(LiveWearableCatalogue catalogue, WearableReviewMode mode, string? cdf)
    {
        this.catalogue = catalogue;
        this.mode = mode;
        Title = mode switch
        {
            WearableReviewMode.Dependencies => UiText.Get("Equipment.WearableReview.ArmourDependenciesWindowTitle"),
            WearableReviewMode.Compact => UiText.Get("Equipment.ArmourBrowser.CompactLinkReviewTab"),
            _ => UiText.Get("Equipment.WearableReview.ArmourAssetWarningsWindowTitle")
        };
        Width = 1160; Height = 690; MinWidth = 720; MinHeight = 420;
        var root = new DockPanel { Margin = new Thickness(12) };
        var header = new DockPanel();
        var controls = new WrapPanel();
        DockPanel.SetDock(controls, Dock.Top); header.Children.Add(controls);
        var label = new Label { Content = mode == WearableReviewMode.Dependencies ? UiText.Get("Equipment.WearableReview.DependencySearchLabel") : UiText.Get("Equipment.WearableReview.FilterLabel"), Target = search };
        controls.Children.Add(label); controls.Children.Add(search);
        if (mode == WearableReviewMode.Compact) controls.Children.Add(includeLinked);
        header.Children.Add(coverage); DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        DockPanel.SetDock(count, Dock.Bottom); root.Children.Add(count);
        var split = new Grid();
        split.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        split.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        split.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        list.ItemsSource = shown;
        PromptTargetContext.SetProvider(list, (target, fields) => AddFinding(target.FindData<WearableFinding>(), fields));
        PromptTargetContext.SetProvider(details, (_, fields) => AddFinding(list.SelectedItem as WearableFinding, fields));
        AutomationProperties.SetName(list, UiText.Get("Equipment.WearableReview.ResultsAccessibleName"));
        AutomationProperties.SetName(details, UiText.Get("Equipment.WearableReview.ResultDetailsAccessibleName"));
        AutomationProperties.SetName(candidates, UiText.Get("Equipment.WearableReview.CompactAssetCandidateAccessibleName"));
        ScrollViewer.SetCanContentScroll(list, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, change) =>
        {
            if (change.ViewportHeight > 0 && change.VerticalOffset + change.ViewportHeight >= change.ExtentHeight - 16) AppendBatch();
        }));
        split.Children.Add(list);
        var splitter = new GridSplitter { Width = 8, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        Grid.SetColumn(splitter, 1); split.Children.Add(splitter);
        var right = new DockPanel();
        DockPanel.SetDock(roles, Dock.Bottom); right.Children.Add(roles);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(makePrimary); buttons.Children.Add(makeSecondary); buttons.Children.Add(resetRoles);
        DockPanel.SetDock(buttons, Dock.Right); roles.Children.Add(buttons); roles.Children.Add(candidates);
        right.Children.Add(details);
        Grid.SetColumn(right, 2); split.Children.Add(right); root.Children.Add(split);
        Content = root;
        if (!string.IsNullOrEmpty(cdf)) { search.Text = cdf; pendingSelection = cdf; includeLinked.IsChecked = true; }
        Loaded += (_, _) => { if (ready) return; ready = true; _ = SearchAsync(false); };
        Closed += (_, _) => { closed = true; searchCancellation?.Cancel(); searchCancellation?.Dispose(); };
        search.TextChanged += (_, _) => { if (ready) _ = SearchAsync(true); };
        includeLinked.Checked += (_, _) => { if (ready) _ = SearchAsync(false); };
        includeLinked.Unchecked += (_, _) => { if (ready) _ = SearchAsync(false); };
        list.SelectionChanged += (_, _) => ShowDetails();
        candidates.SelectionChanged += (_, _) => UpdateRoles();
        makePrimary.Click += async (_, _) => await Assign(true);
        makeSecondary.Click += async (_, _) => await Assign(false);
        resetRoles.Click += async (_, _) => await Assign(null);
    }

    public void FocusCdf(string? cdf)
    {
        if (string.IsNullOrWhiteSpace(cdf)) return;
        pendingSelection = cdf;
        if (mode == WearableReviewMode.Compact) includeLinked.IsChecked = true;
        search.Text = cdf;
        if (ready) _ = SearchAsync(false);
    }

    public void RefreshFindings()
    {
        graph = null;
        warnings = null;
        if (ready && !closed) _ = SearchAsync(false);
    }

    private async Task SearchAsync(bool debounce)
    {
        searchCancellation?.Cancel();
        searchCancellation?.Dispose();
        searchCancellation = new();
        var token = searchCancellation.Token;
        var query = search.Text.Trim();
        var include = includeLinked.IsChecked == true;
        try
        {
            if (debounce) await Task.Delay(180, token);
            count.Text = mode == WearableReviewMode.Compact ? UiText.Get("Equipment.WearableReview.CheckingCurrentLinksStatus") : UiText.Get("Equipment.WearableReview.ReadingDependencyIndexStatus");
            WearableFinding[] rows;
            string note;
            if (mode == WearableReviewMode.Compact)
            {
                (rows, note) = await Task.Run(() => catalogue.CompactReview(include), token);
                rows = await Task.Run(() => Filter(rows, query), token);
            }
            else
            {
                var index = await catalogue.Dependencies().WaitAsync(token);
                graph = index;
                note = index.Coverage;
                if (mode == WearableReviewMode.Dependencies)
                    rows = await Task.Run(() => index.Search(query, token), token);
                else
                {
                    var all = await (warnings ??= Task.Run(index.Warnings)).WaitAsync(token);
                    rows = await Task.Run(() => Filter(all, query), token);
                }
            }
            if (closed || token.IsCancellationRequested) return;
            coverage.Text = note;
            results = rows;
            appending = true;
            try { shown.Clear(); }
            finally { appending = false; }
            AppendBatch();
            var target = pendingSelection;
            pendingSelection = null;
            var selected = shown.FirstOrDefault(row => string.Equals(row.Path, target, StringComparison.OrdinalIgnoreCase));
            if (selected != null) { list.SelectedItem = selected; list.ScrollIntoView(selected); }
            else if (rows.Length == 1) list.SelectedIndex = 0;
            else ShowDetails();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!closed && !token.IsCancellationRequested) count.Text = UiText.Format("Equipment.WearableReview.LoadResultsError", error.Message); }
    }

    private static WearableFinding[] Filter(WearableFinding[] rows, string query)
    {
        if (query.Length == 0) return rows;
        return rows.Where(row => row.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Detail.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Link?.Rows.Any(candidate => candidate.Id.ToString() == query) == true).ToArray();
    }

    private void AppendBatch()
    {
        if (appending) return;
        appending = true;
        try
        {
            var end = Math.Min(shown.Count + BatchSize, results.Length);
            while (shown.Count < end) shown.Add(results[shown.Count]);
            count.Text = UiText.Format("Equipment.WearableReview.ShownResultCount", shown.Count, results.Length);
        }
        finally { appending = false; }
    }

    private void ShowDetails()
    {
        roles.Visibility = Visibility.Collapsed;
        candidates.ItemsSource = null;
        if (list.SelectedItem is not WearableFinding row)
        {
            details.Text = UiText.Get("Equipment.WearableReview.SelectResultEvidenceHint");
            return;
        }
        var text = EquipmentLabels.DependencyFinding(row.Status) + Environment.NewLine + row.Path + Environment.NewLine + row.Detail;
        if (row.Link != null)
        {
            var link = row.Link;
            text += Environment.NewLine + Environment.NewLine + UiText.Get("Equipment.WearableReview.CompactCandidatesHeading");
            foreach (var candidate in link.Rows)
            {
                var role = candidate.Id == link.PrimaryId ? UiText.Get("Equipment.WearableReview.PrimaryCandidateRole") :
                    link.SecondaryIds.Contains(candidate.Id) ? UiText.Get("Equipment.WearableReview.SecondaryCandidateRole") : UiText.Get("Equipment.WearableReview.UnassignedCandidateRole");
                text += Environment.NewLine + UiText.Format("Equipment.WearableReview.CandidateModelAndRoleLine", candidate.Id, candidate.ModelId?.ToString() ?? UiText.Get("Equipment.AssetBrowser.UnknownValue"), role);
            }
            if (link.Rows.Length == 0) text += UiText.Get("Equipment.WearableReview.NoCompactCandidatesValue");
            if (link.Rows.Length > 0 && link.Status != "missing file")
            {
                candidates.ItemsSource = link.Rows.Select(candidate => new Candidate(candidate.Id, candidate.ModelId)).ToArray();
                candidates.SelectedIndex = 0;
                roles.Visibility = mode == WearableReviewMode.Compact ? Visibility.Visible : Visibility.Collapsed;
                UpdateRoles();
            }
        }
        else if (graph != null) text += Environment.NewLine + Environment.NewLine + graph.Inspect(row.Path);
        details.Text = text;
    }

    private void UpdateRoles()
    {
        var id = (candidates.SelectedItem as Candidate)?.Id;
        var link = (list.SelectedItem as WearableFinding)?.Link;
        makePrimary.IsEnabled = !assigning && id.HasValue && link != null && link.PrimaryId != id;
        makeSecondary.IsEnabled = !assigning && id.HasValue && link != null && !link.SecondaryIds.Contains(id.Value);
        resetRoles.IsEnabled = !assigning && link?.Rows.Length > 0;
    }

    private static void AddFinding(WearableFinding? row, MistUi.PromptContext.PromptFields fields)
    {
        if (row is null) return;
        fields.Add("Asset path", row.Path);
        fields.Add("Finding", row.Status);
        fields.Add("Evidence", row.Detail);
        if (row.Link is not { } link) return;
        if (link.PrimaryId.HasValue) fields.AddValue("Primary Compact asset ID", link.PrimaryId.Value);
        fields.Add("Secondary Compact asset IDs", string.Join(", ", link.SecondaryIds));
        fields.Add("Compact candidate IDs", string.Join(", ", link.Rows.Select(candidate => candidate.Id)));
    }

    private async Task Assign(bool? primary)
    {
        var candidate = candidates.SelectedItem as Candidate;
        if (assigning || primary.HasValue && candidate == null || list.SelectedItem is not WearableFinding row) return;
        assigning = true;
        UpdateRoles();
        try
        {
            await Task.Run(() => catalogue.SetCompactRole(row.Path, primary.HasValue ? candidate?.Id : null, primary == true));
            if (closed) return;
            LinksChanged?.Invoke();
            pendingSelection = row.Path;
            await SearchAsync(false);
        }
        catch (Exception error) { if (!closed) count.Text = UiText.Format("Equipment.WearableReview.SaveLinkError", error.Message); }
        finally { assigning = false; if (!closed) UpdateRoles(); }
    }

    private sealed record Candidate(long Id, long? Model)
    {
        public override string ToString() => UiText.Format("Equipment.WearableReview.CandidateIdAndModelLabel", Id, Model?.ToString() ?? UiText.Get("Equipment.AssetBrowser.UnknownValue"));
    }
}
