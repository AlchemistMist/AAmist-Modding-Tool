// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using MistApp.Equipment;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;
using MistModules.Items.Layout;
using MistModules.Npcs.Services;
using MistUi.Blender;
namespace MistApp.Shell;

/// <summary>One pack workspace: gallery, pack-only draft, native viewport, and spawn usage.</summary>
public sealed partial class NpcOutfitView : UserControl, IDataWindowSessionContent
{
    private readonly GameDatabase database;
    private readonly NpcOutfitService service;
    private readonly NpcSpawnersService spawners;
    private readonly IconLoader icons;
    private readonly NpcOutfitThumbnails thumbnails=new();
    private readonly ListBox gallery=new(){Name="OutfitGallery"};
    private readonly TextBox search=new(){Margin=new Thickness(5),ToolTip=UiText.Get("Npcs.OutfitPackSearchHint")};
    private readonly ComboBox zoneFilter=new(){MinWidth=160,MaxWidth=300,Margin=new Thickness(3),DisplayMemberPath="Label"};
    private readonly ComboBox raceFilter=new(){Width=160,Margin=new Thickness(3),DisplayMemberPath="Label",SelectedValuePath="Code"};
    private readonly CheckBox compact=new(){Content=UiText.Get("Npcs.OutfitHideModelThumbnails"),Margin=new Thickness(5),VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock resultCount=new(){Margin=new Thickness(5)};
    private readonly StackPanel galleryHeadings=new(){Orientation=Orientation.Horizontal};
    private List<OutfitPackSummary> catalogue=[];
    private ObservableCollection<OutfitPackSummary> matches=[];
    private List<NpcSpawnLocation> locations=[];
    private readonly Dictionary<long,HashSet<string>> npcZones=[];
    private readonly Dictionary<long,string> cardRaces=[];
    private bool filtering;
    public bool Compact=>compact.IsChecked==true;
    public event Action? GalleryChanged;
    public event Action? PreviewSelectionChanged;
    public event Action? GalleryViewportChanged;
    public double GalleryHorizontalOffset{get;private set;}
    public double GalleryViewportWidth{get;private set;}=600;
    private readonly TextBox packName=new(){Margin=new Thickness(4)};
    private readonly TextBlock heading=new(){FontSize=17,FontWeight=FontWeights.SemiBold,Margin=new Thickness(5),TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock status=new(){Margin=new Thickness(5),TextWrapping=TextWrapping.Wrap};
    private readonly StackPanel fields=new();
    private readonly RelatedOutfitPacksView relatedPacks;
    private long? previewSourcePackId;
    private readonly TextBlock previewCaption=new(){Text=UiText.Get("Npcs.OutfitBlenderPreviewHeading"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(5),TextWrapping=TextWrapping.Wrap};
    private OutfitNpc? previewNpc;
    private readonly DataGrid spawnInfo=new(){IsReadOnly=true,AutoGenerateColumns=true,CanUserAddRows=false};
    private readonly BlenderFrameView viewport=new(){MinHeight=170};
    private readonly NativeBlenderSession native=new();
    private readonly Dictionary<string,BlenderAsset> assembled=[];
    private readonly Dictionary<string,long> draft=[];
    private readonly Dictionary<string,string> grades=[];
    private readonly SemaphoreSlim cardWork=new(4);
    private readonly Dictionary<long,Task<EntityDetail>> packCache=[];
    private readonly Dictionary<long,Task<OutfitItem>> itemCache=[];
    private OutfitPackSummary? selected;
    private EntityDetail? original;
    private Task<List<NpcSpawnLocation>>? spawnRead;
    private BlenderRenderJob? thumbnailJob;
    private string query="", previewContext="";
    private bool loaded,loading,searching,dirty,setting,rendering,closed,newPack;
    private int usageVersion;
    private bool initialized;
    private WorkspaceState? pendingRestore;
    private Window? owner;
    public bool IsBusy=>loading||searching||rendering||thumbnailJob!=null;
    private static readonly string[] CoreSlots=["headgear_id","shirt_id","glove_id","pants_id","shoes_id"];
    private static readonly string[] OptionalSlots=["back_id","cosplay_id","undershirt_id","underpants_id","backpack_id","stabilizer_id"];
    public string[] GallerySlots=>service.Table=="equip_pack_weapons"?["mainhand_id","offhand_id","ranged_id","musical_id"]:
        CoreSlots.Concat(OptionalSlots.Where(slot=>matches.Any(p=>(p.Id==selected?.Id?draft.GetValueOrDefault(slot):p.Items?.GetValueOrDefault(slot)??0)>0))).ToArray();
    public static bool OptionalSlot(string slot)=>OptionalSlots.Contains(slot);
    public string CardRace(OutfitPackSummary pack)=>cardRaces.TryGetValue(pack.Id,out var race)&&pack.Races.Contains(race)?race:raceFilter.SelectedItem is RaceChoice choice&&pack.Races.Contains(choice.Code)?choice.Code:pack.Races.FirstOrDefault()??"";
    public void SetCardRace(OutfitPackSummary pack,string race){cardRaces[pack.Id]=race;if(selected?.Id==pack.Id)RefreshRelated();}
    public long CardItem(OutfitPackSummary pack,string slot)=>pack.Id==selected?.Id?draft.GetValueOrDefault(slot):pack.Items?.GetValueOrDefault(slot)??0;
    public bool PieceSelected(long pack,string ctx,string key,string path)=>previewSourcePackId==pack&&previewContext==ctx&&assembled.TryGetValue(key,out var part)&&part.Path==path;
    public NpcOutfitView(GameDatabase database,NpcSpawnersService spawners,IconLoader icons,bool weapons=false)
    {
        this.database=database;this.spawners=spawners;this.icons=icons;service=new(database,weapons);relatedPacks=new(PreviewRelated);
        var root=new DockPanel();var bar=new WrapPanel{Margin=new Thickness(3)};
        AddButton(bar,weapons?UiText.Get("Npcs.OutfitAddWeaponPack"):UiText.Get("Npcs.OutfitAddClothingPack"),async()=>{if(IsBusy||!await LeaveDraft())return;var detail=await Task.Run(service.NewPackDraft);await Open(new(detail.Id,detail.Name,[]),detail);});
        AddButton(bar,UiText.Get("Npcs.OutfitGeneratePackThumbnails"),Generate);AddButton(bar,UiText.Get("Npcs.OutfitCancelThumbnailGeneration"),()=>{thumbnailJob?.Cancel();return Task.CompletedTask;});
        DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);
        var columns=new Grid();columns.ColumnDefinitions.Add(new(){Width=new GridLength(5,GridUnitType.Star),MinWidth=280});columns.ColumnDefinitions.Add(new(){Width=new GridLength(5)});columns.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star),MinWidth=280});columns.ColumnDefinitions.Add(new(){Width=new GridLength(5)});columns.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star),MinWidth=260});
        var left=new DockPanel();var searchBar=new StackPanel();
        var filters=new WrapPanel();filters.Children.Add(new TextBlock{Text=UiText.Get("Npcs.OutfitZoneFilterLabel"),VerticalAlignment=VerticalAlignment.Center});filters.Children.Add(zoneFilter);filters.Children.Add(new TextBlock{Text=UiText.Get("Npcs.OutfitRaceFilterLabel"),VerticalAlignment=VerticalAlignment.Center});filters.Children.Add(raceFilter);filters.Children.Add(compact);searchBar.Children.Add(filters);searchBar.Children.Add(resultCount);
        var find=new DockPanel();var findButton=new Button{Content=UiText.Get("Common.Search"),Margin=new Thickness(4)};DockPanel.SetDock(findButton,Dock.Right);find.Children.Add(findButton);find.Children.Add(search);searchBar.Children.Add(find);searchBar.Children.Add(new Border{Child=galleryHeadings,ClipToBounds=true});DockPanel.SetDock(searchBar,Dock.Top);left.Children.Add(searchBar);
        gallery.ItemsSource=matches;
        VirtualizingPanel.SetIsVirtualizing(gallery,true);
        VirtualizingPanel.SetVirtualizationMode(gallery,VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(gallery,ScrollUnit.Item);
        ScrollViewer.SetCanContentScroll(gallery,true);
        ScrollViewer.SetHorizontalScrollBarVisibility(gallery,ScrollBarVisibility.Auto);
        var card=new FrameworkElementFactory(typeof(NpcOutfitPackCard));card.SetBinding(NpcOutfitPackCard.EntryProperty,new Binding());card.SetBinding(NpcOutfitPackCard.OwnerProperty,new Binding{RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(NpcOutfitView),1)});gallery.ItemTemplate=new DataTemplate{VisualTree=card};left.Children.Add(gallery);columns.Children.Add(left);
        var middle=new DockPanel();var editorTop=new StackPanel();var editorTitle=new DockPanel();var editorActions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(editorActions,Dock.Right);editorTitle.Children.Add(editorActions);editorTitle.Children.Add(heading);heading.TextWrapping=TextWrapping.NoWrap;heading.TextTrimming=TextTrimming.CharacterEllipsis;AddButton(editorActions,UiText.Get("Common.Apply"),Save);AddButton(editorActions,UiText.Get("Npcs.OutfitRevertPackChanges"),async()=>{if(IsBusy||selected==null)return;if(newPack){setting=true;original=null;selected=null;newPack=false;dirty=false;draft.Clear();grades.Clear();fields.Children.Clear();packName.Text="";heading.Text="";previewNpc=null;spawnInfo.ItemsSource=null;assembled.Clear();setting=false;}else await Open(selected);RefreshCards();});editorTop.Children.Add(editorTitle);editorTop.Children.Add(packName);DockPanel.SetDock(editorTop,Dock.Top);middle.Children.Add(editorTop);var editorBody=new Grid();editorBody.RowDefinitions.Add(new(){Height=new GridLength(3,GridUnitType.Star),MinHeight=100});editorBody.RowDefinitions.Add(new(){Height=new GridLength(5)});editorBody.RowDefinitions.Add(new(){Height=new GridLength(2,GridUnitType.Star),MinHeight=140});
        editorBody.Children.Add(new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var relatedSplitter=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetRow(relatedSplitter,1);editorBody.Children.Add(relatedSplitter);Grid.SetRow(relatedPacks,2);editorBody.Children.Add(relatedPacks);middle.Children.Add(editorBody);Grid.SetColumn(middle,2);columns.Children.Add(middle);
        var right=new Grid();right.RowDefinitions.Add(new(){Height=new GridLength(3,GridUnitType.Star)});right.RowDefinitions.Add(new(){Height=new GridLength(5)});right.RowDefinitions.Add(new(){Height=new GridLength(2,GridUnitType.Star)});
        var preview=new DockPanel();var previewBar=new StackPanel();previewBar.Children.Add(previewCaption);var actions=new WrapPanel();AddButton(actions,UiText.Get("Npcs.OutfitShowAssembledPreview"),ShowOutfit);AddButton(actions,UiText.Get("Npcs.OutfitClearBlenderPreview"),async()=>{assembled.Clear();previewSourcePackId=null;previewCaption.Text=UiText.Get("Npcs.OutfitBlenderPreviewHeading");PreviewSelectionChanged?.Invoke();await Render();});previewBar.Children.Add(actions);DockPanel.SetDock(previewBar,Dock.Top);preview.Children.Add(previewBar);preview.Children.Add(viewport);right.Children.Add(preview);
        var info=new DockPanel();var infoBar=new WrapPanel();infoBar.Children.Add(new TextBlock{Text=UiText.Get("Npcs.OutfitNpcSpawnUsageHeading"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(5)});AddButton(infoBar,UiText.Get("Common.Refresh"),async()=>{await ReadSpawns();await Search();await LoadUsage();});DockPanel.SetDock(infoBar,Dock.Top);info.Children.Add(infoBar);
        spawnInfo.AutoGenerateColumns=false;foreach(var property in new[]{"Npc","Name",UiText.Get("Npcs.OutfitRaceFilterLabel"),"Gender","Zones","Count"})spawnInfo.Columns.Add(new DataGridTextColumn{Header=property switch
        {
            "Npc" => UiText.Get("Npcs.SpawnersNpcIdentifierColumn"),
            "Name" => UiText.Get("Common.Name"),
            "Race" => UiText.Get("Npcs.OutfitRaceFilterLabel"),
            "Gender" => UiText.Get("Npcs.OutfitNpcGenderColumn"),
            "Zones" => UiText.Get("Npcs.OutfitNpcSpawnZonesColumn"),
            "Count" => UiText.Get("Npcs.OutfitNpcSpawnCountColumn"),
            _ => property
        },Binding=new Binding(property),Width=property is "Name" or "Zones"?new DataGridLength(1,DataGridLengthUnitType.Star):DataGridLength.Auto});info.Children.Add(spawnInfo);Grid.SetRow(info,2);right.Children.Add(info);var horizontal=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetRow(horizontal,1);right.Children.Add(horizontal);Grid.SetColumn(right,4);columns.Children.Add(right);
        foreach(var column in new[]{1,3}){var splitter=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetColumn(splitter,column);columns.Children.Add(splitter);}root.Children.Add(columns);Content=root;
        viewport.Attach(native.Frames);
        findButton.Click+=async(_,_)=>{if(await LeaveDraft())await Search();};search.KeyDown+=async(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter&&await LeaveDraft())await Search();};
        gallery.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>
        {
            if(e.OriginalSource is not ScrollViewer viewer)return;
            GalleryHorizontalOffset=viewer.HorizontalOffset;
            GalleryViewportWidth=viewer.ViewportWidth;
            GalleryViewportChanged?.Invoke();
            galleryHeadings.RenderTransform=new TranslateTransform(-viewer.HorizontalOffset,0);
        }));
        gallery.SelectionChanged+=async(_,_)=>{if(setting)return;var next=gallery.SelectedItem as OutfitPackSummary;if(next==null||next.Id==selected?.Id)return;if(IsBusy){Reselect();return;}if(!await LeaveDraft()){Reselect();return;}await Open(next);};
        packName.TextChanged+=(_,_)=>{if(!setting)dirty=true;};
        Loaded+=async(_,_)=>{if(owner==null){owner=Window.GetWindow(this);if(owner!=null)owner.Closed+=OnClosed;}if(!loaded){loaded=true;await Initialize();initialized=true;await RestorePending();}};
        zoneFilter.SelectionChanged+=async(_,_)=>{if(!filtering&&await LeaveDraft()){BuildRaceChoices();await Search();}};
        raceFilter.SelectionChanged+=async(_,_)=>{if(!filtering&&await LeaveDraft())await Search();};
        compact.Checked+=(_,_)=>UpdateGalleryLayout();compact.Unchecked+=(_,_)=>UpdateGalleryLayout();
        status.Text=UiText.Get("Npcs.OutfitGalleryUsageInstructions");
    }
    private static void AddButton(Panel panel,string text,Func<Task> action){var button=new Button{Content=text,Margin=new Thickness(3),Padding=new Thickness(7,4,7,4)};button.Click+=async(_,_)=>{try{await action();}catch(Exception ex){MessageBox.Show(ex.Message,text);}};panel.Children.Add(button);}
    private void RefreshCards(){UpdateGalleryLayout();PreviewSelectionChanged?.Invoke();RefreshRelated();}
    public bool CanClose()
    {if(IsBusy)return false;if(!dirty)return true;var answer=MessageBox.Show(UiText.Get("Npcs.OutfitConfirmDiscardUnsavedPack"),UiText.Get("Npcs.OutfitEditorDialogTitle"),MessageBoxButton.YesNo);return answer==MessageBoxResult.Yes;}
    public string CaptureState()=>JsonSerializer.Serialize(new WorkspaceState(search.Text,selected?.Id,packName.Text,new(draft),new(grades),dirty,previewContext,(zoneFilter.SelectedItem as ZoneChoice)?.Key??"",(raceFilter.SelectedItem as RaceChoice)?.Code??"All races",Compact,newPack,relatedPacks.CaptureSlots()));
    public void RestoreState(string state)
    {
        try{pendingRestore=JsonSerializer.Deserialize<WorkspaceState>(state);if(initialized)_=RestorePending();}catch(JsonException){}
    }
    private async Task RestorePending()
    {
        var saved=pendingRestore;pendingRestore=null;if(saved==null)return;
        try
        {
            filtering=true;search.Text=saved.Query;zoneFilter.SelectedItem=((IEnumerable<ZoneChoice>)zoneFilter.ItemsSource).FirstOrDefault(z=>z.Key==NpcSpawnersService.ZoneGroupName(saved.Zone))??zoneFilter.Items[0];BuildRaceChoices();raceFilter.SelectedValue=saved.Race;compact.IsChecked=saved.Compact;filtering=false;await Search();relatedPacks.RestoreSlots(saved.RelatedSlots);
            if(saved.PackId is {} id)
            {
                var pack=catalogue.FirstOrDefault(p=>p.Id==id);if(saved.NewPack){var unsaved=await Task.Run(service.NewPackDraft);await Open(new(unsaved.Id,saved.Name,[]),unsaved);}else{if(pack==null)return;await Open(pack);}
                if(saved.Dirty){foreach(var pair in saved.Items)if(draft.ContainsKey(pair.Key))draft[pair.Key]=pair.Value;foreach(var pair in saved.Grades)if(grades.ContainsKey(pair.Key))grades[pair.Key]=pair.Value;setting=true;packName.Text=saved.Name;setting=false;await BuildFields();dirty=true;RefreshCards();}
            }
        }catch(Exception ex){status.Text=ex.Message;}finally{filtering=false;setting=false;}
    }
    public sealed record WorkspaceState(string Query,long? PackId,string Name,Dictionary<string,long> Items,Dictionary<string,string> Grades,bool Dirty,string Context,string Zone="",string Race="All races",bool Compact=false,bool NewPack=false,string[]? RelatedSlots=null);
}
