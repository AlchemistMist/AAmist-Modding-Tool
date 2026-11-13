// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using MistModules.Npcs.Services;
namespace MistApp.Shell;

/// <summary>Pack comparisons are independent of the main gallery's search and selection.</summary>
public sealed class RelatedOutfitPacksView : UserControl
{
    private readonly WrapPanel filters=new();
    private readonly TextBlock count=new(){Margin=new Thickness(4),TextWrapping=TextWrapping.Wrap};
    private readonly ListBox results=new();
    private readonly HashSet<string> enabledSlots=[];
    private readonly List<Button> slotButtons=[];
    private List<RelatedOutfitPack> matches=[];
    private IReadOnlyList<OutfitPackSummary> catalogue=[];
    private IReadOnlyList<OutfitNpc> sourceUsers=[];
    private IReadOnlyDictionary<string,long> sourceItems=new Dictionary<string,long>();
    private long? sourceId;
    private string race="";
    private bool slotsInitialized;
    private readonly Func<OutfitPackSummary,OutfitNpc,Task> preview;
    public RelatedOutfitPacksView(Func<OutfitPackSummary,OutfitNpc,Task> preview)
    {
        this.preview=preview;
        var root=new DockPanel();var top=new StackPanel();
        top.Children.Add(new TextBlock{Text="Related packs",FontWeight=FontWeights.SemiBold,Margin=new Thickness(4)});
        var actions=new WrapPanel();AddAction(actions,"All slots",()=>{enabledSlots.UnionWith(sourceItems.Keys);Update();});AddAction(actions,"No slots",()=>{enabledSlots.Clear();Update();});top.Children.Add(actions);
        filters.ToolTip="Show packs sharing the same item ID in any selected slot. Empty slots never match.";top.Children.Add(filters);top.Children.Add(count);DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        results.SetValue(VirtualizingPanel.IsVirtualizingProperty,true);results.SetValue(VirtualizingPanel.VirtualizationModeProperty,VirtualizationMode.Recycling);results.SetValue(VirtualizingPanel.ScrollUnitProperty,ScrollUnit.Pixel);results.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);
        results.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{if(e.OriginalSource is ScrollViewer viewer&&viewer.VerticalOffset+viewer.ViewportHeight>=viewer.ExtentHeight-100)More();}));root.Children.Add(results);Content=root;
        count.Text="Select a pack to compare its items.";count.ToolTip="Matches all packs, independent of the main search and zone/race filters.";
    }
    private static void AddAction(Panel parent,string label,Action action){var button=new Button{Content=label,Margin=new Thickness(2),Padding=new Thickness(5,2,5,2)};button.Click+=(_,_)=>action();parent.Children.Add(button);}
    public string[]? CaptureSlots()=>slotsInitialized?enabledSlots.Order().ToArray():null;
    public void RestoreSlots(string[]? slots){if(slots==null)return;slotsInitialized=true;enabledSlots.Clear();enabledSlots.UnionWith(slots);Update();}
    public void SetContext(IReadOnlyList<OutfitPackSummary> all,long? id,IReadOnlyDictionary<string,long> items,IReadOnlyList<OutfitNpc> users,string preferredRace)
    {
        catalogue=all;sourceId=id;sourceItems=new Dictionary<string,long>(items);sourceUsers=users;race=preferredRace;
        if(!slotsInitialized&&id.HasValue){enabledSlots.UnionWith(items.Keys);slotsInitialized=true;}
        filters.Children.Clear();slotButtons.Clear();
        foreach(var slot in items.Keys.Where(k=>items[k]>0||new[]{"headgear_id","shirt_id","glove_id","pants_id","shoes_id","mainhand_id","offhand_id","ranged_id","musical_id"}.Contains(k)))
        {
            var button=new Button{Content=NpcOutfitView.SlotName(slot),Tag=slot,Margin=new Thickness(2),Padding=new Thickness(5,2,5,2),ToolTip=items[slot]>0?$"Match {NpcOutfitView.SlotName(slot)} item {items[slot]}":"This slot is empty",IsEnabled=items[slot]>0};
            button.Click+=(_,_)=>{if(!enabledSlots.Add(slot))enabledSlots.Remove(slot);Update();};slotButtons.Add(button);filters.Children.Add(button);
        }
        Update();
    }
    private void Update()
    {
        foreach(var button in slotButtons){var active=button.IsEnabled&&enabledSlots.Contains((string)button.Tag);button.SetResourceReference(Control.BackgroundProperty,active?"Theme.SelectionBackground":"Theme.ControlBackground");button.SetResourceReference(Control.ForegroundProperty,active?"Theme.TextBright":"Theme.TextDim");}
        matches=sourceId.HasValue?NpcOutfitService.RelatedPacks(catalogue,sourceId.Value,sourceItems,enabledSlots):[];
        results.Items.Clear();count.Text=sourceId==null?"Select a pack to compare its items.":$"{matches.Count:N0} related packs - matches any selected slot.";More();
    }
    private void More()
    {
        foreach(var related in matches.Skip(results.Items.Count).Take(500))
        {
            var row=new DockPanel{Margin=new Thickness(2),HorizontalAlignment=HorizontalAlignment.Stretch};var cameras=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(cameras,Dock.Right);row.Children.Add(cameras);
            foreach(var gender in new[]{"m","f"})
            {
                var npc=NpcOutfitService.RelatedPreviewNpc(related.Pack,sourceUsers,race,gender);var colour="Theme.OutfitGender."+gender;
                var button=new Button{Content=OutfitIcons.Camera(colour),Width=26,Height=24,Margin=new Thickness(2),Padding=new Thickness(4),IsEnabled=npc!=null,Opacity=npc==null?.35:1,ToolTip=npc==null?"No model context is available for this gender":$"Preview only: {related.Pack.Label} | {NpcOutfitService.RaceNames.GetValueOrDefault(npc.RaceCode,npc.RaceCode)} {(gender=="m"?"male":"female")}"};
                button.SetResourceReference(Control.BorderBrushProperty,colour);cameras.Children.Add(button);
                button.Click+=async(_,_)=>{if(npc==null)return;try{await preview(related.Pack,npc);}catch(Exception ex){MessageBox.Show(ex.Message,"Related outfit preview");}};
            }
            var name=new TextBlock{Text=related.Pack.Label,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=related.Pack.Label+"\nShared: "+string.Join(", ",related.MatchingSlots.Select(NpcOutfitView.SlotName))};row.Children.Add(name);
            results.Items.Add(new ListBoxItem{Content=row,HorizontalContentAlignment=HorizontalAlignment.Stretch});
        }
    }
}
