// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PromptTargetContext = MistUi.PromptContext.PromptContext;

namespace MistApp.Equipment;

public sealed class ArmourAssetRow : UserControl
{
    public static readonly DependencyProperty OwnerProperty = DependencyProperty.Register("Owner", typeof(ArmourAssetWindow), typeof(ArmourAssetRow), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty EntryProperty = DependencyProperty.Register("Entry", typeof(object), typeof(ArmourAssetRow), new PropertyMetadata(null, Changed));
    public ArmourAssetWindow? Owner { get => (ArmourAssetWindow?)GetValue(OwnerProperty); set => SetValue(OwnerProperty, value); }
    public object? Entry { get => GetValue(EntryProperty); set => SetValue(EntryProperty, value); }
    private readonly Grid _grid = new();
    private readonly List<(Button Button, WearableBrowserPiece Piece)> _buttons = [];
    private ArmourAssetWindow? _subscribed;
    private CancellationTokenSource? _thumbnailCancellation;

    public ArmourAssetRow()
    {
        Content = _grid;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Loaded += (_, _) => Rebuild();
        Unloaded += (_, _) => { Unsubscribe(); CancelThumbnails(); };
    }

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs _) { var row = (ArmourAssetRow)d; if (row.IsLoaded) row.Rebuild(); }
    private void Unsubscribe()
    {
        if (_subscribed is null) return;
        _subscribed.RowsChanged -= Rebuild;
        _subscribed.PieceStateChanged -= RefreshState;
        _subscribed = null;
    }
    private void CancelThumbnails() { _thumbnailCancellation?.Cancel(); _thumbnailCancellation?.Dispose(); _thumbnailCancellation = null; }

