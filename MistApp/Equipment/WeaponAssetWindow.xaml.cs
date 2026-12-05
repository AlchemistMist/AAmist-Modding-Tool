// Author: AAmistAI
using MistCore.Localisation;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistModules.Items.Services;
using MistUi.Blender;
using MistUi.MapViewport;

namespace MistApp.Equipment;

internal sealed record WeaponAssetRow(WeaponAsset Asset, WeaponThumbnail? Render)
{
    public string? Thumbnail => Render?.Path;
}
internal sealed class WeaponFolderRow(string folder, WeaponAssetRow[] weapons) : INotifyPropertyChanged
{
    public string Folder => folder;
    public WeaponAssetRow[] Weapons => weapons;
    public string? SelectedPath { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Select(string? path)
    {
        if (SelectedPath == path) return;
        SelectedPath = path;
        PropertyChanged?.Invoke(this, new(nameof(SelectedPath)));
    }
}
internal sealed record WeaponMapChoice(WearableTextureMap Map)
{
    public override string ToString() => $"{Map.Slot} | {Path.GetFileName(Map.Path)}";
}

public sealed class WeaponThumbnailImage : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Read(value as string, 96);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    internal static BitmapSource? Read(string? path, int width)
    {
        if (path is null) return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var image = new BitmapImage();
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = width;
            image.StreamSource = stream; image.EndInit(); image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException) { return null; }
    }
}

public partial class WeaponAssetWindow : Window
{
    private readonly string gameRoot, cacheRoot, posePath;
    private readonly Func<ItemModelLink[]> compactLinks;
    private readonly EquipmentWorkspace workspace;
    private readonly BlenderSessionPool sessions;
    private readonly DispatcherTimer searchTimer = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private WeaponAsset[] assets = [];
    private Dictionary<string, WeaponThumbnail> thumbnails = new();
    private Task<Dictionary<string, string[][]>>? affixIndex;
    private BlenderSessionLease? lease;
    private WeaponAssetRow? selectedWeapon;
    private WeaponFolderRow? selectedFolder;
    private CancellationTokenSource? frameWait;
    private string? folder;
    private string? blender;
    private bool closed, loading, filtering, rendering;
    private int selectionVersion, textureVersion, affixVersion, previewVersion;
    internal bool IsRendering => rendering;

    internal WeaponAssetWindow(EquipmentWorkspace workspace, string gameRoot, string cacheRoot,
        Func<ItemModelLink[]> compactLinks, BlenderSessionPool sessions, string? blender)
    {
        this.workspace = workspace; this.gameRoot = gameRoot; this.cacheRoot = cacheRoot;
        this.compactLinks = compactLinks; this.sessions = sessions; this.blender = blender;
        posePath = Path.Combine(cacheRoot, "weapon-thumbnail-poses.json");
        InitializeComponent();
        AssetManagerPreviewLayout.Attach(BlenderPane, TexturePane, PreviewSplitter, BlenderRow, PreviewSplitterRow, TextureRow);
        searchTimer.Tick += (_, _) => { searchTimer.Stop(); Filter(); };
        Loaded += async (_, _) =>
        {
            UpdatePreviewActions();
            _ = UpdatePreviewAsync(warm: true);
            await Reload();
        };
        Closed += (_, _) =>
        {
            closed = true; searchTimer.Stop(); frameWait?.Cancel();
            if (rendering) lease?.Session.Stop();
            Viewport.Dispose(); lease?.Dispose();
        };
    }

