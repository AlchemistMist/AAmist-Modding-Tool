// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace MistApp.Equipment;

internal sealed class LiveFamilyDraftWindow : Window
{
    private readonly LiveWearableCatalogue catalogue;
    private readonly LiveFamilyDraft draft;
    private readonly EquipmentApplyService apply = new();
    private readonly TextBlock sourceLabel = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private sealed record ScopeOption(LiveDraftScope Scope, string Label);
    private readonly ComboBox scope = new() { DisplayMemberPath = nameof(ScopeOption.Label), SelectedValuePath = nameof(ScopeOption.Scope), MinWidth = 85 };
    private readonly TextBox targetFolder = new() { MinWidth = 215, Margin = new Thickness(6, 0, 8, 0) };
    private readonly TextBox targetEntry = new() { MinWidth = 170, Margin = new Thickness(6, 0, 8, 0) };
    private readonly DataGrid grid = new() { IsReadOnly = true, SelectionMode = DataGridSelectionMode.Extended };
    private readonly Button stage = new() { Content = UiText.Get("Equipment.FamilyDraft.StageMoveButton") };
    private readonly Button review = new() { Content = UiText.Get("Equipment.FamilyDraft.ReviewDraftButton") };
    private LiveDraftPiece[] pieces = [];
    private LiveDraftPiece? source;
    private bool busy, closed;
    private int selection;
    public bool IsReviewing => busy;
    public event Action? DraftChanged;
    public event Action<string>? PreviewRequested;

    public LiveFamilyDraftWindow(LiveWearableCatalogue catalogue, LiveFamilyDraft draft)
    {
        this.catalogue = catalogue;
        this.draft = draft;
        scope.ItemsSource = new ScopeOption[]
        {
            new(LiveDraftScope.Piece, UiText.Get("Equipment.FamilyDraft.ScopePieceOption")),
            new(LiveDraftScope.Set, UiText.Get("Equipment.FamilyDraft.ScopeSetOption")),
            new(LiveDraftScope.Family, UiText.Get("Equipment.FamilyDraft.ScopeFamilyOption")),
        };
        scope.SelectedValue = LiveDraftScope.Set;
        grid.AutoGenerateColumns = false;
        grid.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Equipment.FamilyDraft.SourceColumnHeading"), Binding = new System.Windows.Data.Binding(nameof(LiveDraftMove.Source)) });
        grid.Columns.Add(new DataGridTextColumn { Header = UiText.Get("Equipment.FamilyDraft.TargetColumnHeading"), Binding = new System.Windows.Data.Binding(nameof(LiveDraftMove.Target)) });
        Title = UiText.Get("Equipment.FamilyDraft.WindowTitle");
        Width = 1180; Height = 600; MinWidth = 760; MinHeight = 400;
        var root = new DockPanel { Margin = new Thickness(12) };
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        header.Children.Add(sourceLabel);
        var inputs = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        header.Children.Add(inputs);
        inputs.Children.Add(new Label { Content = UiText.Get("Equipment.FamilyDraft.MoveScopeLabel"), Target = scope }); inputs.Children.Add(scope);
        inputs.Children.Add(new Label { Content = UiText.Get("Equipment.FamilyDraft.DestinationFolderLabel"), Target = targetFolder }); inputs.Children.Add(targetFolder);
        inputs.Children.Add(new Label { Content = UiText.Get("Equipment.FamilyDraft.DestinationEntryLabel"), Target = targetEntry }); inputs.Children.Add(targetEntry);
        inputs.Children.Add(stage);
        header.Children.Add(new TextBlock { Text = UiText.Get("Equipment.FamilyDraft.StageMultipleMovesHint"), TextWrapping = TextWrapping.Wrap });
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        footer.Children.Add(status);
        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        footer.Children.Add(buttons);
        var remove = new Button { Content = UiText.Get("Equipment.FamilyDraft.RemoveSelectedMovesButton") };
        var reset = new Button { Content = UiText.Get("Equipment.FamilyDraft.ResetDraftButton"), Margin = new Thickness(6, 0, 6, 0) };
        buttons.Children.Add(remove); buttons.Children.Add(reset); buttons.Children.Add(review);
        root.Children.Add(grid); Content = root;
        grid.SelectionChanged += (_, args) =>
        {
            if (args.AddedItems.OfType<LiveDraftMove>().LastOrDefault() is { } selected)
                PreviewRequested?.Invoke(selected.Source);
        };
        scope.SelectionChanged += (_, _) => UpdateButtons();
        stage.Click += (_, _) =>
        {
            if (source == null || scope.SelectedValue is not LiveDraftScope mode) return;
            try { draft.Stage(pieces, source, mode, targetFolder.Text, targetEntry.Text); RefreshGrid(); DraftChanged?.Invoke(); }
            catch (InvalidOperationException error) { status.Text = error.Message; }
        };
        remove.Click += (_, _) =>
        {
            if (busy) return;
            foreach (var move in grid.SelectedItems.OfType<LiveDraftMove>().ToArray()) draft.Remove(move.Source);
            RefreshGrid();
            DraftChanged?.Invoke();
        };
        reset.Click += (_, _) => { if (!busy) { draft.Reset(); RefreshGrid(); DraftChanged?.Invoke(); } };
        review.Click += async (_, _) => await Review();
        apply.Progress += message => Dispatcher.BeginInvoke(new Action(() => { if (busy && !closed) status.Text = message; }));
        Closed += (_, _) => closed = true;
        RefreshGrid();
    }