    private void Rebuild()
    {
        CancelThumbnails();
        _buttons.Clear(); _grid.Children.Clear(); _grid.ColumnDefinitions.Clear();
        if (_subscribed != Owner)
        {
            Unsubscribe();
            _subscribed = Owner;
            if (_subscribed is not null) { _subscribed.RowsChanged += Rebuild; _subscribed.PieceStateChanged += RefreshState; }
        }
        if (Owner is not { } owner || Entry is not WearableGridRow row) return;
        var entry = row.Set;
        var token = (_thumbnailCancellation = new()).Token;
        owner.SetColumns(_grid);
        var family = new DockPanel { Margin = new Thickness(3), VerticalAlignment = VerticalAlignment.Center };
        var familyDots = CommentDots(entry.Comments);
        if (familyDots.Children.Count > 0)
        {
            familyDots.IsHitTestVisible = true;
            familyDots.SetResourceReference(Panel.BackgroundProperty, "Theme.Transparent");
            familyDots.ToolTip = HoverText(ArmourAssetWindow.CommentLines(entry.Comments));
        }
        DockPanel.SetDock(familyDots, Dock.Right); family.Children.Add(familyDots);
        var name = new StackPanel();
        name.Children.Add(new TextBlock { Text = entry.Name, TextWrapping = TextWrapping.Wrap });
        if (row.ShowRace)
        {
            var raceLabel = new TextBlock { Text = row.Race.Name };
            raceLabel.SetResourceReference(ForegroundProperty, "Theme.TextMuted");
            name.Children.Add(raceLabel);
        }
        family.Children.Add(name);
        family.ContextMenu = owner.EntryMenu(entry);
        PromptTargetContext.SetProvider(family, (_, fields) => { fields.Add("Family", entry.Name); fields.Add("Folder", entry.FolderId); fields.Add("Race", row.Race.Name); });
        WireDragSource(family, () => owner.StartEntryDrag(family, row));
        owner.WireDrop(family, row, null, null);
        _grid.Children.Add(family);
        for (var g = 0; g < 2 && owner.VisibleSlots.Length > 0; g++)
        {
            var sex = g == 0 ? "m" : "f";
            var first = 1 + g * (owner.VisibleSlots.Length + 1);
            var label = new TextBlock { Text = sex.ToUpperInvariant(), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
            Grid.SetColumn(label, first); _grid.Children.Add(label);
            for (var s = 0; s < owner.VisibleSlots.Length; s++)
            {
                var slot = owner.VisibleSlots[s];
                var pieces = owner.Pieces(row, sex, slot.Code).ToArray();
                var coverage = owner.RaceCoverage(row, sex, slot.Code);
                var stack = new StackPanel { MinHeight = owner.IconSize + 4, Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
                var cell = new Border { Background = owner.TryFindResource("Theme.ControlBackground") as Brush, Child = stack, Margin = new Thickness(1), BorderThickness = new Thickness(1) };
                if ((pieces.Length > 0 && coverage.Missing.Length > 0) || (pieces.Length == 0 && coverage.Other.Length > 0))
                    cell.SetResourceReference(BorderBrushProperty, "Theme.Error");
                Grid.SetColumn(cell, first + s + 1); _grid.Children.Add(cell);
                owner.WireDrop(cell, row, slot.Code, sex);
                foreach (var piece in pieces)
                {
                    var labelText = piece.Blank ? UiText.Get("Equipment.ArmourBrowser.BlankCdfCaption") : UiText.Get("Equipment.ArmourBrowser.NoImageCaption");
                    var title = $"{entry.Label} | {owner.RaceName(piece.Race)} {(sex == "m" ? UiText.Get("Equipment.AssetBrowser.MaleGenderLabel") : UiText.Get("Equipment.AssetBrowser.FemaleGenderLabel"))} | {slot.Name}";
                    var fallback = new TextBlock { Text = labelText, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    var lines = new List<string> { title, piece.Path, ArmourAssetWindow.CompactText(piece.Compact) };
                    if (coverage.Missing.Length > 0) lines.Add(UiText.Format("Equipment.ArmourBrowser.MissingRaceVariantsLine", string.Join(", ", coverage.Missing)));
                    if (piece.Comment is { } comment) lines.AddRange(ArmourAssetWindow.CommentLines([comment]));
                    if (piece.Blank) lines.Add(UiText.Get("Equipment.ArmourBrowser.BlankCdfWithoutThumbnailHint"));
                    var hover = HoverText(lines);
                    var tile = new Grid { IsHitTestVisible = false };
                    tile.Children.Add(fallback);
                    if (piece.Comment is { } note) tile.Children.Add(CommentDots([note]));
                    var button = new Button { Content = tile, Width = owner.IconSize, Height = owner.IconSize,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                        Padding = new Thickness(1), Margin = new Thickness(0, 1, 0, 1), ToolTip = hover };
                    AutomationProperties.SetName(button, title);
                    button.Click += async (_, _) => await owner.SelectPieceAsync(entry, piece);
                    button.ContextMenu = owner.PieceMenu(entry, piece);
                    PromptTargetContext.SetProvider(button, (_, fields) => owner.AddPiecePrompt(fields, entry, piece));
                    WireDragSource(button, () => owner.StartPieceDrag(button, row, piece));
                    stack.Children.Add(button); _buttons.Add((button, piece));
                    if (!piece.Blank) _ = LoadTile(owner, tile, hover, lines, piece, token);
                }
                if (pieces.Length == 0)
                {
                    if (coverage.Other.Length > 0)
                    {
                        var available = string.Join(", ", coverage.Other.Select(p => owner.RaceName(p.Race)).Distinct());
                        var lines = new List<string> { UiText.Format("Equipment.ArmourBrowser.MissingSlotForRaceAndGender", slot.Name, row.Race.Name, UiText.Get(sex == "m" ? "Equipment.AssetBrowser.MaleGenderLabel" : "Equipment.AssetBrowser.FemaleGenderLabel")), UiText.Format("Equipment.ArmourBrowser.AvailableRaceVariantsLine", available) };
                        lines.AddRange(coverage.Other.Select(p => owner.RaceName(p.Race) + ": " + p.Path));
                        stack.Children.Add(new TextBlock { Text = UiText.Get("Equipment.ArmourBrowser.OtherRacesTileHint"), TextAlignment = TextAlignment.Center,
                            ToolTip = HoverText(lines), Margin = new Thickness(1) });
                    }
                }
            }
        }
        RefreshState();
    }

    private static TextBlock HoverText(IEnumerable<string> lines) => new() { Text = string.Join('\n', lines), TextWrapping = TextWrapping.Wrap, MaxWidth = 480 };

    private static StackPanel CommentDots(IReadOnlyList<EquipmentComment> comments)
    {
        var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        if (comments.Any(c => !string.IsNullOrWhiteSpace(c.Note))) dots.Children.Add(Dot("Theme.PreviewIncluded", UiText.Get("Equipment.ArmourBrowser.CommentNoteBadge")));
        if (comments.Any(c => !string.IsNullOrWhiteSpace(c.Action))) dots.Children.Add(Dot("Theme.Link", UiText.Get("Equipment.ArmourBrowser.CommentActionBadge")));
        return dots;
    }

    private static Ellipse Dot(string brush, string label)
    {
        var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(1), IsHitTestVisible = false };
        dot.SetResourceReference(Shape.FillProperty, brush);
        AutomationProperties.SetName(dot, label);
        return dot;
    }

    private static async Task LoadTile(ArmourAssetWindow owner, Grid tile, TextBlock hover, List<string> lines, WearableBrowserPiece piece, CancellationToken token)
    {
        var result = await owner.LoadThumbnailAsync(piece, token);
        if (token.IsCancellationRequested || result is null) return;
        if (result.Image is { } image) { tile.Children.RemoveAt(0); tile.Children.Insert(0, new Image { Source = image, Stretch = Stretch.Uniform }); }
        if (result.References is { } refs) { lines.Add(UiText.Format("Equipment.AssetBrowser.ChrFileLine", refs.Chr)); lines.Add(UiText.Format("Equipment.AssetBrowser.DiffuseFileLine", refs.Diffuse)); }
        if (result.OriginalNames.Length > 0) lines.Add(UiText.Format("Equipment.AssetBrowser.OriginalChrNamesLine", string.Join(", ", result.OriginalNames)));
        if (result.Ownership is { } ownership && (ownership.ChrOwner || ownership.DiffuseOwner))
        {
            var label = ownership.ChrOwner && ownership.DiffuseOwner ? UiText.Get("Equipment.ArmourBrowser.ChrDiffuseOwnerBadge") : ownership.ChrOwner ? UiText.Get("Equipment.ArmourBrowser.ChrOnlyOwnerBadge") : UiText.Get("Equipment.ArmourBrowser.DiffuseOnlyOwnerBadge");
            var brush = ownership.ChrOwner && ownership.DiffuseOwner ? "Theme.PreviewIncluded" : ownership.ChrOwner ? "Theme.Error" : "Theme.Link";
            var dot = Dot(brush, label);
            dot.HorizontalAlignment = HorizontalAlignment.Left; dot.VerticalAlignment = VerticalAlignment.Bottom;
            tile.Children.Add(dot); lines.Add(label);
        }
        if (result.Image is null) lines.Add(UiText.Get("Equipment.ArmourBrowser.GeneratePiecesForMissingThumbnailHint"));
        lines.AddRange(result.Warnings);
        hover.Text = string.Join('\n', lines);
    }
    private void RefreshState()
    {
        if (Owner is not { } owner) return;
        foreach (var (button, piece) in _buttons)
        {
            var key = owner.IsStaged(piece) ? "Theme.PreviewPending" : owner.IsSelected(piece)
                ? owner.IsRendered(piece) ? "Theme.PreviewIncluded" : "Theme.PreviewPending" : "Theme.Border";
            button.BorderThickness = new Thickness(owner.IsStaged(piece) || owner.IsSelected(piece) ? 2 : 1);
            button.SetResourceReference(BorderBrushProperty, key);
        }
    }
    private static void WireDragSource(FrameworkElement element, Action start)
    {
        Point? anchor = null;
        element.PreviewMouseLeftButtonDown += (_, e) => anchor = e.GetPosition(element);
        element.PreviewMouseLeftButtonUp += (_, _) => anchor = null;
        element.PreviewMouseMove += (_, e) =>
        {
            if (anchor is not { } from || e.LeftButton != MouseButtonState.Pressed) { anchor = null; return; }
            var to = e.GetPosition(element);
            if (Math.Abs(to.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(to.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            anchor = null; start();
        };
    }
}