    private async Task Reload()
    {
        if (loading) return;
        loading = true;
        Status.Text = UiText.Get("Equipment.WeaponBrowser.ReadingItemModelsStatus");
        try
        {
            var result = await Task.Run(() =>
            {
                ItemModelLink[] links;
                string? notice = null;
                try { links = compactLinks(); }
                catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
                { links = []; notice = UiText.Format("Equipment.WeaponBrowser.CompactLinksUnavailableStatus", ex.Message); }
                return (WeaponAssetCatalogue.Scan(gameRoot, links), notice);
            });
            if (closed) return;
            assets = result.Item1; affixIndex = null; affixVersion++;
            AffixResults.ItemsSource = null;
            AffixStatus.Text = UiText.Get("Equipment.WeaponBrowser.FilenameAffixSearchHint");
            BuildFolders();
            RefreshThumbnails();
            Status.Text = UiText.Format("Equipment.WeaponBrowser.ModelDiskAndMissingCounts", assets.Count(a => a.OnDisk), assets.Count(a => !a.OnDisk)) + result.notice;
        }
        catch (Exception ex) { if (!closed) Status.Text = ex.Message; }
        finally { loading = false; }
    }

    private void BuildFolders()
    {
        filtering = true;
        Folders.Items.Clear();
        var all = new TreeViewItem { Header = UiText.Get("Equipment.AssetBrowser.AllFoldersFilter") };
        Folders.Items.Add(all);
        var nodes = new Dictionary<string, TreeViewItem>(WeaponAssetCatalogue.Names);
        foreach (var asset in assets.Where(a => a.OnDisk))
        {
            var parts = asset.Folder["objects/".Length..].Split('/');
            var path = "objects";
            var parent = Folders.Items;
            foreach (var part in parts)
            {
                path += "/" + part;
                if (!nodes.TryGetValue(path, out var node))
                {
                    nodes.Add(path, node = new TreeViewItem { Header = part, Tag = path });
                    parent.Add(node);
                }
                parent = node.Items;
            }
        }
        const string missing = "missing";
        if (assets.Any(a => !a.OnDisk))
        {
            var node = new TreeViewItem { Header = UiText.Get("Equipment.WeaponBrowser.MissingCompactPathsFolder"), Tag = missing };
            nodes.Add(missing, node); Folders.Items.Add(node);
        }
        var selected = folder is not null && nodes.TryGetValue(folder, out var found) ? found : all;
        selected.IsSelected = true;
        folder = selected.Tag as string;
        filtering = false;
    }

