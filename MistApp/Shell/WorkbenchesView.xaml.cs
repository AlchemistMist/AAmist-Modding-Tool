// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;
using MistModules.Crafts.Services;

namespace MistApp.Shell;

public partial class WorkbenchesView : UserControl, IDataWindowSessionContent
{
    private readonly WorkbenchService _benches;
    private readonly CraftPackService _packs;
    private readonly EntityEditorView _editor;
    private readonly ObservableCollection<CraftPackRow> _rows = [];
    private readonly ObservableCollection<CraftPackMember> _members = [];
    private WorkspaceState? _restore;
    private bool _busy, _loadingMore, _loadingMembers, _hasMore, _hasMoreMembers, _searched, _restoring;
    private long _total, _memberTotal;
    private long? _benchId, _appliedBench;
    private string _query = "";
    private int _version, _memberVersion;
    private int _restoreMemberCount;
    private long? _restoreMembership;
    public bool IsBusy => _busy || _loadingMore || _loadingMembers || _restoring || _editor.IsBusy;

    public WorkbenchesView(WorkbenchService benches, CraftPackService packs)
    {
        InitializeComponent(); _benches = benches; _packs = packs;
        _editor = new EntityEditorView(benches, compactColumns: true); EditorHost.Content = _editor;
        _editor.DetailLoaded += BenchLoaded;
        _editor.BusyChanged += Update;
        Packs.ItemsSource = _rows; Crafts.ItemsSource = _members;
        Packs.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(PacksScrolled));
        Crafts.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(MembersScrolled));
        Loaded += OnLoaded; Update();
    }
    private void Update()
    {
        SearchButton.IsEnabled = SearchText.IsEnabled = BenchPacksOnly.IsEnabled = !_busy;
        FindBenchesButton.IsEnabled = !_busy && !_editor.IsBusy && Packs.SelectedItem is CraftPackRow;
        Count.Text = _searched ? UiText.Format("Crafts.WorkbenchPacksResultCount", _rows.Count, _total) : UiText.Get("Crafts.WorkbenchPacksNotSearchedYet");
        MemberCount.Text = Packs.SelectedItem is null ? "" : UiText.Format("Crafts.WorkbenchPackMembershipResultCount", _members.Count, _memberTotal);
        WorkbenchScope.Text = _benches.PackId is { } pack ? UiText.Format("Crafts.WorkbenchesForRecipePackHeading", pack)
            : _benches.CraftId is { } craft ? UiText.Format("Crafts.WorkbenchesForRecipeHeading", craft) : UiText.Get("Crafts.SearchAllCraftingWorkbenches");
        PackDetails.Visibility = DetailsToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _query = SearchText.Text; _appliedBench = BenchPacksOnly.IsChecked == true ? _benchId : null;
        await SearchAsync();
    }
    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Search_Click(sender, e); e.Handled = true; }
    }
    private void Scope_Click(object sender, RoutedEventArgs e) => Search_Click(sender, e);
    private void Details_Click(object sender, RoutedEventArgs e) => Update();
    private async Task SearchAsync()
    {
        var version = ++_version; _busy = true; _loadingMore = _hasMore = false; Update();
        var query = _query; var bench = _appliedBench;
        try
        {
            var page = await Task.Run(() => _packs.Search(query, bench));
            if (version != _version) return;
            _rows.Clear(); foreach (var row in page.Rows) _rows.Add(row);
            _total = page.Total; _searched = true; _hasMore = page.Rows.Count == 500 && _rows.Count < _total;
            Status.Text = bench is null ? UiText.Get("Crafts.FindWorkbenchesByPackOrRecipeHint")
                : UiText.Format("Crafts.RecipePacksExposedByWorkbench", bench);
            if (_rows.Count > 0) Packs.SelectedIndex = 0;
        }
        catch (Exception ex) { if (version == _version) Status.Text = ex.Message; }
        finally { if (version == _version) { _busy = false; Update(); } }
    }
    private async Task LoadMoreAsync()
    {
        if (_loadingMore || !_hasMore || _rows.Count == 0) return;
        var version = _version; var query = _query; var bench = _appliedBench; var after = _rows[^1].Id;
        _loadingMore = true;
        try
        {
            var page = await Task.Run(() => _packs.Search(query, bench, after, false));
            if (version != _version) return;
            foreach (var row in page.Rows) _rows.Add(row);
            _hasMore = page.Rows.Count == 500 && _rows.Count < _total;
        }
        catch (Exception ex) { if (version == _version) { Status.Text = ex.Message; _hasMore = false; } }
        finally { if (version == _version) { _loadingMore = false; Update(); } }
    }
    private async void PacksScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (!_busy && !_loadingMore && _hasMore && e.ViewportHeight > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 5)
            await LoadMoreAsync();
    }
    private async void PackSelected(object sender, SelectionChangedEventArgs e)
        => await LoadSelectedPackAsync();

    private async Task LoadSelectedPackAsync()
    {
        var version = ++_memberVersion; _members.Clear(); _hasMoreMembers = _loadingMembers = false;
        _memberTotal = 0;
        PackTitle.Text = Packs.SelectedItem is CraftPackRow selected ? UiText.Format("Crafts.SelectedWorkbenchRecipePackHeading", selected.Id, selected.Name) : UiText.Get("Crafts.SelectPackForRecipeList");
        Update();
        if (Packs.SelectedItem is not CraftPackRow row) return;
        await LoadMembersAsync(row.Id, version, false);
        if (version != _memberVersion) return;
        while (_hasMoreMembers && _members.Count < _restoreMemberCount)
            await LoadMembersAsync(row.Id, version, true);
        if (version != _memberVersion) return;
        Crafts.SelectedItem = _members.FirstOrDefault(m => m.MembershipId == _restoreMembership);
        _restoreMemberCount = 0; _restoreMembership = null;
    }
    private async Task LoadMembersAsync(long pack, int version, bool more)
    {
        var after = more && _members.Count > 0 ? _members[^1].MembershipId : (long?)null;
        _loadingMembers = true;
        try
        {
            var page = await Task.Run(() => _packs.Members(pack, after, !more));
            if (version != _memberVersion) return;
            if (!more) _memberTotal = page.Total;
            foreach (var member in page.Rows) _members.Add(member);
            _hasMoreMembers = page.Rows.Count == 500 && _members.Count < _memberTotal;
        }
        catch (Exception ex) { if (version == _memberVersion) { Status.Text = ex.Message; _hasMoreMembers = false; } }
        finally { if (version == _memberVersion) { _loadingMembers = false; Update(); } }
    }
    private async void MembersScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (!_loadingMembers && _hasMoreMembers && Packs.SelectedItem is CraftPackRow pack
            && e.ViewportHeight > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 5)
            await LoadMembersAsync(pack.Id, _memberVersion, true);
    }
    private async void BenchLoaded(EntityDetail? detail)
    {
        _benchId = detail?.Id;
        if (!_restoring && BenchPacksOnly.IsChecked == true && _appliedBench != _benchId)
        { _appliedBench = _benchId; await SearchAsync(); }
        Update();
    }
    private async void FindBenches_Click(object sender, RoutedEventArgs e)
    {
        if (Packs.SelectedItem is not CraftPackRow row) return;
        await _editor.SearchWithFilterAsync(() => { _benches.CraftId = null; _benches.PackId = row.Id; }); Update();
    }
    private async void AllBenches_Click(object sender, RoutedEventArgs e)
    {
        await _editor.SearchWithFilterAsync(() => { _benches.CraftId = _benches.PackId = null; }); Update();
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_restore is not { } saved || _restoring) return;
        _restore = null; _restoring = true;
        try
        {
            SearchText.Text = saved.Search; _query = saved.Query; BenchPacksOnly.IsChecked = saved.BenchOnly;
            DetailsToggle.IsChecked = saved.PackDetails;
            _appliedBench = saved.AppliedBench; _benchId = saved.Bench;
            _benches.CraftId = saved.CraftFilter; _benches.PackId = saved.PackFilter; _editor.RestoreState(saved.Editor);
            if (saved.Searched)
            {
                await SearchAsync();
                while (_hasMore && _rows.Count < saved.LoadedCount) await LoadMoreAsync();
                _restoreMemberCount = saved.MemberCount; _restoreMembership = saved.Membership;
                var pack = _rows.FirstOrDefault(r => r.Id == saved.Pack);
                if (pack is not null)
                {
                    if (ReferenceEquals(Packs.SelectedItem, pack)) await LoadSelectedPackAsync();
                    else Packs.SelectedItem = pack;
                }
            }
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _restoring = false; Update(); }
    }
    public bool CanClose() => !IsBusy && _editor.CanClose();
    public string CaptureState() => JsonSerializer.Serialize(_restore ?? new WorkspaceState(SearchText.Text, _query, _searched,
        BenchPacksOnly.IsChecked == true, _benchId, _appliedBench, _benches.CraftId, null, _rows.Count, _editor.CaptureState(),
        (Packs.SelectedItem as CraftPackRow)?.Id, _benches.PackId, DetailsToggle.IsChecked == true, _members.Count,
        (Crafts.SelectedItem as CraftPackMember)?.MembershipId));
    public void RestoreState(string state)
    {
        _restore = JsonSerializer.Deserialize<WorkspaceState>(state);
        if (IsLoaded) OnLoaded(this, new RoutedEventArgs());
    }
    // Original craft-search fields remain readable in previously saved sessions.
    public sealed record WorkspaceState(string Search, string Query, bool Searched, bool BenchOnly,
        long? Bench, long? AppliedBench, long? CraftFilter, long? Craft, int LoadedCount, string Editor,
        long? Pack = null, long? PackFilter = null, bool PackDetails = true, int MemberCount = 500, long? Membership = null);
}
