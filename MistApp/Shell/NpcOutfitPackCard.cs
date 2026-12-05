// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using System.Windows.Controls;
using MistModules.Npcs.Services;
namespace MistApp.Shell;

/// <summary>Reserves the complete row template before any asset or image work starts.</summary>
public sealed class NpcOutfitPackCard : UserControl
{
    public static readonly DependencyProperty OwnerProperty=DependencyProperty.Register(nameof(Owner),typeof(NpcOutfitView),typeof(NpcOutfitPackCard),new PropertyMetadata(null,Changed));
    public static readonly DependencyProperty EntryProperty=DependencyProperty.Register(nameof(Entry),typeof(OutfitPackSummary),typeof(NpcOutfitPackCard),new PropertyMetadata(null,Changed));
    public NpcOutfitView? Owner{get=>(NpcOutfitView?)GetValue(OwnerProperty);set=>SetValue(OwnerProperty,value);}
    public OutfitPackSummary? Entry{get=>(OutfitPackSummary?)GetValue(EntryProperty);set=>SetValue(EntryProperty,value);}
    private readonly StackPanel body=new();
    private readonly List<Cell> cells=[];
    private FrameworkElement? pinnedTitle;
    private NpcOutfitView? subscribed;
    private int version;
    public NpcOutfitPackCard()
    {
        Content=body;HorizontalContentAlignment=HorizontalAlignment.Stretch;
        Loaded+=(_,_)=>{Subscribe();Build();};Unloaded+=(_,_)=>{version++;Unsubscribe();};
    }
    private void Subscribe(){if(subscribed==Owner)return;Unsubscribe();subscribed=Owner;if(subscribed!=null){subscribed.GalleryChanged+=Build;subscribed.PreviewSelectionChanged+=Selection;subscribed.GalleryViewportChanged+=PositionTitle;}}
    private void Unsubscribe(){if(subscribed!=null){subscribed.GalleryChanged-=Build;subscribed.PreviewSelectionChanged-=Selection;subscribed.GalleryViewportChanged-=PositionTitle;}subscribed=null;}
    private static void Changed(DependencyObject d,DependencyPropertyChangedEventArgs e){var card=(NpcOutfitPackCard)d;if(card.IsLoaded){card.Subscribe();card.Build();}}
    private void Build()
    {
        var request=++version;body.Children.Clear();cells.Clear();pinnedTitle=null;if(Owner==null||Entry==null)return;
        var owner=Owner;var pack=Entry;var race=owner.CardRace(pack);var slots=owner.GallerySlots;MinWidth=owner.Compact?540:Math.Max(540,28+slots.Length*90);
        var titleBar=new DockPanel{Height=30,HorizontalAlignment=HorizontalAlignment.Left,ClipToBounds=true};pinnedTitle=titleBar;
        var cameras=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(cameras,Dock.Right);titleBar.Children.Add(cameras);
        foreach(var gender in new[]{"m","f"})
        {
            var available=pack.Users.Any(n=>n.RaceCode==race&&n.Gender==gender);
            var colour="Theme.OutfitGender."+gender;
            var previewHint=UiText.Get((gender=="m",available) switch
            {
                (true,true) => "Npcs.OutfitPreviewMaleOutfitTooltip",
                (false,true) => "Npcs.OutfitPreviewFemaleOutfitTooltip",
                (true,false) => "Npcs.OutfitNoMaleNpcForRaceTooltip",
                _ => "Npcs.OutfitNoFemaleNpcForRaceTooltip"
            });
            var camera=new Button{Content=OutfitIcons.Camera(colour),Width=26,Height=24,Padding=new Thickness(4),Margin=new Thickness(2),ToolTip=previewHint,IsEnabled=available,Opacity=available?1:.35};
            camera.SetResourceReference(Control.BorderBrushProperty,colour);cameras.Children.Add(camera);
            camera.Click+=async(_,_)=>await owner.ShowPack(pack,race,gender);
        }
        var buttons=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(buttons,Dock.Right);titleBar.Children.Add(buttons);
        foreach(var code in NpcOutfitService.RaceCodes)
        {
            var used=pack.Races.Contains(code);var button=new Button{Content=code,IsEnabled=used,Height=22,MinWidth=24,Margin=new Thickness(1),Padding=new Thickness(2,0,2,0),Opacity=used?1:.35,ToolTip=!used?UiText.Format("Npcs.OutfitRaceDoesNotUsePackTooltip", NpcOutfitService.RaceDisplayName(code)):UiText.Format("Npcs.OutfitSelectRaceTooltip", NpcOutfitService.RaceDisplayName(code))};
            button.SetResourceReference(Control.ForegroundProperty,used?"Theme.OutfitRace."+code:"Theme.TextDim");button.SetResourceReference(Control.BorderBrushProperty,used?"Theme.OutfitRace."+code:"Theme.Border");button.SetResourceReference(Control.BackgroundProperty,code==race?"Theme.SelectionBackground":"Theme.ControlBackground");button.Click+=(_,_)=>{owner.SetCardRace(pack,code);Build();};buttons.Children.Add(button);
        }
        titleBar.Children.Add(new TextBlock{Text=pack.Label,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=pack.Label,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,4,0)});body.Children.Add(titleBar);PositionTitle();
        if(owner.Compact)return;
        var genders=pack.Users.Where(n=>n.RaceCode==race).DistinctBy(n=>n.Gender).OrderBy(n=>n.Gender=="m"?0:1).Select(n=>n.Gender).ToArray();
        if(genders.Length==0){body.Children.Add(new TextBlock{Text=pack.Users.Count==0?UiText.Get("Npcs.OutfitUnusedPackCardLabel"):UiText.Get("Npcs.OutfitUnknownModelRaceAndGender"),Height=26,Margin=new Thickness(6,0,6,0)});return;}
        // All rows and cells exist at their final size now. Async work only replaces the image surface.
        foreach(var gender in genders)
        {
            var row=new StackPanel{Orientation=Orientation.Horizontal,Height=106};row.Children.Add(new TextBlock{Text=gender.ToUpperInvariant(),Width=28,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center});body.Children.Add(row);
            foreach(var slot in slots)
            {
                var surface=new Grid{Width=82,Height=98};var placeholder=new TextBlock{Text=owner.CardItem(pack,slot)==0?UiText.Get("Npcs.OutfitEmptySlotLabel"):UiText.Get("Npcs.OutfitLoadingSlotThumbnail"),TextWrapping=TextWrapping.Wrap,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center};surface.Children.Add(placeholder);
                var button=new Button{Content=surface,Width=86,Height=102,Margin=new Thickness(2),Padding=new Thickness(1),IsEnabled=false};row.Children.Add(button);
                if(NpcOutfitView.OptionalSlot(slot)&&owner.CardItem(pack,slot)==0)button.Visibility=Visibility.Hidden;
                var cell=new Cell(slot,gender,button,surface,placeholder);cells.Add(cell);
                button.Click+=async(_,_)=>{if(cell.Piece!=null)await owner.AddPiece(pack,race,gender,cell.Piece);};
            }
        }
        _=Populate(owner,pack,race,request);
    }
    private void PositionTitle()
    {
        if(pinnedTitle==null||Owner==null)return;
        pinnedTitle.Width=Math.Max(0,Owner.GalleryViewportWidth-12);
        pinnedTitle.RenderTransform=new System.Windows.Media.TranslateTransform(Owner.GalleryHorizontalOffset,0);
    }
    private async Task Populate(NpcOutfitView owner,OutfitPackSummary pack,string race,int request)
    {
        try
        {
            var rows=await owner.CardPieces(pack,race);if(request!=version||!IsLoaded)return;
            var work=new List<Task>();foreach(var (gender,pieces) in rows)foreach(var piece in pieces)
            {
                var cell=cells.FirstOrDefault(c=>c.Gender==gender&&c.Slot==piece.Slot);if(cell==null)continue;cell.Piece=piece;cell.Button.IsEnabled=piece.Path.Length>0;
                cell.Placeholder.Text=piece.Item==0?UiText.Get("Npcs.OutfitEmptySlotLabel"):UiText.Get("Npcs.OutfitMissingSlotThumbnail");cell.Button.ToolTip=UiText.Format("Npcs.OutfitPreviewPieceToggleTooltip", piece.Item,piece.Name);
                if(NpcOutfitView.OptionalSlot(piece.Slot))cell.Button.Visibility=piece.Item==0?Visibility.Hidden:Visibility.Visible;
                if(piece.Path.Length>0)work.Add(LoadImage(cell,race+"_"+gender,request,owner));
            }
            Selection();await Task.WhenAll(work);
        }catch(Exception ex){if(request==version)foreach(var cell in cells){cell.Placeholder.Text=UiText.Get("Npcs.OutfitUnavailableSlotThumbnail");cell.Button.ToolTip=ex.Message;}}
    }
    private async Task LoadImage(Cell cell,string context,int request,NpcOutfitView owner)
    {
        var image=await owner.Thumbnail(context,cell.Piece!);if(request!=version||!IsLoaded||image==null)return;
        cell.Surface.Children.Clear();cell.Surface.Children.Add(new Image{Source=image,Stretch=System.Windows.Media.Stretch.Uniform});
    }
    private void Selection()
    {
        if(Owner==null||Entry==null)return;var race=Owner.CardRace(Entry);
        foreach(var cell in cells)
        {var included=cell.Piece!=null&&Owner.PieceSelected(Entry.Id,race+"_"+cell.Gender,cell.Piece.PreviewKey,cell.Piece.Path);cell.Button.SetResourceReference(Control.BorderBrushProperty,included?"Theme.PreviewIncluded":"Theme.Border");cell.Button.SetResourceReference(Control.BackgroundProperty,included?"Theme.SelectionBackground":"Theme.ControlBackground");}
    }
    private sealed class Cell(string slot,string gender,Button button,Grid surface,TextBlock placeholder)
    {public string Slot{get;}=slot;public string Gender{get;}=gender;public Button Button{get;}=button;public Grid Surface{get;}=surface;public TextBlock Placeholder{get;}=placeholder;public OutfitPiece? Piece{get;set;}}
}