    public async Task FocusAsync(string? cdf, LiveDraftScope initialScope)
    {
        if (busy) return;
        var ticket = ++selection;
        source = null;
        sourceLabel.Text = cdf == null ? UiText.Get("Equipment.FamilyDraft.SelectPieceInManagerHint") : UiText.Get("Equipment.FamilyDraft.ReadingSelectedCdfStatus");
        UpdateButtons();
        if (cdf == null) return;
        try
        {
            var rows = await Task.Run(() =>
            {
                using var snapshot = catalogue.Snapshot();
                return LiveFamilyDraft.ReadPieces(snapshot.RootElement);
            });
            if (closed || selection != ticket) return;
            pieces = rows;
            source = pieces.FirstOrDefault(piece => string.Equals(piece.Path, cdf, StringComparison.OrdinalIgnoreCase));
            sourceLabel.Text = source?.Path ?? UiText.Get("Equipment.FamilyDraft.SelectedCdfNoLongerInCatalogue");
            if (source != null)
            {
                targetFolder.Text = source.Folder == "unsorted" ? "sets/" : source.Folder;
                targetEntry.Text = source.Entry;
                scope.SelectedValue = initialScope;
            }
        }
        catch (Exception error) { if (!closed && selection == ticket) status.Text = error.Message; }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        stage.IsEnabled = !busy && source != null;
        targetEntry.IsEnabled = !busy && scope.SelectedValue is not LiveDraftScope.Family;
        review.IsEnabled = !busy && draft.Moves.Length > 0;
    }
    public void RefreshGrid()
    {
        var moves = draft.Moves;
        grid.ItemsSource = moves;
        status.Text = moves.Length == 0 ? UiText.Get("Equipment.FamilyDraft.EmptyDraftFilesUnchangedStatus") :
            UiText.Format("Equipment.FamilyDraft.StagedMoveCountStatus", moves.Length);
        UpdateButtons();
    }

    private async Task Review()
    {
        if (busy || draft.Moves.Length == 0) return;
        var moves = draft.Moves;
        busy = true;
        UpdateButtons();
        status.Text = UiText.Get("Equipment.FamilyDraft.VerifyingCdfsAndReferencesStatus");
        try
        {
            // Read current link roles; the Python preflight independently checks
            // that all confirmed IDs still refer to these exact source paths.
            var entries = await Task.Run(() => moves.Select(move =>
            {
                var link = catalogue.CompactLink(move.Source);
                return new FamilyDraftReviewEntry(move.Source, move.Target, link.Status, link.PrimaryId, link.SecondaryIds);
            }).ToArray());
            var request = JsonSerializer.Serialize(new { kind = "live-family-preview", revision = Guid.NewGuid().ToString("N"),
                root = catalogue.GameRoot, compact = BootPaths.GameDatabase, appDatabase = BootPaths.AppDatabase, draftMoves = entries },
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var result = await apply.PrepareAsync(request);
            if (closed) return;
            var savedPath = await FamilyDraftReviewExport.SaveAsync(BootPaths.AppDatabase, result, entries);
            if (!closed) new EquipmentApplyReviewWindow(result.Review, draftOnly: true, draftPath: savedPath) { Owner = this }.ShowDialog();
            if (!closed) status.Text = UiText.Get("Equipment.FamilyDraft.ReviewCompleteNoChangesStatus");
        }
        catch (Exception error) { if (!closed) status.Text = error.Message; }
        finally { busy = false; if (!closed) UpdateButtons(); }
    }
}
