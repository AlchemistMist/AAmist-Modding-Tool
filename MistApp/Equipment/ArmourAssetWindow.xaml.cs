// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MistCore.Blender;
using MistModules.Contracts;
using MistUi.Blender;
using PromptTargetContext = MistUi.PromptContext.PromptContext;

namespace MistApp.Equipment;

public partial class ArmourAssetWindow : Window
{
    internal static (string Code, string Name)[] Slots =>
        [("hm", UiText.Get("Equipment.AssetBrowser.ApparelHeadSlot")), ("ar", UiText.Get("Equipment.AssetBrowser.ApparelChestSlot")), ("gv", UiText.Get("Equipment.AssetBrowser.ApparelGlovesSlot")), ("pt", UiText.Get("Equipment.AssetBrowser.ApparelLegsSlot")), ("bo", UiText.Get("Equipment.AssetBrowser.ApparelFeetSlot")),
         ("cp", UiText.Get("Equipment.AssetBrowser.ApparelCapeSlot"))];
    private const int MaxIconPixels = PiecePreviewCache.Size / 4;
    private static readonly string[] Sections = ["sets", "cosplay", "capes", "loose", "unsorted"];
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly StringComparer DisplayOrder = StringComparer.Create(CultureInfo.CurrentCulture,
        CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
    internal const double NameWidth = 165;
    internal const double GenderWidth = 28;
    internal (string Code, string Name)[] VisibleSlots { get; private set; } = [];
    internal double CellWidth { get; private set; } = 40;
    internal double IconSize { get; private set; } = 32;
    private const string DefaultRace = "nu";
    internal const string AllRaceCode = "all";
    private static WearableBrowserRace AllRaces => new(AllRaceCode, UiText.Get("Equipment.ArmourBrowser.AllRacesFilter"));
    internal string CurrentRace => (Race.SelectedItem as WearableBrowserRace)?.Code ?? DefaultRace;
    internal event Action? RowsChanged;
    internal event Action? PieceStateChanged;

    private readonly LiveWearableCatalogue _live;
    private readonly Router _router;
    private readonly BlenderSessionPool _sessions;
    private readonly BlenderSessionLease _lease;
    private readonly SharedFamilyFilter? _sharedFilter;
    private readonly LiveFamilyDraft _draft = new();
    private readonly Dictionary<WearableReviewMode, WearableReviewWindow> _reviews = [];
    private readonly Dictionary<string, WearableBrowserPiece> _selected = [];
    private readonly AssetHoverDetailsCache _references = new();
    private readonly SemaphoreSlim _thumbnailWork = new(3);
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly string _jobId = "set-" + Guid.NewGuid().ToString("N");
    private WearableBrowserSnapshot? _snapshot;
    private WearableBrowserEntry[] _entries = [];
    private readonly Dictionary<string, CheckBox> _slotChecks = [];
    private HashSet<string> _availableSlots = [];
    private HashSet<string>? _sharedPaths;
    private HashSet<string> _draftPaths = new(Paths);
    private LiveFamilyDraftWindow? _draftWindow;
    private WearableBrowserPiece? _focused;
    private string? _folder;
    private string? _blender;
    private bool _initializing = true, _refreshing, _closed, _staging, _previewQueued, _fitQueued, _firstPreview = true;
    private bool _dpiSizingPending;
    private int _readVersion, _pieceVersion;
    private CancellationTokenSource? _render;
    private PreviewPart[] _displayed = [];
    public bool IsRendering => _render is not null;
    public event Action? NewPreviewRequested;
    public event Action? LiveFilesRefreshed;
    public event Action? CompactLinksChanged;
    public event Action<SharedFamilyFilter>? RelatedPreviewRequested;

    internal ArmourAssetWindow(LiveWearableCatalogue live, Router router, int number, BlenderSessionPool sessions,
        string? blender = null, SharedFamilyFilter? sharedFilter = null)
    {
        _live = live; _router = router; _sessions = sessions; _blender = blender; _sharedFilter = sharedFilter;
        _lease = sessions.Acquire();
        InitializeComponent();
        AssetManagerPreviewLayout.Attach(BlenderPane, TexturePane, PreviewSplitter, BlenderRow, PreviewSplitterRow, TextureRow);
        Title = UiText.Format("Equipment.ArmourBrowser.NumberedWindowTitle", number) + (sharedFilter is null ? "" : sharedFilter.IncludeDiffuse ? UiText.Get("Equipment.ArmourBrowser.SharedChrAndDiffuseWindowSuffix") : UiText.Get("Equipment.ArmourBrowser.SharedChrWindowSuffix"));
        foreach (var (code, name) in Slots)
        {
            var check = new CheckBox { Content = name, IsChecked = true, Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = UiText.Format("Equipment.ArmourBrowser.ToggleSlotForBothGendersHint", name.ToLowerInvariant()) };
            check.Checked += SlotColumnChanged;
            check.Unchecked += SlotColumnChanged;
            _slotChecks.Add(code, check);
            SlotColumns.Children.Insert(SlotColumns.Children.IndexOf(CosplayColumn), check);
        }
        Viewport.Attach(_lease.Session.Frames);
        PromptTargetContext.SetProvider(Viewport, (_, fields) =>
        {
            fields.Add("View", "Assembled armour preview");
            foreach (var piece in _displayed) fields.Add("CDF (" + piece.Part + ")", piece.Cdf);
        });
        InstallAffixPrompt();
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); Filter(); };
        _previewTimer.Tick += async (_, _) => { _previewTimer.Stop(); await RenderQueuedAsync(); };
        WearableRows.AddHandler(DragDrop.DragOverEvent, new DragEventHandler(ScrollDuringDrag), handledEventsToo: true);
        DpiChanged += ScheduleDpiSizing;
        Loaded += async (_, _) => { if (_snapshot is null && !_refreshing) await LoadCatalogueAsync(); };
        Closed += (_, _) =>
        {
            _closed = true; _searchTimer.Stop(); _previewTimer.Stop(); _thumbnailLifetime.Cancel();
            _affixFilterWindow?.Close();
            _render?.Cancel();
            if (IsRendering) _lease.Session.Stop();
            _textureLease?.Dispose(); Viewport.Dispose(); _lease.Dispose();
        };
        _initializing = false;
    }

    private async Task LoadCatalogueAsync(bool preserve = false)
    {
        var version = ++_readVersion;
        _refreshing = true;
        try
        {
            var (snapshot, shared) = await Task.Run(() =>
            {
                var data = _live.BrowserSnapshot();
                if (_sharedFilter is null) return (data, (HashSet<string>?)null);
                using var json = _live.Snapshot();
                return (data, _live.SharedAssets.Find(_live.GameRoot, json.RootElement, _sharedFilter).Paths.ToHashSet(Paths));
            });
            if (_closed || version != _readVersion) return;
            _snapshot = snapshot; _sharedPaths = shared;
            _ = LoadAffixFiltersAsync();
            _entries = snapshot.Entries.Where(e => shared is null || e.Pieces.Any(p => shared.Contains(p.Path)))
                .OrderBy(e => Array.IndexOf(Sections, e.Section)).ThenBy(e => e.Folder, DisplayOrder)
                .ThenBy(e => e.Name, DisplayOrder).ToArray();
            var race = preserve ? CurrentRace : _sharedFilter?.Context.Split('_')[0] ?? CurrentRace;
            var folder = _folder;
            _initializing = true;
            WearableBrowserRace[] raceOptions = [AllRaces, .. snapshot.Races];
            Race.ItemsSource = raceOptions;
            Race.SelectedItem = raceOptions.FirstOrDefault(r => r.Code == race) ?? snapshot.Races.FirstOrDefault(r => r.Code == DefaultRace);
            SetAffixRaces(raceOptions);
            _availableSlots = _entries.SelectMany(e => e.Pieces).Select(p => p.Slot).ToHashSet();
            SetVisibleSlots();
            BuildFolders(folder);
            _initializing = false;
            var all = _entries.SelectMany(e => e.Pieces).ToDictionary(p => p.Path, Paths);
            foreach (var slot in _selected.Keys.ToArray())
                if (all.TryGetValue(_selected[slot].Path, out var piece) && !piece.Blank) _selected[slot] = piece;
                else _selected.Remove(slot);
            UpdateSizing(); Filter(preserve);
            Status.Text = UiText.Get("Equipment.ArmourBrowser.ReadySelectMatchingPiecesHint");
            if (preserve && _focused is { } focused && all.TryGetValue(focused.Path, out var current))
                await FocusPieceAsync(_entries.First(e => e.Pieces.Contains(current)), current);
            else if (preserve) await FocusPieceAsync(null, null);
            UpdatePieceState();
            if (BrowserTabs.SelectedItem == AffixTab) _ = PrepareAffixTabAsync();
            if (preserve) QueuePreview();
        }
        catch (Exception ex) { if (!_closed && version == _readVersion) Status.Text = ex.Message; }
        finally { if (version == _readVersion) { _refreshing = false; _initializing = false; } }
    }

    private void BuildFolders(string? preserve)
    {
        Folders.Items.Clear(); _folder = null;
        var all = new TreeViewItem { Header = UiText.Get("Equipment.AssetBrowser.AllFoldersFilter") }; Folders.Items.Add(all);
        var chosen = all;
        foreach (var section in Sections)
        {
            var groups = _entries.Where(e => e.Section == section).GroupBy(e => e.FolderId).ToArray();
            if (groups.Length == 0) continue;
            var branch = new TreeViewItem { Header = UiText.Get(section switch
            {
                "sets" => "Equipment.ArmourBrowser.SetsFolderGroup",
                "cosplay" => "Equipment.ArmourBrowser.CosplaySlotLabel",
                "capes" => "Equipment.ArmourBrowser.CapesFolderGroup",
                "loose" => "Equipment.ArmourBrowser.LooseFilesFolderGroup",
                _ => "Equipment.ArmourBrowser.UnsortedFolderGroup",
            }), IsExpanded = section == "sets", Tag = section };
            Folders.Items.Add(branch);
            if (section == "unsorted" || preserve == section) { if (preserve == section) chosen = branch; if (section == "unsorted") continue; }
            foreach (var group in groups)
            {
                var node = new TreeViewItem { Header = group.First().Folder, Tag = group.Key };
                branch.Items.Add(node);
                if (preserve == group.Key) { chosen = node; branch.IsExpanded = true; }
            }
        }
        chosen.IsSelected = true;
        _folder = chosen.Tag as string;
    }

    private void Filter(bool preserve = false)
    {
        if (_snapshot is null || _initializing) return;
        var query = Query.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var race = Race.SelectedItem as WearableBrowserRace ?? _snapshot.Races.First(r => r.Code == DefaultRace);
        var allRaces = race.Code == AllRaceCode;
        var races = allRaces ? _snapshot.Races : [race];
        var scroll = FindScroll(WearableRows);
        var anchor = preserve ? scroll?.VerticalOffset ?? 0 : 0;
        var anchorIndex = (int)anchor;
        var anchorRow = preserve && anchorIndex < WearableRows.Items.Count
            ? WearableRows.Items[anchorIndex] as WearableGridRow : null;
        var sets = _entries.Where(e => (_folder is null || _folder == e.FolderId || _folder == e.Section)
            && (allRaces || e.Pieces.Any(p => (p.Race == "da") == (race.Code == "da")))
            && query.All(word => e.Label.Contains(word, StringComparison.OrdinalIgnoreCase) || e.Pieces.Any(p =>
                p.Path.Contains(word, StringComparison.OrdinalIgnoreCase) || p.Compact.PrimaryId?.ToString() == word
                || p.Compact.Rows.Any(link => link.Id.ToString() == word))));
        var matches = sets.SelectMany(set => races.Select(r => new WearableGridRow(set, r, allRaces))).ToArray();
        // The All view has multiple rows per family, so the old row index may point to a different family.
        if (anchorRow is not null)
        {
            var index = Array.FindIndex(matches, row => row.Set.Id == anchorRow.Set.Id);
            if (index >= 0)
                anchor = index + Math.Max(0, Array.FindIndex(races, r => r.Code == anchorRow.Race.Code))
                    + (anchor - anchorIndex);
        }
        WearableRows.ItemsSource = matches;
        ResultCount.Text = allRaces ? UiText.Format("Equipment.AssetBrowser.ResultRowCount", matches.Length) : UiText.Format("Equipment.AssetBrowser.MatchCount", matches.Length);
        if (matches.Length > 0)
        {
            WearableRows.UpdateLayout();
            FindScroll(WearableRows)?.ScrollToVerticalOffset(anchor);
        }
    }

    internal IEnumerable<WearableBrowserPiece> Pieces(WearableGridRow row, string gender, string slot) =>
        row.Set.Pieces.Where(p => p.Race == row.Race.Code && p.Gender == gender && p.Slot == slot && (_sharedPaths?.Contains(p.Path) ?? true));
    internal bool IsSelected(WearableBrowserPiece p) => _selected.TryGetValue(p.Slot, out var selected) && Paths.Equals(p.Path, selected.Path);
    internal bool IsRendered(WearableBrowserPiece p) => _displayed.Any(s => Paths.Equals(s.Cdf, p.Path));
    internal bool IsStaged(WearableBrowserPiece p) => _draftPaths.Contains(p.Path);
    private void FolderChanged(object sender, RoutedPropertyChangedEventArgs<object> e) { if (_initializing) return; _folder = (e.NewValue as TreeViewItem)?.Tag as string; Filter(); }
    private void SearchChanged(object sender, TextChangedEventArgs e) { if (_initializing) return; _searchTimer.Stop(); _searchTimer.Start(); }
    private void ClearSearch(object sender, RoutedEventArgs e) => Query.Clear();
    private void SetVisibleSlots() => VisibleSlots = Slots.Where(s => _availableSlots.Contains(s.Code) && _slotChecks[s.Code].IsChecked == true).ToArray();
    private void SlotColumnChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        SetVisibleSlots();
        UpdateSizing();
    }
    private void RaceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        ClearSelection(); Filter(preserve: true);
    }
    private void BrowserSizeChanged(object sender, SizeChangedEventArgs e) { if (!_initializing) UpdateSizing(); }
    private void ScheduleDpiSizing(object sender, DpiChangedEventArgs e)
    {
        // Image DPI notifications bubble up during measure. Only a change to the window DPI
        // affects the grid, and rebuilding columns must wait until that layout pass ends.
        if (!ReferenceEquals(e.OriginalSource, this) || _initializing || _closed || _dpiSizingPending) return;
        _dpiSizingPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _dpiSizingPending = false;
            if (!_closed && !_initializing) UpdateSizing();
        }));
    }

    private void UpdateSizing()
    {
        var n = Math.Max(1, VisibleSlots.Length * 2);
        var maxSize = Math.Max(32, Math.Floor(MaxIconPixels / VisualTreeHelper.GetDpi(WearableRows).DpiScaleX));
        var width = Math.Clamp(Math.Floor((WearableRows.ActualWidth - NameWidth - 2 * GenderWidth - 26) / n), 38, maxSize + 6);
        CellWidth = width; IconSize = width - 6;
        GridHeader.Children.Clear(); GridHeader.ColumnDefinitions.Clear();
        SetColumns(GridHeader);
        AddHeader(UiText.Get("Equipment.ArmourBrowser.FamilyColumnHeading"), 0);
        for (var g = 0; g < 2 && VisibleSlots.Length > 0; g++)
        {
            var start = 1 + g * (VisibleSlots.Length + 1);
            AddHeader(g == 0 ? "M" : "F", start);
            for (var i = 0; i < VisibleSlots.Length; i++) AddHeader(VisibleSlots[i].Name, start + i + 1);
        }
        RowsChanged?.Invoke();
        void AddHeader(string label, int column)
        {
            var text = new TextBlock { Text = label, ToolTip = label, Margin = new Thickness(2),
                FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(text, column); GridHeader.Children.Add(text);
        }
    }
    internal void SetColumns(Grid grid)
    {
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(NameWidth) });
        for (var g = 0; g < 2 && VisibleSlots.Length > 0; g++)
        {
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(GenderWidth) });
            foreach (var _ in VisibleSlots) grid.ColumnDefinitions.Add(new() { Width = new GridLength(CellWidth) });
        }
    }
    private void BrowserScrolled(object sender, ScrollChangedEventArgs e) { if (e.HorizontalChange != 0) HeaderScroll.ScrollToHorizontalOffset(e.HorizontalOffset); }
    internal static ScrollViewer? FindScroll(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindScroll(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }
    private void NewWindow(object sender, RoutedEventArgs e) => NewPreviewRequested?.Invoke();
    private async void RefreshFiles(object sender, RoutedEventArgs e)
    {
        if (_refreshing) return;
        RefreshButton.IsEnabled = false; Status.Text = UiText.Get("Equipment.ArmourBrowser.ReadingWearableFilesStatus");
        try { await Task.Run(_live.Refresh); if (!_closed) LiveFilesRefreshed?.Invoke(); }
        catch (Exception ex) { if (!_closed) Status.Text = ex.Message; }
        finally { if (!_closed) RefreshButton.IsEnabled = true; }
    }
    public void RefreshLiveFiles() { ClearThumbnailCache(); _ = LoadCatalogueAsync(preserve: true); foreach (var review in _reviews.Values) review.RefreshFindings(); }
    public void RefreshCompactLinks() { _ = LoadCatalogueAsync(preserve: true); if (_reviews.TryGetValue(WearableReviewMode.Compact, out var review)) review.RefreshFindings(); }
    public void RefreshPieceCache() { ClearThumbnailCache(); RowsChanged?.Invoke(); }
}