    private void Filter(bool preserve = false, string? select = null)
    {
        if (filtering || Rows is null) return;
        // A reload or folder change can apply the query before the debounce fires.
        // Do not let the pending filter reset a scroll position on the new results.
        searchTimer.Stop();
        var reveal = select is not null;
        select ??= selectedWeapon?.Asset.Path;
        var scroll = ArmourAssetWindow.FindScroll(Rows);
        var offset = preserve ? scroll?.VerticalOffset ?? 0 : 0;
        var terms = Query.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var groups = assets.Where(a => folder is null || (folder == "missing" ? !a.OnDisk :
            a.OnDisk && a.Path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(a => a.Folder, WeaponAssetCatalogue.Names)
            .Where(g => terms.Length == 0 || g.Any(a => terms.All(a.Matches)))
            .Select(g => new WeaponFolderRow(g.Key, g.Select(a => new WeaponAssetRow(a, thumbnails.GetValueOrDefault(a.Key))).ToArray()))
            .ToArray();
        var match = groups.SelectMany(g => g.Weapons).FirstOrDefault(r => WeaponAssetCatalogue.Names.Equals(r.Asset.Path, select));
        var group = match is null ? null : groups.First(g => WeaponAssetCatalogue.Names.Equals(g.Folder, match.Asset.Folder));
        filtering = true;
        try
        {
            Rows.ItemsSource = groups;
            _ = SelectWeaponAsync(group, match);
        }
        finally { filtering = false; }
        if (group is not null && match is not null && reveal) RevealWeapon(group, match);
        else ArmourAssetWindow.FindScroll(Rows)?.ScrollToVerticalOffset(offset);
        ResultCount.Text = UiText.Format("Equipment.AssetBrowser.MatchCount", groups.Sum(g => g.Weapons.Length));
    }

    internal void RefreshThumbnails()
    {
        thumbnails = WeaponThumbnailCache.ReadImages(Path.Combine(cacheRoot, "images", "weapons"));
        Filter(preserve: true);
    }

    internal void Report(string message) { if (!closed) Status.Text = message; }
    private async void RefreshFiles(object sender, RoutedEventArgs e) => await Reload();
    private void Generate(object sender, RoutedEventArgs e) => workspace.GenerateWeaponThumbnails();
    private void Clean(object sender, RoutedEventArgs e) => workspace.CleanUnusedThumbnails();
    private void CancelGeneration(object sender, RoutedEventArgs e) => workspace.CancelThumbnailGeneration();
    private void FolderChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (filtering) return;
        folder = (e.NewValue as TreeViewItem)?.Tag as string;
        Filter();
    }
    private void SearchChanged(object sender, TextChangedEventArgs e) { searchTimer.Stop(); searchTimer.Start(); }
    private void ClearSearch(object sender, RoutedEventArgs e) => Query.Clear();

    private async void AssetSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!filtering && e.OriginalSource == sender && sender is ListBox { DataContext: WeaponFolderRow group } &&
            e.AddedItems.OfType<WeaponAssetRow>().FirstOrDefault() is { } row &&
            !ReferenceEquals(selectedWeapon, row) && Rows.Items.Contains(group))
            await SelectWeaponAsync(group, row);
    }

    private void WeaponRowMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Raising this on Rows skips its ScrollViewer, which is inside its template.
        if (ArmourAssetWindow.FindScroll(Rows) is not { } scroll) return;
        e.Handled = true;
        scroll.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private void RevealWeapon(WeaponFolderRow group, WeaponAssetRow row)
    {
        Rows.ScrollIntoView(group);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (closed || selectedWeapon != row || Rows.ItemContainerGenerator.ContainerFromItem(group) is not ListBoxItem container) return;
            FindTiles(container)?.ScrollIntoView(row);
        });
    }

    private static ListBox? FindTiles(DependencyObject element)
    {
        if (element is ListBox list) return list;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindTiles(VisualTreeHelper.GetChild(element, i)) is { } found) return found;
        return null;
    }

    private async Task SelectWeaponAsync(WeaponFolderRow? group, WeaponAssetRow? row)
    {
        var sameModel = WeaponAssetCatalogue.Names.Equals(selectedWeapon?.Asset.Path, row?.Asset.Path) &&
            selectedWeapon?.Asset.OnDisk == row?.Asset.OnDisk;
        var previous = selectedFolder;
        selectedFolder = group;
        selectedWeapon = row;
        if (previous != group) previous?.Select(null);
        group?.Select(row?.Asset.Path);
        var version = ++selectionVersion;
        if (!sameModel) RequestPreview();
        else if (Viewport.Visibility != Visibility.Visible)
            ThumbnailPreview.Source = WeaponThumbnailImage.Read(row?.Thumbnail, PiecePreviewCache.Size);
        UpdatePreviewActions();
        SearchSelected.IsEnabled = row?.Asset.OnDisk == true;
        TextureMaps.ItemsSource = null;
        Texture.Source = null;
        var asset = row?.Asset;
        PieceInfo.Text = asset is null ? UiText.Get("Equipment.AssetBrowser.SelectPieceToInspectHint") :
            UiText.Format("Equipment.WeaponBrowser.WeaponPieceSummary", asset.Path, asset.Kind, UiText.Get(asset.OnDisk ? "Equipment.WeaponBrowser.FileOnDiskStatus" : "Equipment.WeaponBrowser.FileMissingAtCompactPathStatus")) +
            (asset.Links.Length == 0 ? "\n" + UiText.Get("Equipment.WeaponBrowser.NoExactCompactLinkHint") : "\n" + string.Join("\n", asset.Links.GroupBy(l => l.AssetId)
                .Select(g => UiText.Format("Equipment.WeaponBrowser.CompactAssetIdLine", g.Key) + string.Join("\n", g.Where(l => l.ItemId.HasValue)
                    .Select(l => $"  #{l.ItemId} {l.Name}  [{l.Holdable ?? "?"} / {l.Slot ?? "?"}]").Distinct()))));
        if (row?.Render?.Warnings is { Length: > 0 } warnings)
            PieceInfo.Text += "\n\n" + UiText.Get("Equipment.WeaponBrowser.ThumbnailWarningsHeading") + "\n" + string.Join("\n", warnings);
        TextureHint.Text = asset?.OnDisk == true ? UiText.Get("Equipment.AssetBrowser.FindingTextureMapsStatus") : UiText.Get("Equipment.WeaponBrowser.NoModelSelectedOnDiskHint");
        if (asset?.OnDisk != true) return;
        try
        {
            var maps = await Task.Run(() => WearableDependencyIndex.TextureMaps(gameRoot, asset.Path));
            if (closed || version != selectionVersion) return;
            TextureMaps.ItemsSource = maps.Select(m => new WeaponMapChoice(m)).ToArray();
            TextureHint.Text = maps.Length == 0 ? UiText.Get("Equipment.WeaponBrowser.NoTextureMapsForModelHint") : UiText.Get("Equipment.AssetBrowser.SelectTextureMapHint");
            TextureMaps.SelectedIndex = maps.Length > 0 ? 0 : -1;
        }
        catch (Exception ex) { if (!closed && version == selectionVersion) TextureHint.Text = ex.Message; }
    }

    private async void TextureChanged(object sender, SelectionChangedEventArgs e)
    {
        var version = ++textureVersion;
        Texture.Source = null;
        if (TextureMaps.SelectedItem is not WeaponMapChoice choice) return;
        TextureHint.Text = UiText.Get("Equipment.AssetBrowser.LoadingTextureStatus");
        try
        {
            var image = await Task.Run(() =>
            {
                var path = Path.GetFullPath(Path.Combine(gameRoot, choice.Map.Path));
                if (!path.StartsWith(Path.TrimEndingDirectorySeparator(gameRoot) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)) throw new IOException(UiText.Get("Equipment.AssetBrowser.TextureOutsideGameFolderError"));
                if (!path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) return WeaponThumbnailImage.Read(path, 1024);
                var bitmap = DdsBitmap.Create(DdsLoader.Load(path, 1024)); bitmap.Freeze(); return bitmap;
            });
            if (closed || version != textureVersion) return;
            Texture.Source = image; TextureHint.Text = image is null ? UiText.Get("Equipment.AssetBrowser.TextureNotAvailableHint") : "";
        }
        catch (Exception ex) { if (!closed && version == textureVersion) TextureHint.Text = ex.Message; }
    }

    private void UpdatePreviewActions()
    {
        var available = selectedWeapon?.Asset.OnDisk == true;
        ChooseBlenderButton.Visibility = blender is null ? Visibility.Visible : Visibility.Collapsed;
        PreviewButton.Visibility = blender is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewButton.IsEnabled = available && !rendering;
        OrientationButton.IsEnabled = available;
    }

    private async void ChooseBlender(object sender, RoutedEventArgs e)
    {
        blender = BlenderExecutablePicker.Browse(this);
        if (blender is null || closed) return;
        if (selectedWeapon?.Asset.OnDisk == true) RequestPreview();
        else await UpdatePreviewAsync(warm: true);
    }

    private void Preview3D(object sender, RoutedEventArgs e) => RequestPreview();

    private void RequestPreview()
    {
        previewVersion++;
        frameWait?.Cancel();
        Viewport.Visibility = Visibility.Hidden;
        ThumbnailPreview.Source = WeaponThumbnailImage.Read(selectedWeapon?.Thumbnail, PiecePreviewCache.Size);
        PreviewHint.Text = selectedWeapon?.Asset.OnDisk == true && blender is not null
            ? UiText.Get("Equipment.AssetBrowser.UpdatingBlenderPreviewStatus")
            : ThumbnailPreview.Source is not null ? "" :
            selectedWeapon is null ? UiText.Get("Equipment.WeaponBrowser.SelectWeaponModelHint") :
            UiText.Get(selectedWeapon.Asset.OnDisk ? "Equipment.WeaponBrowser.NoThumbnailPreviewHint" : "Equipment.WeaponBrowser.NoExactFileAtCompactPath");
        UpdatePreviewActions();
        _ = UpdatePreviewAsync();
    }

    private async Task UpdatePreviewAsync(bool warm = false)
    {
        if (closed || rendering || blender is null || (!warm && selectedWeapon?.Asset.OnDisk != true)) return;
        rendering = true;
        UpdatePreviewActions();
        try
        {
            if (lease is null) { lease = sessions.Acquire(); Viewport.Attach(lease.Session.Frames); }
            var session = lease.Session;
            if (warm) await session.StartAsync(blender);
            while (!closed && selectedWeapon is { Asset.OnDisk: true } row)
            {
                var version = previewVersion;
                using var wait = new CancellationTokenSource();
                frameWait = wait;
                try
                {
                    Viewport.PrepareFrame();
                    string[] warnings = [];
                    await session.UpdateAsync(blender, gameRoot, [new BlenderAsset(row.Asset.Path, "weapon")],
                        true, result => warnings = result, snapshot: false,
                        previewPose: WeaponThumbnailPoses.LiveFor(row.Asset));
                    if (closed || version != previewVersion) continue;
                    if (session.HasVisibleGeometry)
                    {
                        await session.Frames.WaitForGenerationAsync(session.LastSceneGeneration, TimeSpan.FromSeconds(15),
                            wait.Token, () => session.IsOpen);
                        if (closed || version != previewVersion) continue;
                        ThumbnailPreview.Source = null;
                        Viewport.Visibility = Visibility.Visible;
                        PreviewHint.Text = "";
                    }
                    else PreviewHint.Text = UiText.Get("Equipment.AssetBrowser.NoPreviewableGeometryHint");
                    if (warnings.Length > 0) Report(string.Join(" ", warnings));
                }
                catch (Exception ex) { if (!closed && version == previewVersion) PreviewHint.Text = ex.Message; }
                finally { frameWait = null; }
                if (version == previewVersion) break;
            }
        }
        catch (Exception ex) { if (!closed) PreviewHint.Text = ex.Message; }
        finally { rendering = false; if (!closed) { Viewport.FinishFrame(); UpdatePreviewActions(); } }
    }

    private void EditOrientation(object sender, RoutedEventArgs e)
    {
        if (selectedWeapon is not { } row) return;
        try
        {
            var poses = WeaponThumbnailPoses.Load(posePath);
            var kind = row.Asset.Kind;
            var dialog = new Window { Owner = this, Title = UiText.Format("Equipment.WeaponBrowser.ThumbnailOrientationWindowTitle", kind), SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
            var panel = new StackPanel { Margin = new Thickness(12), MinWidth = 260 };
            var values = poses.For(kind);
            var entries = new TextBox[3];
            for (var i = 0; i < entries.Length; i++)
            {
                panel.Children.Add(new TextBlock { Text = new[] { UiText.Get("Equipment.WeaponBrowser.YawAngleLabel"), UiText.Get("Equipment.WeaponBrowser.PitchAngleLabel"), UiText.Get("Equipment.WeaponBrowser.RollAngleLabel") }[i] + UiText.Get("Equipment.WeaponBrowser.DegreeUnitsSuffix") });
                panel.Children.Add(entries[i] = new TextBox { Text = values[i].ToString(CultureInfo.CurrentCulture), Margin = new Thickness(0, 0, 0, 6) });
            }
            var message = new TextBlock { Text = UiText.Format("Equipment.WeaponBrowser.ApplyOrientationNextGenerationHint", kind), TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(message);
            var save = new Button { Content = UiText.Get("Equipment.WeaponBrowser.SaveThumbOrientationButton"), IsDefault = true, Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(save);
            save.Click += (_, _) =>
            {
                var angles = entries.Select(entry => double.TryParse(entry.Text, CultureInfo.CurrentCulture, out var angle) ? angle : double.NaN).ToArray();
                if (!angles.All(v => double.IsFinite(v) && Math.Abs(v) <= 360)) { message.Text = UiText.Get("Equipment.WeaponBrowser.ThumbnailAngleRangeHint"); return; }
                try { poses.Save(posePath, kind, angles); dialog.DialogResult = true; }
                catch (Exception ex) { message.Text = ex.Message; }
            };
            dialog.Content = panel;
            if (dialog.ShowDialog() == true) Report(UiText.Format("Equipment.WeaponBrowser.SavedOrientationGenerateHint", kind));
        }
        catch (Exception ex) { Report(ex.Message); }
    }

    private Task<Dictionary<string, string[][]>> AffixIndex()
    {
        var source = assets;
        return affixIndex ??= Task.Run(() =>
        {
            var models = WearableDependencyIndex.ModelReferenceLookup(gameRoot);
            return source.Where(a => a.OnDisk).ToDictionary(a => a.Path, a =>
            {
                string[] related = [];
                if (a.Path.EndsWith(".cdf", StringComparison.OrdinalIgnoreCase))
                    try { related = models(a.Path); }
                    catch (Exception ex) when (ex is IOException or System.Xml.XmlException or ArgumentException) { }
                return related.Prepend(a.Path).Select(WeaponAssetCatalogue.Affixes).Where(set => set.Length > 0).ToArray();
            }, WeaponAssetCatalogue.Names);
        });
    }

    private async Task SearchAffixes(WeaponAsset? selected = null)
    {
        var version = ++affixVersion;
        AffixStatus.Text = UiText.Get("Equipment.WeaponBrowser.ReadingModelAffixesStatus");
        try
        {
            var index = await AffixIndex();
            if (closed || version != affixVersion) return;
            var exact = AffixMode.SelectedIndex == 1;
            var source = selected is null ? AffixQuery.Text.Split(';').Select(WeaponAssetCatalogue.Affixes).ToArray() :
                index.GetValueOrDefault(selected.Path) ?? [];
            if (selected is not null) AffixQuery.Text = string.Join("; ", source.Select(s => string.Join(" ", s)));
            var sets = source.Where(s => s.Length > 0).Select(s => s.ToHashSet(WeaponAssetCatalogue.Names)).ToArray();
            var terms = sets.SelectMany(s => s).ToHashSet(WeaponAssetCatalogue.Names);
            var matches = assets.Where(a => index.TryGetValue(a.Path, out var names) && names.Any(s =>
                exact ? sets.Any(q => q.SetEquals(s)) : terms.Overlaps(s))).ToArray();
            AffixResults.ItemsSource = matches;
            AffixStatus.Text = terms.Count == 0 ? UiText.Get("Equipment.WeaponBrowser.EnterFilenameTokensHint") : UiText.Format("Equipment.WeaponBrowser.AffixMatchCountAcrossFolders", matches.Length);
        }
        catch (Exception ex) { if (!closed && version == affixVersion) AffixStatus.Text = ex.Message; }
    }

    private async void FindAffixes(object sender, RoutedEventArgs e) => await SearchAffixes();
    private async void AffixKeyDown(object sender, KeyEventArgs e)
    { if (e.Key == Key.Enter) { e.Handled = true; await SearchAffixes(); } }
    private async void FindSelected(object sender, RoutedEventArgs e) => await SearchAffixes(selectedWeapon?.Asset);
    private void AffixSelected(object sender, SelectionChangedEventArgs e)
    {
        if (AffixResults.SelectedItem is not WeaponAsset asset) return;
        if (Folders.Items[0] is TreeViewItem all) all.IsSelected = true;
        Query.Clear(); searchTimer.Stop();
        Filter(select: asset.Path);
        BrowserTabs.SelectedItem = PieceInfoTab;
        AffixResults.SelectedItem = null;
    }
}
