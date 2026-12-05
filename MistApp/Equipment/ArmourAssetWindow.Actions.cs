// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using MistUi.PromptContext;

namespace MistApp.Equipment;

public partial class ArmourAssetWindow
{
    private sealed record GridDrag(ArmourAssetWindow Owner, string Revision, WearableGridRow Row, WearableBrowserPiece? Piece);
    internal sealed record Thumbnail(BitmapSource? Image, string[] Warnings, AssetHoverDetails? References, AssetOwnershipDetails? Ownership)
    {
        public string[] OriginalNames { get; init; } = [];
    }
    private readonly CancellationTokenSource _thumbnailLifetime = new();
    private readonly Dictionary<string, Thumbnail> _thumbnailCache = new(Paths);
    private int _thumbnailVersion;
    private long _lastDragScroll;

    private void ClearThumbnailCache() { _thumbnailVersion++; _thumbnailCache.Clear(); }
    internal async Task<Thumbnail?> LoadThumbnailAsync(WearableBrowserPiece piece, CancellationToken rowToken)
    {
        if (_thumbnailCache.TryGetValue(piece.Path, out var prior)) return prior;
        var version = _thumbnailVersion;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(rowToken, _thumbnailLifetime.Token);
        try
        {
            await _thumbnailWork.WaitAsync(linked.Token);
            try
            {
                if (_thumbnailCache.TryGetValue(piece.Path, out prior)) return prior;
                var result = await Task.Run(() =>
                {
                    var references = _references.Read(_live.GameRoot, piece.Path);
                    var ownership = _live.Ownership(piece.Path, references);
                    var original = _live.OriginalNamesForCdf(piece.Path, references.ChrKey);
                    Thumbnail Build(BitmapSource? image, string[] warnings) => new(image, warnings, references, ownership) { OriginalNames = original };
                    try
                    {
                        if (_live.Thumbnail(piece.Path) is { } found)
                            return Build(ReadBitmap(Path.Combine(_live.CacheRoot, found.Image), MaxIconPixels), found.Warnings);
                        return Build(null, []);
                    }
                    catch (Exception ex) when (IsTileReadError(ex)) { return Build(null, [ex.Message]); }
                }, linked.Token);
                if (!linked.IsCancellationRequested && version == _thumbnailVersion)
                {
                    if (_thumbnailCache.Count >= 256 && !_thumbnailCache.ContainsKey(piece.Path)) _thumbnailCache.Remove(_thumbnailCache.Keys.First());
                    _thumbnailCache[piece.Path] = result;
                }
                return result;
            }
            finally { _thumbnailWork.Release(); }
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) when (IsTileReadError(ex)) { return new Thumbnail(null, [ex.Message], null, null); }
    }

