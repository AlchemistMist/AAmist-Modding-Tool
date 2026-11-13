// Author: AAmistAI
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
public sealed class NpcOutfitView : UserControl, IDataWindowSessionContent
{
    private readonly GameDatabase database;
    private readonly NpcOutfitService service;
    private readonly NpcSpawnersService spawners;
    private readonly IconLoader icons;
    private readonly NpcOutfitThumbnails thumbnails=new();
    private readonly ObservableCollection<OutfitPackSummary> packs=[];
    private readonly ListBox gallery=new();
    private readonly TextBox search=new(){Margin=new Thickness(5),ToolTip="Find a pack by ID or name"};
    private readonly ComboBox zoneFilter=new(){MinWidth=160,MaxWidth=300,Margin=new Thickness(3),DisplayMemberPath="Label"};
    private readonly ComboBox raceFilter=new(){Width=160,Margin=new Thickness(3),DisplayMemberPath="Label",SelectedValuePath="Code"};
    private readonly CheckBox compact=new(){Content="Hide 3D thumbnails",Margin=new Thickness(5),VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock resultCount=new(){Margin=new Thickness(5)};
    private readonly StackPanel galleryHeadings=new(){Orientation=Orientation.Horizontal};
    private List<OutfitPackSummary> catalogue=[];
    private List<OutfitPackSummary> matches=[];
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
    private readonly TextBlock previewCaption=new(){Text="Blender outfit view",FontWeight=FontWeights.SemiBold,Margin=new Thickness(5),TextWrapping=TextWrapping.Wrap};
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
    private bool loaded,loading,searching,hasMore=true,dirty,setting,rendering,closed,newPack;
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
        AddButton(bar,weapons?"Add weapon pack":"Add cloth pack",async()=>{if(IsBusy||!await LeaveDraft())return;var detail=await Task.Run(service.NewPackDraft);await Open(new(detail.Id,detail.Name,[]),detail);});
        AddButton(bar,"Generate pack thumbnails",Generate);AddButton(bar,"Cancel thumbnails",()=>{thumbnailJob?.Cancel();return Task.CompletedTask;});
        DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);
        var columns=new Grid();columns.ColumnDefinitions.Add(new(){Width=new GridLength(5,GridUnitType.Star),MinWidth=280});columns.ColumnDefinitions.Add(new(){Width=new GridLength(5)});columns.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star),MinWidth=280});columns.ColumnDefinitions.Add(new(){Width=new GridLength(5)});columns.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star),MinWidth=260});
        var left=new DockPanel();var searchBar=new StackPanel();
        var filters=new WrapPanel();filters.Children.Add(new TextBlock{Text="Zone",VerticalAlignment=VerticalAlignment.Center});filters.Children.Add(zoneFilter);filters.Children.Add(new TextBlock{Text="Race",VerticalAlignment=VerticalAlignment.Center});filters.Children.Add(raceFilter);filters.Children.Add(compact);searchBar.Children.Add(filters);searchBar.Children.Add(resultCount);
        var find=new DockPanel();var findButton=new Button{Content="Find",Margin=new Thickness(4)};DockPanel.SetDock(findButton,Dock.Right);find.Children.Add(findButton);find.Children.Add(search);searchBar.Children.Add(find);searchBar.Children.Add(new Border{Child=galleryHeadings,ClipToBounds=true});DockPanel.SetDock(searchBar,Dock.Top);left.Children.Add(searchBar);
        gallery.ItemsSource=packs;gallery.SetValue(VirtualizingPanel.IsVirtualizingProperty,true);gallery.SetValue(VirtualizingPanel.VirtualizationModeProperty,VirtualizationMode.Recycling);gallery.SetValue(VirtualizingPanel.ScrollUnitProperty,ScrollUnit.Pixel);gallery.SetValue(ScrollViewer.CanContentScrollProperty,true);gallery.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Auto);
        var card=new FrameworkElementFactory(typeof(NpcOutfitPackCard));card.SetBinding(NpcOutfitPackCard.EntryProperty,new Binding());card.SetBinding(NpcOutfitPackCard.OwnerProperty,new Binding{RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(NpcOutfitView),1)});gallery.ItemTemplate=new DataTemplate{VisualTree=card};left.Children.Add(gallery);columns.Children.Add(left);
        var middle=new DockPanel();var editorTop=new StackPanel();var editorTitle=new DockPanel();var editorActions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(editorActions,Dock.Right);editorTitle.Children.Add(editorActions);editorTitle.Children.Add(heading);heading.TextWrapping=TextWrapping.NoWrap;heading.TextTrimming=TextTrimming.CharacterEllipsis;AddButton(editorActions,"Apply",Save);AddButton(editorActions,"Revert",async()=>{if(IsBusy||selected==null)return;if(newPack){setting=true;original=null;selected=null;newPack=false;dirty=false;draft.Clear();grades.Clear();fields.Children.Clear();packName.Text="";heading.Text="";previewNpc=null;spawnInfo.ItemsSource=null;assembled.Clear();setting=false;}else await Open(selected);RefreshCards();});editorTop.Children.Add(editorTitle);editorTop.Children.Add(packName);DockPanel.SetDock(editorTop,Dock.Top);middle.Children.Add(editorTop);var editorBody=new Grid();editorBody.RowDefinitions.Add(new(){Height=new GridLength(3,GridUnitType.Star),MinHeight=100});editorBody.RowDefinitions.Add(new(){Height=new GridLength(5)});editorBody.RowDefinitions.Add(new(){Height=new GridLength(2,GridUnitType.Star),MinHeight=140});
        editorBody.Children.Add(new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var relatedSplitter=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetRow(relatedSplitter,1);editorBody.Children.Add(relatedSplitter);Grid.SetRow(relatedPacks,2);editorBody.Children.Add(relatedPacks);middle.Children.Add(editorBody);Grid.SetColumn(middle,2);columns.Children.Add(middle);
        var right=new Grid();right.RowDefinitions.Add(new(){Height=new GridLength(3,GridUnitType.Star)});right.RowDefinitions.Add(new(){Height=new GridLength(5)});right.RowDefinitions.Add(new(){Height=new GridLength(2,GridUnitType.Star)});
        var preview=new DockPanel();var previewBar=new StackPanel();previewBar.Children.Add(previewCaption);var actions=new WrapPanel();AddButton(actions,"Show outfit",ShowOutfit);AddButton(actions,"Clear view",async()=>{assembled.Clear();previewSourcePackId=null;previewCaption.Text="Blender outfit view";PreviewSelectionChanged?.Invoke();await Render();});previewBar.Children.Add(actions);DockPanel.SetDock(previewBar,Dock.Top);preview.Children.Add(previewBar);preview.Children.Add(viewport);right.Children.Add(preview);
        var info=new DockPanel();var infoBar=new WrapPanel();infoBar.Children.Add(new TextBlock{Text="NPCs and spawn zones",FontWeight=FontWeights.SemiBold,Margin=new Thickness(5)});AddButton(infoBar,"Refresh",async()=>{await ReadSpawns();await Search();await LoadUsage();});DockPanel.SetDock(infoBar,Dock.Top);info.Children.Add(infoBar);
        spawnInfo.AutoGenerateColumns=false;foreach(var property in new[]{"Npc","Name","Race","Gender","Zones","Count"})spawnInfo.Columns.Add(new DataGridTextColumn{Header=property,Binding=new Binding(property),Width=property is "Name" or "Zones"?new DataGridLength(1,DataGridLengthUnitType.Star):DataGridLength.Auto});info.Children.Add(spawnInfo);Grid.SetRow(info,2);right.Children.Add(info);var horizontal=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetRow(horizontal,1);right.Children.Add(horizontal);Grid.SetColumn(right,4);columns.Children.Add(right);
        foreach(var column in new[]{1,3}){var splitter=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetColumn(splitter,column);columns.Children.Add(splitter);}root.Children.Add(columns);Content=root;
        viewport.Attach(native.Frames);
        findButton.Click+=async(_,_)=>{if(await LeaveDraft())await Search();};search.KeyDown+=async(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter&&await LeaveDraft())await Search();};
        gallery.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(async(_,e)=>{if(e.OriginalSource is ScrollViewer viewer){GalleryHorizontalOffset=viewer.HorizontalOffset;GalleryViewportWidth=viewer.ViewportWidth;GalleryViewportChanged?.Invoke();galleryHeadings.RenderTransform=new TranslateTransform(-viewer.HorizontalOffset,0);if(viewer.VerticalOffset+viewer.ViewportHeight>=viewer.ExtentHeight-150)await More();}}));
        gallery.SelectionChanged+=async(_,_)=>{if(setting)return;var next=gallery.SelectedItem as OutfitPackSummary;if(next==null||next.Id==selected?.Id)return;if(IsBusy){Reselect();return;}if(!await LeaveDraft()){Reselect();return;}await Open(next);};
        packName.TextChanged+=(_,_)=>{if(!setting)dirty=true;};
        Loaded+=async(_,_)=>{if(owner==null){owner=Window.GetWindow(this);if(owner!=null)owner.Closed+=OnClosed;}if(!loaded){loaded=true;await Initialize();initialized=true;await RestorePending();}};
        zoneFilter.SelectionChanged+=async(_,_)=>{if(!filtering&&await LeaveDraft()){BuildRaceChoices();await Search();}};
        raceFilter.SelectionChanged+=async(_,_)=>{if(!filtering&&await LeaveDraft())await Search();};
        compact.Checked+=(_,_)=>UpdateGalleryLayout();compact.Unchecked+=(_,_)=>UpdateGalleryLayout();
        status.Text="Choose a pack. Race buttons change its thumbnail rows. Click a 3D piece to add it to Blender.";
    }
    private static void AddButton(Panel panel,string text,Func<Task> action){var button=new Button{Content=text,Margin=new Thickness(3),Padding=new Thickness(7,4,7,4)};button.Click+=async(_,_)=>{try{await action();}catch(Exception ex){MessageBox.Show(ex.Message,text);}};panel.Children.Add(button);}
    private void Reselect(){setting=true;gallery.SelectedItem=packs.FirstOrDefault(p=>p.Id==selected?.Id);setting=false;}
    private async Task Initialize()
    {
        searching=true;try
        {
            status.Text="Reading pack usage and zone/cinema spawns...";
            var readCatalogue=Task.Run(service.Catalogue);spawnRead=Task.Run(spawners.Read);await Task.WhenAll(readCatalogue,spawnRead);
            catalogue=await readCatalogue;locations=await spawnRead;IndexZones();BuildFilters();
        }catch(Exception ex){status.Text=ex.Message;}finally{searching=false;}
        await Search();
    }
    private async Task ReadSpawns()
    {
        if(IsBusy)return;searching=true;try{spawnRead=Task.Run(spawners.Read);locations=await spawnRead;IndexZones();BuildFilters();}finally{searching=false;}
    }
    private void IndexZones(){npcZones.Clear();foreach(var group in locations.GroupBy(l=>l.NpcId))npcZones[group.Key]=group.Select(l=>NpcSpawnersService.ZoneGroupName(l.Zone)).ToHashSet();}
    private void BuildFilters()
    {
        var prior=(zoneFilter.SelectedItem as ZoneChoice)?.Key??"";filtering=true;
        var choices=new List<ZoneChoice>{new("","All zones")};foreach(var zone in locations.Select(l=>NpcSpawnersService.ZoneGroupName(l.Zone)).Distinct().Order())
        {var count=catalogue.Count(p=>p.Users.Any(n=>npcZones.TryGetValue(n.Id,out var zones)&&zones.Contains(zone)));choices.Add(new(zone,$"{zone} ({count:N0} packs)"));}
        zoneFilter.ItemsSource=choices;zoneFilter.SelectedItem=choices.FirstOrDefault(c=>c.Key==prior)??choices[0];BuildRaceChoices();filtering=false;
    }
    private void BuildRaceChoices()
    {
        var prior=(raceFilter.SelectedItem as RaceChoice)?.Code??"All races";var zone=(zoneFilter.SelectedItem as ZoneChoice)?.Key??"";
        var choices=new List<RaceChoice>{new("All races","All races")};
        foreach(var code in NpcOutfitService.RaceCodes)
        {var count=catalogue.Count(p=>p.Users.Any(n=>n.RaceCode==code&&(zone.Length==0||npcZones.TryGetValue(n.Id,out var zones)&&zones.Contains(zone))));choices.Add(new(code,$"{NpcOutfitService.RaceNames[code]} ({count:N0})"));}
        var wasFiltering=filtering;filtering=true;raceFilter.ItemsSource=choices;raceFilter.SelectedValue=prior;filtering=wasFiltering;
    }
    private Task Search()
    {
        if(searching||loading)return Task.CompletedTask;query=search.Text.Trim();var zone=(zoneFilter.SelectedItem as ZoneChoice)?.Key??"";var race=(raceFilter.SelectedItem as RaceChoice)?.Code??"All races";
        matches=NpcOutfitService.Filter(catalogue,query,zone,race,npcZones);
        setting=true;packs.Clear();setting=false;hasMore=true;packCache.Clear();
        resultCount.Text=$"{matches.Count:N0} matching packs"+(zone.Length>0?$" in {zone}":"");UpdateGalleryLayout();return More();
    }
    private Task More()
    {
        if(!hasMore||closed)return Task.CompletedTask;var rows=matches.Skip(packs.Count).Take(500).ToList();foreach(var row in rows)packs.Add(row);hasMore=rows.Count==500&&packs.Count<matches.Count;return Task.CompletedTask;
    }
    private void UpdateGalleryLayout()
    {
        galleryHeadings.Children.Clear();galleryHeadings.Visibility=Compact?Visibility.Collapsed:Visibility.Visible;
        galleryHeadings.Children.Add(new TextBlock{Width=34});foreach(var slot in GallerySlots)galleryHeadings.Children.Add(new TextBlock{Text=SlotName(slot),Width=90,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,3,0,3)});
        GalleryChanged?.Invoke();
    }
    private Task<EntityDetail> Pack(long id){if(!packCache.TryGetValue(id,out var task))packCache[id]=task=Task.Run(()=>service.Load(id));return task;}
    private Task<OutfitItem> Item(long id){if(!itemCache.TryGetValue(id,out var task))itemCache[id]=task=Task.Run(()=>service.Item(id));return task;}
    public async Task<List<(string Gender,OutfitPiece[] Pieces)>> CardPieces(OutfitPackSummary pack,string race)
    {
        await cardWork.WaitAsync();try
        {
            var detail=await Pack(pack.Id);var record=selected?.Id==pack.Id&&original!=null?DraftRecord():detail.Records.Single(r=>r.Table==service.Table);
            var slots=GallerySlots;var ids=slots.Select(slot=>EntityValue.Number(record,slot)).ToArray();var items=await Task.WhenAll(ids.Select(Item));
            return pack.Users.Where(n=>n.RaceCode==race).DistinctBy(n=>n.Gender).OrderBy(n=>n.Gender=="m"?0:1).Select(n=>(n.Gender,slots.Select((slot,i)=>new OutfitPiece(slot,ids[i],items[i].Name,items[i].Icon,Resolve(items[i],n))).ToArray())).ToList();
        }finally{cardWork.Release();}
    }
    private static string Resolve(OutfitItem item,OutfitNpc npc)=>item.Assets.FirstOrDefault(a=>a.Model==npc.Model)?.Path??item.Assets.FirstOrDefault(a=>a.Context==npc.Context&&a.Context.Length>0)?.Path??item.Assets.FirstOrDefault(a=>a.Model==0&&a.Context.Length==0)?.Path??"";
    public Task<System.Windows.Media.Imaging.BitmapSource?> Thumbnail(string context,OutfitPiece piece)=>thumbnails.FindAsync(context,piece);
    public async Task AddPiece(OutfitPackSummary pack,string race,string gender,OutfitPiece piece)
    {
        if(IsBusy)return;if(selected?.Id!=pack.Id){if(!await LeaveDraft())return;await Open(pack);}
        var editedPack=selected;if(editedPack==null||editedPack.Id!=pack.Id)return;
        if(piece.Path.Length==0){status.Text="No asset is available for this NPC context.";return;}
        var npc=editedPack.Users.FirstOrDefault(n=>n.Context==race+"_"+gender);if(npc==null)return;
        if(previewContext!=npc.Context||previewSourcePackId!=editedPack.Id){assembled.Clear();previewContext=npc.Context;previewNpc=npc;}
        previewSourcePackId=editedPack.Id;previewCaption.Text=$"Blender outfit view - {editedPack.Label} | {npc.Context}";
        if(assembled.TryGetValue(piece.PreviewKey,out var existing)&&existing.Path==piece.Path)assembled.Remove(piece.PreviewKey);
        else assembled[piece.PreviewKey]=new(piece.Path,piece.PreviewKey);
        PreviewSelectionChanged?.Invoke();await Render();
    }
    public async Task ShowPack(OutfitPackSummary pack,string race,string gender)
    {
        if(IsBusy)return;if(selected?.Id!=pack.Id){if(!await LeaveDraft())return;await Open(pack);}
        if(selected?.Id!=pack.Id)return;
        var npc=selected?.Users.FirstOrDefault(n=>n.RaceCode==race&&n.Gender==gender);if(npc==null){status.Text="No NPC uses this race/gender with this pack.";return;}
        previewNpc=npc;
        await ShowOutfit();
    }
    private void RefreshRelated()
    {
        relatedPacks.SetContext(catalogue,selected?.Id,draft,selected?.Users??[],selected==null?"":CardRace(selected));
    }
    private async Task PreviewRelated(OutfitPackSummary pack,OutfitNpc npc)
    {
        if(IsBusy||closed)return;loading=true;
        try
        {
            // Read a separate snapshot. Never open/select this pack in the editor or change its draft.
            var detail=await Task.Run(()=>service.Load(pack.Id));var record=detail.Records.Single(r=>r.Table==service.Table);
            var pieces=await Task.Run(()=>service.Pieces(record,npc));if(closed)return;
            assembled.Clear();foreach(var piece in pieces.Where(p=>p.Path.Length>0))assembled[piece.PreviewKey]=new(piece.Path,piece.PreviewKey);
            previewSourcePackId=pack.Id;previewContext=npc.Context;previewCaption.Text=$"Related preview - {pack.Label} | {npc.Context}";PreviewSelectionChanged?.Invoke();await Render();
        }catch(Exception ex){status.Text=ex.Message;throw;}finally{loading=false;}
    }
    private async Task Open(OutfitPackSummary pack,EntityDetail? unsaved=null)
    {
        loading=true;try
        {
            var detail=unsaved??await Task.Run(()=>service.Load(pack.Id));var users=unsaved==null?await Task.Run(()=>service.Users(pack.Id)):[];newPack=unsaved!=null;if(closed)return;
            selected=pack with{Users=users};original=detail;draft.Clear();grades.Clear();var record=detail.Records.Single(r=>r.Table==service.Table);
            foreach(var col in record.Columns.Where(c=>c.Name.EndsWith("_id"))){if(col.Name.Contains("grade"))grades[col.Name]=EntityValue.Number(record,col.Name).ToString();else draft[col.Name]=EntityValue.Number(record,col.Name);}
            setting=true;packName.Text=EntityValue.Format(record.Values["name"]);heading.Text=pack.Label;previewNpc=users.FirstOrDefault();setting=false;
            assembled.Clear();previewSourcePackId=null;previewContext=previewNpc?.Context??"";PreviewSelectionChanged?.Invoke();await BuildFields();dirty=newPack;PreviewSelectionChanged?.Invoke();
            _=LoadUsage();status.Text=users.Count==0?"This pack is unused. All race buttons are disabled; pack fields remain editable.":"Change items with Choose. Only pack fields are saved.";
        }catch(Exception ex){status.Text=ex.Message;}finally{setting=false;loading=false;}
    }
    private async Task BuildFields()
    {
        if(selected==null)return;var packId=selected.Id;var slots=draft.OrderBy(p=>p.Key is "belt_id" or "bracelet_id" or "necklace_id"?1:0).ToArray();var items=await Task.WhenAll(slots.Select(p=>Item(p.Value)));if(selected?.Id!=packId)return;
        fields.Children.Clear();
        for(var i=0;i<slots.Length;i++)
        {
            var slot=slots[i].Key;var item=items[i];var row=new Grid{Margin=new Thickness(4,4,4,4),MinHeight=44};
            foreach(var width in new[]{new GridLength(52),new GridLength(38),new GridLength(1,GridUnitType.Star),GridLength.Auto,new GridLength(30)})row.ColumnDefinitions.Add(new ColumnDefinition{Width=width});
            row.RowDefinitions.Add(new(){Height=new GridLength(24)});row.RowDefinitions.Add(new(){Height=new GridLength(19)});
            row.Children.Add(new TextBlock{Text=SlotName(slot),FontWeight=FontWeights.SemiBold,FontSize=11,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=SlotName(slot)});
            var iconData=item.Id==0?null:icons.Load(item.Icon);var image=new Image{Width=32,Height=32,Margin=new Thickness(2),Source=iconData==null?null:DdsBitmap.Create(iconData)};Grid.SetColumn(image,1);Grid.SetRowSpan(image,2);row.Children.Add(image);
            var name=new TextBlock{Text=item.Name,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,ToolTip=$"{item.Id}: {item.Name}"};Grid.SetColumn(name,2);row.Children.Add(name);
            var description=item.Describe(selected.Users);var asset=new TextBlock{Text=description.Text,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,ToolTip=description.Conflict?description.Text+"\nThis item ID has different asset names across race/gender variants.":description.Text};asset.SetResourceReference(TextBlock.ForegroundProperty,description.Conflict?"Theme.OutfitConflict":"Theme.TextDim");Grid.SetColumn(asset,2);Grid.SetRow(asset,1);Grid.SetColumnSpan(asset,3);row.Children.Add(asset);
            var gradeName=slot[..^3]+"_grade_id";
            if(grades.TryGetValue(gradeName,out var value))
            {
                var current=int.TryParse(value,out var parsed)?parsed:0;var box=new ComboBox{Width=46,Height=24,Margin=new Thickness(2,0,2,0),Padding=new Thickness(1),ToolTip="Pack equipment grade"};
                for(var grade=0;grade<=Math.Max(12,current);grade++){var label=new TextBlock{Text=grade.ToString()};label.SetResourceReference(TextBlock.ForegroundProperty,GradeKey(grade));box.Items.Add(new ComboBoxItem{Content=label,Tag=grade});}
                box.SelectedIndex=current;box.SetResourceReference(Control.BorderBrushProperty,GradeKey(current));
                box.SelectionChanged+=(_,_)=>{if(box.SelectedItem is ComboBoxItem choice&&choice.Tag is int grade){grades[gradeName]=grade.ToString();dirty=true;box.SetResourceReference(Control.BorderBrushProperty,GradeKey(grade));}};
                Grid.SetColumn(box,3);row.Children.Add(box);
            }
            var edit=new Button{Content=OutfitIcons.Pencil(),Width=26,Height=24,Padding=new Thickness(3),ToolTip="Choose or remove equipment item"};Grid.SetColumn(edit,4);row.Children.Add(edit);
            edit.Click+=async(_,_)=>{if(IsBusy)return;var id=ItemPickerWindow.Pick(Window.GetWindow(this),database,icons,allowRemove:true);if(id==null)return;draft[slot]=id.Value;dirty=true;assembled.Clear();PreviewSelectionChanged?.Invoke();await BuildFields();RefreshCards();};
            var border=new Border{Child=row,BorderThickness=new Thickness(0,0,0,1)};border.SetResourceReference(Border.BorderBrushProperty,"Theme.BorderSubtle");fields.Children.Add(border);
        }
        RefreshRelated();
    }
    private static string GradeKey(int grade)=>grade is >=0 and <=5?$"Theme.OutfitGrade.{grade}":"Theme.Text";
    public static string SlotName(string slot)=>slot switch{"headgear_id"=>"Head","shirt_id"=>"Chest","glove_id"=>"Gloves","pants_id"=>"Legs","shoes_id"=>"Feet","back_id"=>"Cape","cosplay_id"=>"Cosplay","undershirt_id"=>"Undershirt","underpants_id"=>"Underpants","backpack_id"=>"Backpack","stabilizer_id"=>"Stabilizer",_=>slot.Replace("_id","")};
    private EntityRecord DraftRecord()
    {var record=original!.Records.Single(r=>r.Table==service.Table);var values=new Dictionary<string,object?>(record.Values);foreach(var pair in draft)values[pair.Key]=pair.Value;return record with{Values=values};}
    private async Task Save()
    {
        if(original==null||IsBusy)return;loading=true;try
        {
            var record=original.Records.Single(r=>r.Table==service.Table);var values=new Dictionary<string,long>(draft);
            foreach(var pair in grades){if(!long.TryParse(pair.Value,out var grade)||grade<0)throw new ArgumentException("Grade must be a non-negative whole number: "+pair.Key);values[pair.Key]=grade;}
            values=values.Where(p=>p.Value!=EntityValue.Number(record,p.Key)).ToDictionary();var name=packName.Text;var inserting=newPack;var saved=await Task.Run(()=>inserting?service.InsertPack(original,name,values):service.SavePack(original,name,values));original=saved;dirty=false;newPack=false;
            var savedItems=new Dictionary<string,long>(draft);if(inserting){var added=new OutfitPackSummary(saved.Id,name,selected?.Users??[],savedItems);catalogue.Add(added);catalogue=catalogue.OrderBy(p=>p.Id).ToList();matches.Add(added);packs.Add(added);resultCount.Text=$"{matches.Count:N0} matching packs";}var matchIndex=matches.FindIndex(p=>p.Id==saved.Id);if(matchIndex>=0)matches[matchIndex]=matches[matchIndex] with{Name=name,Items=savedItems};var catIndex=catalogue.FindIndex(p=>p.Id==saved.Id);if(catIndex>=0)catalogue[catIndex]=catalogue[catIndex] with{Name=name,Items=savedItems};if(selected!=null)selected=selected with{Name=name,Items=savedItems};
            packCache.Remove(saved.Id);var index=packs.ToList().FindIndex(p=>p.Id==saved.Id);if(index>=0){setting=true;packs[index]=packs[index] with{Name=name,Items=savedItems};setting=false;}heading.Text=$"#{saved.Id} - {name}";status.Text="Pack applied. Item tables were not changed.";UpdateGalleryLayout();RefreshCards();
        }catch(Exception ex){status.Text=ex.Message;throw;}finally{loading=false;}
    }
    private async Task<bool> LeaveDraft()
    {
        if(IsBusy)return false;if(!dirty)return true;
        var discard=MessageBox.Show("Discard unapplied changes to this pack? Use Apply to save them first.","NPC outfit",MessageBoxButton.YesNo)==MessageBoxResult.Yes;
        if(!discard)return false;
        if(newPack){setting=true;original=null;selected=null;newPack=false;dirty=false;draft.Clear();grades.Clear();fields.Children.Clear();packName.Text="";heading.Text="";previewNpc=null;spawnInfo.ItemsSource=null;assembled.Clear();setting=false;}
        else if(selected!=null)await Open(selected);
        RefreshCards();return true;
    }
    private async Task LoadUsage()
    {
        var pack=selected;var version=++usageVersion;if(pack==null)return;
        try{spawnRead??=Task.Run(spawners.Read);var locations=await spawnRead;if(closed||version!=usageVersion)return;
            spawnInfo.ItemsSource=NpcSpawnersService.Summarize(pack.Users,locations);
            if(spawners.Warnings.Count>0)status.Text=string.Join("; ",spawners.Warnings);
        }catch(Exception ex){status.Text=ex.Message;spawnRead=null;}
    }
    private async Task ShowOutfit()
    {
        if(original==null||previewNpc is not OutfitNpc npc||IsBusy)return;var record=DraftRecord();var pieces=await Task.Run(()=>service.Pieces(record,npc));assembled.Clear();foreach(var piece in pieces.Where(p=>p.Path.Length>0))assembled[piece.PreviewKey]=new(piece.Path,piece.PreviewKey);previewContext=npc.Context;previewSourcePackId=selected?.Id;previewCaption.Text=$"Blender outfit view - {selected?.Label} | {npc.Context}";PreviewSelectionChanged?.Invoke();await Render();
    }
    private async Task Render()
    {
        if(rendering||closed)return;var executable=BlenderExecutablePicker.SelectExecutable();if(executable==null)return;rendering=true;
        try{viewport.PrepareFrame();status.Text="Updating Blender view...";string[] warnings=[];await native.UpdateAsync(executable,BootPaths.GameAssetsDir,assembled.Values.ToArray(),true,w=>warnings=w,snapshot:false);status.Text=warnings.Length==0?"Outfit ready. Drag to rotate, wheel to zoom.":string.Join("; ",warnings);}catch(Exception ex){status.Text=ex.Message;}finally{viewport.FinishFrame();rendering=false;}
    }
    private async Task Generate()
    {
        if(IsBusy||original==null||selected==null)return;var executable=BlenderExecutablePicker.SelectExecutable();if(executable==null)return;
        thumbnailJob=new();try{var record=DraftRecord();var models=selected.Users.DistinctBy(n=>n.Context).ToList();var pieces=await Task.Run(()=>models.SelectMany(n=>service.Pieces(record,n).Select(p=>(n.Context,p))).ToArray());
            await thumbnails.GenerateAsync(executable,BootPaths.GameAssetsDir,pieces,thumbnailJob,new Progress<BlenderProgress>(p=>status.Text=$"Thumbnails: {p.Processed}/{p.Total}, {p.Failed} failed."));RefreshCards();status.Text="Pack thumbnails updated.";
        }finally{thumbnailJob=null;}
    }
    private void RefreshCards(){UpdateGalleryLayout();PreviewSelectionChanged?.Invoke();RefreshRelated();}
    private void OnClosed(object? sender,EventArgs e){closed=true;thumbnailJob?.Cancel();native.Stop();viewport.Dispose();native.Dispose();if(owner!=null)owner.Closed-=OnClosed;}
    public bool CanClose()
    {if(IsBusy)return false;if(!dirty)return true;var answer=MessageBox.Show("Discard unsaved equipment pack changes?","NPC outfit",MessageBoxButton.YesNo);return answer==MessageBoxResult.Yes;}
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
    private sealed record RaceChoice(string Code,string Label);
    private sealed record ZoneChoice(string Key,string Label);
}
