// Author: AAmistAI
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MistCore.Db.Game.Editing;
namespace MistModules.Vendors.Layout;

public partial class VendorsView
{
    private readonly ObservableCollection<EntitySearchRow> _npcResults = [];
    private bool _npcBusy, _npcLoadingMore, _npcHasMore, _npcSearched;
    private long _npcTotal;
    private string _npcQuery = "";
    private int _npcVersion;
    private void Context_Click(object sender,RoutedEventArgs e) => SetContext(sender==FindNpcToggle);
    private void SetContext(bool npcs)
    {
        FindNpcToggle.IsChecked=npcs; FindItemToggle.IsChecked=!npcs;
        NpcSearchPanel.Visibility=npcs ? Visibility.Visible : Visibility.Collapsed;
        ItemContext.Visibility=npcs ? Visibility.Collapsed : Visibility.Visible;
        ItemDetailsChanged(_items.DetailsVisible);
    }
    private async void NpcSearch_Click(object sender,RoutedEventArgs e)
    { if (_npcBusy) return; _npcQuery=NpcSearchText.Text; await SearchNpcsAsync(); }
    private void NpcSearchText_KeyDown(object sender,KeyEventArgs e)
    { if(e.Key==Key.Enter) { NpcSearch_Click(sender,e); e.Handled=true; } }
    private async Task SearchNpcsAsync()
    {
        var version=++_npcVersion; _npcBusy=true; _npcHasMore=false; Update();
        try
        {
            var query=_npcQuery; var page=await Task.Run(() => _service.SearchNpcs(query));
            if(version!=_npcVersion) return;
            _npcResults.Clear(); foreach(var row in page.Rows) _npcResults.Add(row);
            _npcTotal=page.Total; _npcSearched=true; _npcHasMore=page.Rows.Count==500 && _npcResults.Count<_npcTotal;
            if(_npcResults.Count>0) NpcResults.ScrollIntoView(_npcResults[0]);
            NpcCount.Text=$"{_npcResults.Count:N0} of {_npcTotal:N0} NPCs";
        }
        catch(Exception ex) { NpcCount.Text=ex.Message; }
        finally { _npcBusy=false; Update(); }
    }
    private async Task LoadMoreNpcsAsync()
    {
        if(_npcLoadingMore || !_npcHasMore || _npcResults.Count==0) return;
        var version=_npcVersion; var query=_npcQuery; var after=_npcResults[^1].Id; _npcLoadingMore=true;
        try
        {
            var page=await Task.Run(() => _service.SearchNpcs(query,after,false));
            if(version!=_npcVersion) return;
            foreach(var row in page.Rows) _npcResults.Add(row);
            _npcHasMore=page.Rows.Count==500 && _npcResults.Count<_npcTotal;
            NpcCount.Text=$"{_npcResults.Count:N0} of {_npcTotal:N0} NPCs";
        }
        catch(Exception ex) { _npcHasMore=false; NpcCount.Text=ex.Message; }
        finally { if(version==_npcVersion) _npcLoadingMore=false; }
    }
    private async void NpcResults_ScrollChanged(object sender,ScrollChangedEventArgs e)
    { if(!_npcBusy && e.ViewportHeight>0 && e.VerticalOffset+e.ViewportHeight>=e.ExtentHeight-5) await LoadMoreNpcsAsync(); }
    private void NpcResults_SelectionChanged(object sender,SelectionChangedEventArgs e) => Update();
    private void AddNpc_Click(object sender,RoutedEventArgs e)
    {
        if(!AddNpcButton.IsEnabled || _detail is null || NpcResults.SelectedItem is not EntitySearchRow npc) return;
        try
        {
            var row=_service.NewMerchant(_detail,npc.Id,_temporaryId--);
            _other.Add(CreateEditor(row,_itemInfo)); _npcNames[npc.Id]=npc.Name;
            RefreshLinkedNpcs(); LinkedNpcsExpander.IsExpanded=true; Update();
            Status.Text="NPC added to the draft. Apply to assign this pack and enable the NPC's merchant flag.";
        }
        catch(Exception ex) { Status.Text=ex.Message; }
    }
    private async void NewPack_Click(object sender,RoutedEventArgs e) => await StartPackAsync(false);
    private async void ClonePack_Click(object sender,RoutedEventArgs e) => await StartPackAsync(true);
    private async Task StartPackAsync(bool clone)
    {
        if(_busy || _conflicted || (clone && (_detail is null || IsNew)) || !CanLeave()) return;
        var cloneId=clone ? _detail!.Id : (long?)null; _busy=true; Update();
        try
        {
            var loaded=await Task.Run(() => { var d=_service.NewVendor(cloneId); return (Detail:d,Info:_service.ItemInfo(d)); });
            Show(loaded.Detail,loaded.Info,[]); InventoryExpander.IsExpanded=true; _editing=true;
            _setting=true; Results.SelectedItem=null; _setting=false;
            Status.Text=clone ? "Cloned inventory ready. Assign NPCs and Apply to save as a new vendor pack." : "New vendor pack draft ready. Add items and NPCs, then Apply to save.";
        }
        catch(Exception ex) { Status.Text=ex.Message; }
        finally { _busy=false; Update(); }
    }
    private static ScrollViewer? FindViewer(DependencyObject root)
    {
        if(root is ScrollViewer viewer) return viewer;
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) if(FindViewer(VisualTreeHelper.GetChild(root,i)) is { } found) return found;
        return null;
    }
    private void NestedGrid_PreviewMouseWheel(object sender,MouseWheelEventArgs e)
    {
        if(sender is not DataGrid grid) return;
        var inner=FindViewer(grid);
        if(inner is not null && inner.ScrollableHeight>0 && (e.Delta>0 ? inner.VerticalOffset>0 : inner.VerticalOffset<inner.ScrollableHeight)) return;
        e.Handled=true;
        DetailScroll.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta) { RoutedEvent=Mouse.MouseWheelEvent, Source=DetailScroll });
    }
}