    private static bool IsTileReadError(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidOperationException
        or NotSupportedException or ArgumentException or FormatException or System.Text.Json.JsonException or KeyNotFoundException;

    internal string RaceName(string code) => _snapshot?.Races.FirstOrDefault(r => r.Code == code)?.Name ?? code;

    internal (string[] Missing, WearableBrowserPiece[] Other) RaceCoverage(WearableGridRow row, string gender, string slot)
    {
        bool Supported(string code) => code != "da" && !(gender == "m" && code == "fa");
        var race = row.Race.Code;
        if (!Supported(race)) return ([], []);
        var variants = row.Set.Pieces.Where(p => p.Gender == gender && p.Slot == slot && Supported(p.Race)).ToArray();
        var available = variants.Select(p => p.Race).ToHashSet();
        return (_snapshot?.Races.Where(r => r.Code != race && Supported(r.Code) && !available.Contains(r.Code)).Select(r => r.Name).ToArray() ?? [],
            variants.Where(p => p.Race != race).ToArray());
    }

    internal static IEnumerable<string> CommentLines(IEnumerable<EquipmentComment> comments) => comments.SelectMany(c => new[]
        { string.IsNullOrWhiteSpace(c.Note) ? "" : UiText.Format("Equipment.AssetBrowser.CommentNoteLine", c.Note), string.IsNullOrWhiteSpace(c.Action) ? "" : UiText.Format("Equipment.AssetBrowser.CommentActionLine", c.Action) }).Where(t => t.Length > 0);

    internal static string CompactText(WearableCompactLink compact)
    {
        var value = compact.PrimaryId is { } id ? id.ToString() : EquipmentLabels.CompactStatus(compact.Status);
        var ids = compact.PrimaryId is null ? compact.Rows.Select(r => r.Id).ToArray() : compact.SecondaryIds;
        if (ids.Length > 0) value += UiText.Format(compact.PrimaryId is null ? "Equipment.ArmourBrowser.CandidatesCompactIdSuffix" : "Equipment.ArmourBrowser.SecondaryCompactIdSuffix", string.Join(", ", ids));
        if (compact.PrimaryId is not null && compact.Status != "linked") value += " - " + EquipmentLabels.CompactStatus(compact.Status);
        return UiText.Format("Equipment.ArmourBrowser.CompactLinkLine", value);
    }

    private static BitmapSource ReadBitmap(string path, int width)
    {
        using var input = File.OpenRead(path);
        var decoded = new BitmapImage();
        decoded.BeginInit(); decoded.CacheOption = BitmapCacheOption.OnLoad; decoded.DecodePixelWidth = width;
        decoded.StreamSource = input; decoded.EndInit(); decoded.Freeze();
        return decoded;
    }

    internal ContextMenu EntryMenu(WearableBrowserEntry entry)
    {
        var menu = new ContextMenu();
        AddAction(menu, UiText.Get("Equipment.ArmourBrowser.DraftSetAction"), () => OpenFamilyDraftAsync(entry.Pieces.FirstOrDefault()?.Path, LiveDraftScope.Set));
        AddAction(menu, UiText.Get("Equipment.ArmourBrowser.DraftFamilyAction"), () => OpenFamilyDraftAsync(entry.Pieces.FirstOrDefault()?.Path, LiveDraftScope.Family));
        return menu;
    }

    internal ContextMenu PieceMenu(WearableBrowserEntry entry, WearableBrowserPiece piece)
    {
        var menu = new ContextMenu();
        AddAction(menu, UiText.Get("Equipment.AssetBrowser.PieceInfoTab"), async () => { BrowserTabs.SelectedItem = PieceInfoTab; await FocusPieceAsync(entry, piece); });
        AddAction(menu, UiText.Get("Equipment.ArmourBrowser.InspectDependenciesButton"), () => { ShowReview(WearableReviewMode.Dependencies, piece.Path); return Task.CompletedTask; });
        AddAction(menu, UiText.Get("Equipment.ArmourBrowser.CompactLinkReviewTab"), () => { ShowReview(WearableReviewMode.Compact, piece.Path); return Task.CompletedTask; });
        AddAction(menu, UiText.Get("Equipment.ArmourBrowser.OpenSharedChrAction"), () => { RelatedPreviewRequested?.Invoke(new(piece.Path, piece.Context, entry.Name, false)); return Task.CompletedTask; }, !piece.Blank);
        AddAction(menu, UiText.Get("Equipment.ArmourBrowser.OpenSharedChrAndDiffuseAction"), () => { RelatedPreviewRequested?.Invoke(new(piece.Path, piece.Context, entry.Name, true)); return Task.CompletedTask; }, !piece.Blank);
        AddAction(menu, UiText.Get("Equipment.ArmourBrowser.DraftPieceAction"), () => OpenFamilyDraftAsync(piece.Path, LiveDraftScope.Piece));
        return menu;
    }

    private void AddAction(ContextMenu menu, string label, Func<Task> action, bool enabled = true)
    {
        var item = new MenuItem { Header = label, IsEnabled = enabled };
        item.Click += async (_, _) => { try { await action(); } catch (Exception ex) { if (!_closed) Status.Text = ex.Message; } };
        menu.Items.Add(item);
    }

    internal void AddPiecePrompt(PromptFields fields, WearableBrowserEntry entry, WearableBrowserPiece piece)
    {
        fields.Add("Family", entry.Name); fields.Add("Folder", entry.FolderId); fields.Add("CDF", piece.Path);
        fields.Add("Race / gender", piece.Context); fields.Add("Slot", piece.Part);
        fields.Add("Compact link", piece.Compact.Status);
        if (piece.Compact.PrimaryId is { } id) fields.Add("Primary Compact ID", id.ToString());
        if (piece.Compact.SecondaryIds.Length > 0) fields.Add("Secondary Compact IDs", string.Join(", ", piece.Compact.SecondaryIds));
    }

    internal async Task SelectPieceAsync(WearableBrowserEntry entry, WearableBrowserPiece piece)
    {
        if (!piece.Blank) ChoosePreviewPiece(piece, toggle: true);
        await FocusPieceAsync(entry, piece);
    }

    private void ChoosePreviewPiece(WearableBrowserPiece piece, bool toggle)
    {
        if (_selected.Values.FirstOrDefault() is { } current && current.Context != piece.Context)
        {
            _selected.Clear(); _displayed = [];
            Viewport.Visibility = Visibility.Hidden; PreviewHint.Visibility = Visibility.Visible;
            PreviewHint.Text = UiText.Get("Equipment.ArmourBrowser.UpdatingAssembledSetStatus");
        }
        if (toggle && IsSelected(piece)) _selected.Remove(piece.Slot);
        else _selected[piece.Slot] = piece;
        UpdatePieceState(); QueuePreview();
    }

    private async Task FocusPieceAsync(WearableBrowserEntry? entry, WearableBrowserPiece? piece)
    {
        var version = ++_pieceVersion;
        _focused = piece;
        SearchSelectedAffixes.IsEnabled = piece is { Blank: false };
        if (entry is null || piece is null)
        {
            PieceInfo.Text = UiText.Get("Equipment.AssetBrowser.SelectPieceToInspectHint");
            await SetTexturePieceAsync(null);
            return;
        }
        var summary = UiText.Format("Equipment.ArmourBrowser.PieceSummary", entry.Label, piece.Context, piece.Slot, piece.Path, EquipmentLabels.CompactStatus(piece.Compact.Status))
            + (piece.Compact.PrimaryId is { } id ? UiText.Format("Equipment.ArmourBrowser.PrimaryCompactIdLine", id) : "")
            + (piece.Compact.SecondaryIds.Length > 0 ? UiText.Format("Equipment.ArmourBrowser.SecondaryCompactIdLine", string.Join(", ", piece.Compact.SecondaryIds)) : "");
        PieceInfo.Text = summary;
        var texture = SetTexturePieceAsync(piece.Blank ? null : piece.Path);
        if (!piece.Blank)
        {
            try
            {
                var (details, ownership, originals) = await Task.Run(() =>
                {
                    var refs = _references.Read(_live.GameRoot, piece.Path);
                    return (refs, _live.Ownership(piece.Path, refs), _live.OriginalNamesForCdf(piece.Path, refs.ChrKey));
                });
                if (!_closed && version == _pieceVersion)
                    PieceInfo.Text = summary + "\n\n" + UiText.Format("Equipment.AssetBrowser.ChrFileLine", details.Chr) + (ownership.ChrOwner ? UiText.Get("Equipment.ArmourBrowser.CurrentOwnershipSuffix") : "")
                        + (originals.Length > 0 ? "\n" + UiText.Format("Equipment.AssetBrowser.OriginalChrNamesLine", string.Join(", ", originals)) : "")
                        + "\n" + UiText.Format("Equipment.AssetBrowser.DiffuseFileLine", details.Diffuse) + (ownership.DiffuseOwner ? UiText.Get("Equipment.ArmourBrowser.CurrentOwnershipSuffix") : "");
            }
            catch (Exception ex) { if (!_closed && version == _pieceVersion) PieceInfo.Text = summary + "\n\n" + ex.Message; }
        }
        await texture;
    }

    private bool CanDrag => DragDraft.IsChecked == true && !_staging && !_refreshing && _snapshot is not null && _draftWindow?.IsReviewing != true;
    internal void StartEntryDrag(DependencyObject element, WearableGridRow row) => StartDrag(element, row, null);
    internal void StartPieceDrag(DependencyObject element, WearableGridRow row, WearableBrowserPiece piece) => StartDrag(element, row, piece);
    private void StartDrag(DependencyObject element, WearableGridRow row, WearableBrowserPiece? piece)
    {
        if (!CanDrag || _snapshot is not { } data) return;
        DragDrop.DoDragDrop(element, new DataObject(typeof(GridDrag), new GridDrag(this, data.Revision, row, piece)), DragDropEffects.Move);
    }

    private static bool SameDropRace(WearableGridRow origin, WearableBrowserPiece? piece, WearableGridRow target) =>
        origin.Race.Code == target.Race.Code && (piece is null || piece.Race == origin.Race.Code);

    internal void WireDrop(FrameworkElement element, WearableGridRow target, string? slot, string? gender)
    {
        element.AllowDrop = true;
        GridDrag? Accept(DragEventArgs e)
        {
            if (!CanDrag || e.Data.GetData(typeof(GridDrag)) is not GridDrag drag || !ReferenceEquals(drag.Owner._live, _live) || drag.Revision != _snapshot?.Revision
                || drag.Row.Set.Id == target.Set.Id || target.Set.Section == "unsorted" || !SameDropRace(drag.Row, drag.Piece, target)) return null;
            if (slot is null) return drag.Piece is null && drag.Row.Set.FolderId == target.Set.FolderId ? drag : null;
            return drag.Piece is { } p && p.Slot == slot && p.Gender == gender ? drag : null;
        }
        void Highlight(bool value)
        {
            if (element is Border border) border.SetResourceReference(Border.BackgroundProperty, value ? "Theme.SelectionBackground" : "Theme.ControlBackground");
            else if (element is Panel panel)
            {
                if (value) panel.SetResourceReference(Panel.BackgroundProperty, "Theme.SelectionBackground");
                else panel.ClearValue(Panel.BackgroundProperty);
            }
        }
        element.DragOver += (_, e) => { var valid = Accept(e) is not null; Highlight(valid); e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        element.DragLeave += (_, _) => Highlight(false);
        element.Drop += async (_, e) =>
        {
            Highlight(false); e.Handled = true;
            var drag = Accept(e); e.Effects = drag is null ? DragDropEffects.None : DragDropEffects.Move;
            if (drag is not null) await StageDropAsync(drag.Revision, drag.Row, drag.Piece, target);
        };
    }

    private void ScrollDuringDrag(object sender, DragEventArgs e)
    {
        if (!e.Handled) e.Effects = DragDropEffects.None;
        var now = Environment.TickCount64;
        if (now - _lastDragScroll < 130 || !CanDrag || !e.Data.GetDataPresent(typeof(GridDrag))) return;
        if (FindScroll(WearableRows) is not { } scroll) return;
        var y = e.GetPosition(WearableRows).Y;
        if (y < 22) scroll.LineUp();
        else if (y > WearableRows.ActualHeight - 38) scroll.LineDown();
        else return;
        _lastDragScroll = now;
    }

    internal async Task StageDropAsync(string revision, WearableGridRow origin, WearableBrowserPiece? piece, WearableGridRow target)
    {
        if (!SameDropRace(origin, piece, target))
        {
            Status.Text = UiText.Get("Equipment.ArmourBrowser.DropOntoSameRaceHint");
            return;
        }
        _staging = true;
        try
        {
            var pieces = await Task.Run(() => _live.DraftPieces(revision));
            if (_closed) return;
            if (_draftWindow?.IsReviewing == true) throw new InvalidOperationException(UiText.Get("Equipment.ArmourBrowser.CloseDraftReviewBeforeChanges"));
            LiveDraftPiece Find(string? path) => pieces.FirstOrDefault(p => Paths.Equals(p.Path, path))
                ?? throw new InvalidOperationException(UiText.Get("Equipment.ArmourBrowser.DraftPieceNoLongerInCatalogue"));
            var source = Find(piece?.Path ?? origin.Set.Pieces.FirstOrDefault()?.Path);
            var destination = Find(target.Set.Pieces.FirstOrDefault()?.Path);
            if (piece is null) _draft.StageReorder(pieces, source, destination); else _draft.StageSlot(pieces, source, destination);
            _draftWindow?.RefreshGrid(); RefreshDraftState();
            Status.Text = UiText.Get("Equipment.ArmourBrowser.DraftStagedFilesUnchangedStatus");
        }
        catch (Exception ex) { if (!_closed) Status.Text = ex.Message; }
        finally { _staging = false; }
    }

    private void RefreshDraftState() { _draftPaths = _draft.Moves.Select(m => m.Source).ToHashSet(Paths); UpdatePieceState(); }
    private async void OpenDraft(object sender, RoutedEventArgs e)
    {
        try { await OpenFamilyDraftAsync(_focused?.Path, LiveDraftScope.Set); }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
    private async Task OpenFamilyDraftAsync(string? path, LiveDraftScope scope)
    {
        if (_draftWindow is null)
        {
            _draftWindow = new(_live, _draft) { Owner = this, WindowStartupLocation = WindowStartupLocation.Manual, Left = Left, Top = Top };
            _draftWindow.Width = Math.Clamp(ActualWidth * .66, _draftWindow.MinWidth, _draftWindow.Width);
            _draftWindow.Closed += (_, _) => _draftWindow = null;
            _draftWindow.DraftChanged += RefreshDraftState;
            _draftWindow.PreviewRequested += async cdf =>
            {
                var entry = _entries.FirstOrDefault(e => e.Pieces.Any(p => Paths.Equals(p.Path, cdf)));
                var piece = entry?.Pieces.First(p => Paths.Equals(p.Path, cdf));
                if (entry is null || piece is null || piece.Blank) return;
                if (CurrentRace != AllRaceCode) Race.SelectedItem = _snapshot?.Races.FirstOrDefault(r => r.Code == piece.Race);
                ChoosePreviewPiece(piece, toggle: false);
                await FocusPieceAsync(entry, piece);
            };
            _draftWindow.Show();
        }
        if (_draftWindow.WindowState == WindowState.Minimized) _draftWindow.WindowState = WindowState.Normal;
        _draftWindow.Activate(); await _draftWindow.FocusAsync(path, scope);
    }

    private void InspectDependencies(object sender, RoutedEventArgs e) => ShowReview(WearableReviewMode.Dependencies, _focused?.Path);
    private void ReviewCompact(object sender, RoutedEventArgs e) => ShowReview(WearableReviewMode.Compact, _focused?.Path);
    private void ReviewWarnings(object sender, RoutedEventArgs e) => ShowReview(WearableReviewMode.Warnings, _focused?.Path);
    private void ShowReview(WearableReviewMode mode, string? path)
    {
        if (_reviews.TryGetValue(mode, out var open))
        {
            open.FocusCdf(path); if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal; open.Activate(); return;
        }
        var review = new WearableReviewWindow(_live, mode, path) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        review.LinksChanged += () => CompactLinksChanged?.Invoke();
        _reviews[mode] = review; review.Closed += (_, _) => _reviews.Remove(mode); review.Show();
    }
}
