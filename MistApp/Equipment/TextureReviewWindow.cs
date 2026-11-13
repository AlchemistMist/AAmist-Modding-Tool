// Author: AAmistAI
using System.IO;
using System.ComponentModel;
using System.Windows.Data;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistCore.Review;
using MistUi.Blender;
using MistUi.MapViewport;
namespace MistApp.Equipment;
public sealed class TextureReviewWindow:Window
{
 // Result identity must not change when review colours or labels change.
 // WPF Selector keeps items in hash-based selection storage.
 private sealed class TextureRow(string family,string slot,string map,string path,bool missing,string[] assets,string shader,bool cut):INotifyPropertyChanged
 {
  public string Family{get;}=family;public string Slot{get;}=slot;public string Map{get;}=map;public string Path{get;}=path;
  public bool Missing{get;}=missing;public string[] Assets{get;set;}=assets;public string Shader{get;}=shader;public bool Cut{get;}=cut;
  public ReviewSubject Review{get;}=ReviewSubject.Create("equipment-textures",path,family,slot,map);
  private bool hasIssue,pending;
  public bool HasIssue{get=>hasIssue;set{if(hasIssue==value)return;hasIssue=value;PropertyChanged?.Invoke(this,new(nameof(HasIssue)));}}
  public bool Pending{get=>pending;set{if(pending==value)return;pending=value;PropertyChanged?.Invoke(this,new(nameof(Label)));}}
  public string Label=>$"{(pending?"[Update] ":"")}{Family} | {Slot} | {Map} | {System.IO.Path.GetFileName(Path)}";
  public event PropertyChangedEventHandler? PropertyChanged;
  public override string ToString()=>Label;
 }
 private sealed record UvSource(string Asset,string Model)
 {
  public string Label=>System.IO.Path.GetFileName(Model.Replace('\\','/'));
  public string Description=>$"{Model}\nSource: {Asset}";
  public override string ToString()=>Label;
 }
 private readonly ListBox source=new(){MaxHeight=122,Padding=new Thickness(0)};
 private readonly Border sourcePanel=new(){Width=320,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(8),Padding=new Thickness(6),BorderThickness=new Thickness(1),Visibility=Visibility.Collapsed};
 private readonly TextBlock sourceHeading=new(),sourceEmpty=new(){Text="No local CHR/CGF sources found for this texture.",TextWrapping=TextWrapping.Wrap};
 private Dictionary<string,string> sourceModels=new(StringComparer.OrdinalIgnoreCase);private int uvGeneration;
 private const string GalleryRoot=@"E:\Mist-texture-remaster\remaster-parts\texture-one-offs\game-staging-review-gallery";
 private readonly TextureReviewCanvas editor=new();
 private readonly StackPanel history=new();private readonly TextBlock reviewState=new(){TextWrapping=TextWrapping.Wrap};
 private readonly Button approve=new(){Content="Approve update"},requestChanges=new(){Content="Request changes"},modelView=new(){Content="Model views"},angleView=new(){Content="45 degree views"};
 private IReadOnlyDictionary<string,GalleryTexture> gallery=new Dictionary<string,GalleryTexture>(StringComparer.OrdinalIgnoreCase);
 private bool scanningGallery;private string? displayedRevision;

 private readonly EquipmentStore equipment;private readonly ReviewStore reviews;private readonly BlenderSessionLease lease;private readonly string? blender;
 private readonly TextBox search=new(){Width=210},comment=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=100};
 private readonly ComboBox family=new(){Width=190},slot=new(){Width=90},map=new(){Width=100};
 private readonly CheckBox excludeSkin=new(){Content="Exclude skin shader",IsChecked=true},excludeCut=new(){Content="Exclude cut shader",IsChecked=true};
 private readonly CheckBox hideDuplicates=new(){Content="Hide duplicate textures",IsChecked=true,ToolTip="Show each texture path once in the filtered results."};
 private readonly CheckBox edit=new(){Content="Edit mode"},uv=new(){Content="UV overlay (CHR)"};
 private readonly Button showSet=new(){Content="Show set"};
 private readonly Grid displayArea=new();private readonly StackPanel setCards=new();private readonly ScrollViewer setScroll=new(){Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
 private bool showingSet;private int setGeneration;private string? comparisonFamily,comparisonMap;
 private readonly ListBox list=new();private readonly Image image=new();private readonly Canvas overlay=new(){IsHitTestVisible=false,ClipToBounds=true};
 private readonly Grid plane=new(){ClipToBounds=true};private readonly WrapPanel issueButtons=new(),counts=new();private readonly StackPanel actions=new();
 private readonly TextBlock status=new(){TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center},detail=new(){TextWrapping=TextWrapping.Wrap};private readonly Button save=new(){Content="Send comment"},addIssue=new(){Content="Add issue"};
 private readonly ProgressBar loadProgress=new(){Width=120,Height=12,IsIndeterminate=true,Visibility=Visibility.Collapsed,Margin=new Thickness(6,0,0,0)};
 private readonly TextBlock loadStatus=new(){MaxWidth=220,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
 private readonly Dictionary<int,string> pendingLoads=new();private int loadSequence;
 private int BeginLoad(string message)
 {
  var id=++loadSequence;pendingLoads.Add(id,message);loadStatus.Text=message;loadStatus.Visibility=loadProgress.Visibility=Visibility.Visible;return id;
 }
 private void EndLoad(int id)
 {
  pendingLoads.Remove(id);
  if(closed)return;
  if(pendingLoads.Count>0)loadStatus.Text=pendingLoads.Last().Value;
  else loadStatus.Visibility=loadProgress.Visibility=Visibility.Collapsed;
 }
 private List<TextureRow> rows=[],matches=[];private int shown,generation;private bool closed,loading,commentLoading,dirty;private TextureRow? current;private readonly Grid windowRoot=new();
 public TextureReviewWindow(EquipmentStore equipment,ReviewStore reviews,BlenderSessionPool pool,string? blender)
 {
  this.equipment=equipment;this.reviews=reviews;this.blender=blender;lease=pool.Acquire();Title="Equipment Manager - Texture review";Width=1450;Height=900;Topmost=false;
  var root=new DockPanel{Margin=new Thickness(8)};var tools=new WrapPanel();DockPanel.SetDock(tools,Dock.Top);
  foreach(var control in new UIElement[]{new TextBlock{Text="Find texture"},search,family,slot,map,excludeSkin,excludeCut,hideDuplicates,uv,edit,showSet}){if(control is FrameworkElement e)e.Margin=new Thickness(3);tools.Children.Add(control);}root.Children.Add(tools);
  var footer=new StackPanel();footer.Children.Add(counts);
  var statusLine=new StatusBar{ItemsPanel=new ItemsPanelTemplate(new FrameworkElementFactory(typeof(DockPanel)))};var busy=new StackPanel{Orientation=Orientation.Horizontal};busy.Children.Add(loadStatus);busy.Children.Add(loadProgress);var busyItem=new StatusBarItem{Content=busy,HorizontalContentAlignment=HorizontalAlignment.Right};DockPanel.SetDock(busyItem,Dock.Right);statusLine.Items.Add(busyItem);statusLine.Items.Add(new StatusBarItem{Content=status,HorizontalContentAlignment=HorizontalAlignment.Stretch});footer.Children.Add(statusLine);DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
  var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(350)});grid.ColumnDefinitions.Add(new());grid.ColumnDefinitions.Add(new(){Width=new GridLength(260)});
  VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(list,true);grid.Children.Add(list);
  displayArea.Children.Add(editor);setScroll.Content=setCards;displayArea.Children.Add(setScroll);Grid.SetColumn(displayArea,1);grid.Children.Add(displayArea);
  showSet.Click+=async(_,_)=>{showingSet=!showingSet;showSet.Content=showingSet?"Show single":"Show set";editor.Visibility=showingSet?Visibility.Collapsed:Visibility.Visible;setScroll.Visibility=showingSet?Visibility.Visible:Visibility.Collapsed;setGeneration++;if(showingSet)await ShowSet();else setCards.Children.Clear();};
  sourcePanel.SetResourceReference(Border.BackgroundProperty,"Theme.PanelBackground");sourcePanel.SetResourceReference(Border.BorderBrushProperty,"Theme.BorderSubtle");
  var sourceBody=new StackPanel();sourceBody.Children.Add(sourceHeading);sourceBody.Children.Add(source);sourceBody.Children.Add(sourceEmpty);sourcePanel.Child=sourceBody;editor.SetSourceSelector(sourcePanel);
  ScrollViewer.SetVerticalScrollBarVisibility(source,ScrollBarVisibility.Auto);ScrollViewer.SetHorizontalScrollBarVisibility(source,ScrollBarVisibility.Disabled);ScrollViewer.SetCanContentScroll(source,true);VirtualizingPanel.SetIsVirtualizing(source,true);VirtualizingPanel.SetVirtualizationMode(source,VirtualizationMode.Recycling);
  var sourceStyle=new Style(typeof(ListBoxItem),TryFindResource(typeof(ListBoxItem)) as Style);sourceStyle.Setters.Add(new Setter(FrameworkElement.HeightProperty,24.0));sourceStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding(nameof(UvSource.Description))));source.ItemContainerStyle=sourceStyle;
  var sourceLabel=new FrameworkElementFactory(typeof(TextBlock));sourceLabel.SetBinding(TextBlock.TextProperty,new Binding(nameof(UvSource.Label)));sourceLabel.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);source.ItemTemplate=new DataTemplate{VisualTree=sourceLabel};
  actions.Margin=new Thickness(8);actions.Children.Add(detail);
  var commentButton=new Button{Content="Comment on this map"};commentButton.Click+=(_,_)=>comment.Focus();actions.Children.Add(reviewState);actions.Children.Add(approve);actions.Children.Add(requestChanges);
  actions.Children.Add(modelView);actions.Children.Add(angleView);
  actions.Children.Add(new TextBlock{Text="Review history",FontWeight=FontWeights.Bold});
  actions.Children.Add(new ScrollViewer{Content=history,MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
  actions.Children.Add(commentButton);actions.Children.Add(comment);actions.Children.Add(save);actions.Children.Add(addIssue);actions.Children.Add(issueButtons);var actionScroll=new ScrollViewer{Content=actions,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetColumn(actionScroll,2);grid.Children.Add(actionScroll);root.Children.Add(grid);windowRoot.Children.Add(root);Content=windowRoot;
  var rowStyle=new Style(typeof(ListBoxItem),TryFindResource(typeof(ListBoxItem)) as Style);var issueTrigger=new DataTrigger{Binding=new Binding(nameof(TextureRow.HasIssue)),Value=true};issueTrigger.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Theme.TextureIssue")));rowStyle.Triggers.Add(issueTrigger);list.ItemContainerStyle=rowStyle;
  var label=new FrameworkElementFactory(typeof(TextBlock));label.SetBinding(TextBlock.TextProperty,new Binding(nameof(TextureRow.Label)));list.ItemTemplate=new DataTemplate{VisualTree=label};
  var refreshGallery=new Button{Content="Update review",Margin=new Thickness(3)};tools.Children.Add(refreshGallery);refreshGallery.Click+=async(_,_)=>await RefreshGallery();
  modelView.Click+=async(_,_)=>await ShowModel(false);angleView.Click+=async(_,_)=>await ShowModel(true);
  approve.Click+=(_,_)=>Guard(()=>Decide(true));requestChanges.Click+=(_,_)=>Guard(()=>Decide(false));
  family.ItemsSource=new[]{"All families"};family.SelectedIndex=0;slot.ItemsSource=new[]{"All slots"};slot.SelectedIndex=0;map.ItemsSource=new[]{"All maps","Diffuse","Specular","Normal"};map.SelectedIndex=0;
  foreach(var toggle in new[]{excludeSkin,excludeCut}){toggle.Checked+=(_,_)=>{Filter();if(uv.IsChecked==true)_=DrawUv();};toggle.Unchecked+=(_,_)=>{Filter();if(uv.IsChecked==true)_=DrawUv();};}
  hideDuplicates.Checked+=(_,_)=>Filter();hideDuplicates.Unchecked+=(_,_)=>Filter();
  search.TextChanged+=(_,_)=>Filter();family.SelectionChanged+=(_,_)=>Filter();slot.SelectionChanged+=(_,_)=>Filter();map.SelectionChanged+=(_,_)=>Filter();
  list.SelectionChanged+=async(_,_)=>{if(list.SelectedItem is TextureRow row)await Select(row);};list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{var sc=e.OriginalSource as ScrollViewer;if(sc!=null&&sc.VerticalOffset+sc.ViewportHeight>=sc.ExtentHeight-10)Append();}));
  list.PreviewKeyDown+=IssueShortcut;
  comment.TextChanged+=(_,_)=>{if(!commentLoading&&edit.IsChecked==true)dirty=true;};
  edit.Checked+=(_,_)=>{editor.SetEditable(true);RefreshIssues();};edit.Unchecked+=(_,_)=>{Guard(()=>{editor.Save();SaveComment();});editor.SetEditable(false);RefreshIssues();};uv.Checked+=async(_,_)=>{RefreshUvSources();sourcePanel.Visibility=Visibility.Visible;await DrawUv();};uv.Unchecked+=(_,_)=>{uvGeneration++;sourcePanel.Visibility=Visibility.Collapsed;overlay.Children.Clear();editor.SetUv(null);};source.SelectionChanged+=async(_,_)=>{if(!loading&&uv.IsChecked==true)await DrawUv();};
  save.Click+=(_,_)=>Guard(()=>{SaveComment();RefreshIssues();status.Text="Comment saved for agent review.";});
  addIssue.Click+=(_,_)=>NewIssue();
  Closing+=(_,e)=>{try{editor.Save();SaveComment();}catch(Exception ex){status.Text=ex.Message;e.Cancel=true;}};
  Closed+=(_,_)=>{closed=true;generation++;lease.Dispose();};Loaded+=async(_,_)=>await LoadCatalogue();RefreshIssues();
 }
 private static TextureRow WithSources(TextureRow row,IEnumerable<string> assets){row.Assets=assets.Order().ToArray();return row;}
 private bool VisibleShader(TextureRow r)=>(excludeSkin.IsChecked!=true||(!r.Shader.Contains("skin",StringComparison.OrdinalIgnoreCase)&&!r.Path.Contains("nude",StringComparison.OrdinalIgnoreCase)))&&(excludeCut.IsChecked!=true||(!r.Cut&&!r.Shader.Contains("cut",StringComparison.OrdinalIgnoreCase)));
 private async Task ShowSet()
 {
  var loadId=BeginLoad("Reading texture set images...");
  try
  {
  var ticket=++setGeneration;setCards.Children.Clear();
  var target=current?.Family??(family.SelectedIndex>0?family.SelectedItem as string:comparisonFamily);
  if(target==null){setCards.Children.Add(new TextBlock{Text="Select a texture or family to compare its set.",Margin=new Thickness(12)});return;}
  var type=map.SelectedIndex>0?map.SelectedItem as string:current?.Map??comparisonMap??"Diffuse";comparisonFamily=target;comparisonMap=type;
  setCards.Children.Add(new TextBlock{Text=target+" - "+type,FontWeight=FontWeights.Bold,Margin=new Thickness(8)});
  var order=new[]{"hm","ar","gv","pt","bo","cp"};var labels=new Dictionary<string,string>{{"hm","Head"},{"ar","Chest"},{"gv","Gloves"},{"pt","Legs"},{"bo","Feet"},{"cp","Cape"}};
  var groups=rows.Where(r=>r.Family==target&&r.Map==type&&VisibleShader(r)).GroupBy(r=>r.Slot=="bt"?"bo":r.Slot).OrderBy(g=>Array.IndexOf(order,g.Key)<0?99:Array.IndexOf(order,g.Key)).ToArray();
  foreach(var group in groups)
  {
   var section=new StackPanel();section.Children.Add(new TextBlock{Text=labels.GetValueOrDefault(group.Key,group.Key),FontWeight=FontWeights.Bold,Margin=new Thickness(8)});var tiles=new WrapPanel();section.Children.Add(tiles);setCards.Children.Add(section);
   foreach(var row in group.GroupBy(r=>r.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()))
   {
    if(closed||ticket!=setGeneration||!showingSet)return;
    var thumbnail=new Image{Width=220,Height=220,Stretch=Stretch.Uniform};var label=new TextBlock{Text=System.IO.Path.GetFileName(row.Path),TextWrapping=TextWrapping.Wrap};var body=new StackPanel();body.Children.Add(thumbnail);body.Children.Add(label);
    var tile=new Button{Content=body,Width=240,Margin=new Thickness(4),ToolTip=row.Path,Tag=row};tiles.Children.Add(tile);
    tile.Click+=async(_,_)=>{showingSet=false;showSet.Content="Show set";setScroll.Visibility=Visibility.Collapsed;editor.Visibility=Visibility.Visible;setGeneration++;await Select(row);};
    try{var full=System.IO.Path.GetFullPath(System.IO.Path.Combine(equipment.GameRoot,row.Path));if(!full.StartsWith(System.IO.Path.GetFullPath(equipment.GameRoot)+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Texture is outside game root.");var bitmap=await Task.Run<BitmapSource>(()=>System.IO.Path.GetExtension(full).Equals(".dds",StringComparison.OrdinalIgnoreCase)?DdsBitmap.Create(DdsLoader.Load(full,512)):LoadBitmap(full));if(closed||ticket!=setGeneration)return;thumbnail.Source=bitmap;}
    catch(Exception ex){label.Text+="\nUnavailable: "+ex.Message;}
   }
  }
  if(groups.Length==0)setCards.Children.Add(new TextBlock{Text="No matching maps in this family.",Margin=new Thickness(8)});
  }
  finally{EndLoad(loadId);}
 }
 private void SaveComment()
 {
  if(!dirty||current==null)return;if(string.IsNullOrWhiteSpace(comment.Text)){dirty=false;return;}
  var old=reviews.Read(Subject(current).Id);reviews.Save(Subject(current),comment.Text.Trim(),old.Flags);dirty=false;commentLoading=true;comment.Clear();commentLoading=false;RefreshIssues();
 }

 private ReviewSubject Subject(TextureRow row)=>row.Review;
 private void Guard(Action action){try{action();}catch(Exception ex){status.Text=ex.Message;}}
 private async Task LoadCatalogue()
 {
  var loadId=BeginLoad("Reading CDF, CHR and material links...");
  try{
   await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
   if(closed)return;
   using var catalogueSnapshot=await Task.Run(equipment.CatalogueSnapshot);var catalogue=catalogueSnapshot.RootElement;var modelPaths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
   rows=await Task.Run(()=>{
   var found=new Dictionary<string,(TextureRow Row,HashSet<string> Sources)>();
   foreach(var f in catalogue.GetProperty("families").EnumerateArray())foreach(var entry in f.GetProperty("entries").EnumerateArray())foreach(var cell in entry.GetProperty("cells").EnumerateObject())foreach(var part in cell.Value.GetProperty("parts").EnumerateArray()){
    if(closed)return new List<TextureRow>();var asset=part.GetProperty("cdf").GetString()!;var partName=part.GetProperty("part").GetString()!;var name=entry.GetProperty("name").GetString()!;
    foreach(var files in AssetPreviewDetails.Read(equipment.GameRoot,[asset]))foreach(var texture in files.Textures){
     var type=texture.Map.Contains("diff",StringComparison.OrdinalIgnoreCase)?"Diffuse":texture.Map.Contains("spec",StringComparison.OrdinalIgnoreCase)?"Specular":texture.Map.Contains("bump",StringComparison.OrdinalIgnoreCase)||texture.Map.Contains("normal",StringComparison.OrdinalIgnoreCase)?"Normal":texture.Map;
     var key=name+"|"+partName+"|"+type+"|"+texture.Path.ToLowerInvariant()+"|"+texture.Shader+"|"+texture.MaterialName;if(!found.TryGetValue(key,out var group))group=(new(name,partName,type,texture.Path,texture.Missing,[],texture.Shader+" "+texture.MaterialName,(texture.MaterialFlags&0x400)!=0||texture.Shader.Equals("nodraw",StringComparison.OrdinalIgnoreCase)||texture.MaterialName.Contains("proxy",StringComparison.OrdinalIgnoreCase)||texture.MaterialName.Contains("picking",StringComparison.OrdinalIgnoreCase)),[]);if(!files.ModelMissing){group.Sources.Add(asset);modelPaths[asset]=files.ModelPath;}found[key]=group;
    }
   }return found.Values.Select(v=>WithSources(v.Row,v.Sources)).OrderBy(r=>r.Family).ThenBy(r=>r.Slot).ThenBy(r=>r.Map).ToList();
  });if(closed)return;sourceModels=modelPaths;family.ItemsSource=new[]{"All families"}.Concat(rows.Select(r=>r.Family).Distinct()).ToArray();family.SelectedIndex=0;slot.ItemsSource=new[]{"All slots"}.Concat(rows.Select(r=>r.Slot).Distinct().Order()).ToArray();slot.SelectedIndex=0;Filter();RefreshIssues();}
  catch(Exception ex){status.Text=ex.Message;}
  finally{EndLoad(loadId);}
 }
 private void Filter(){if(rows.Count==0)return;var words=search.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);matches=rows.Where(r=>(excludeSkin.IsChecked!=true||(!r.Shader.Contains("skin",StringComparison.OrdinalIgnoreCase)&&!r.Path.Contains("nude",StringComparison.OrdinalIgnoreCase)))&&(excludeCut.IsChecked!=true||(!r.Cut&&!r.Shader.Contains("cut",StringComparison.OrdinalIgnoreCase)))&&(family.SelectedIndex<=0||r.Family==(string)family.SelectedItem)&&(slot.SelectedIndex<=0||r.Slot==(string)slot.SelectedItem)&&(map.SelectedIndex<=0||r.Map==(string)map.SelectedItem)&&words.All(w=>(r.Family+" "+r.Path).Contains(w,StringComparison.OrdinalIgnoreCase))).ToList();if(hideDuplicates.IsChecked==true)matches=matches.GroupBy(r=>TextureKey(r.Path),StringComparer.OrdinalIgnoreCase).Select(g=>g.FirstOrDefault(r=>r==current)??g.First()).ToList();if(current!=null&&!matches.Contains(current)){try{editor.Save();SaveComment();}catch(Exception ex){status.Text=ex.Message;return;}current=null;generation++;image.Source=null;editor.Clear();overlay.Children.Clear();RefreshUvSources();detail.Text="";commentLoading=true;comment.Clear();commentLoading=false;RefreshIssues();}list.Items.Clear();shown=0;Append();RefreshUvSources();status.Text=$"{matches.Count:N0} maps. Agent CSV: {reviews.ExportDirectory}";if(showingSet)_=ShowSet();}
 private static string TextureKey(string path)=>path.Replace('\\','/');
 private void Append(){for(var end=Math.Min(matches.Count,shown+500);shown<end;shown++)list.Items.Add(matches[shown]);}
 private async Task Select(TextureRow row)
 {
  try{editor.Save();SaveComment();}catch(Exception ex){status.Text=ex.Message;return;}var ticket=++generation;var previousFamily=current?.Family;var previousMap=current?.Map;current=row;uvGeneration++;displayedRevision=null;editor.Clear();if(showingSet&&(previousFamily!=row.Family||previousMap!=row.Map))_=ShowSet();overlay.Children.Clear();image.Source=null;RefreshUvSources();
  detail.Text=$"{row.Family}\n{row.Slot} - {row.Map}\n{row.Path}";commentLoading=true;comment.Clear();commentLoading=false;dirty=false;RefreshIssues();
  var loadId=BeginLoad("Reading image: "+System.IO.Path.GetFileName(row.Path));
  try{
   var full=System.IO.Path.GetFullPath(System.IO.Path.Combine(equipment.GameRoot,row.Path));if(!full.StartsWith(System.IO.Path.GetFullPath(equipment.GameRoot)+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Texture is outside game root.");
   var bitmap=await Task.Run<BitmapSource>(()=>System.IO.Path.GetExtension(full).Equals(".dds",StringComparison.OrdinalIgnoreCase)?DdsBitmap.Create(DdsLoader.Load(full,2048)):LoadBitmap(full));
   BitmapSource? updated=null;
   gallery.TryGetValue(TextureKey(row.Path),out var staged);
   if(staged?.Texture!=null)updated=await ReadPreview(staged.Texture,2048);
   if(closed||ticket!=generation)return;editor.Load(bitmap,updated,Subject(row),reviews,edit.IsChecked==true);displayedRevision=updated!=null?staged?.Revision:null;RefreshHistory();plane.Width=bitmap.PixelWidth;plane.Height=bitmap.PixelHeight;image.Width=plane.Width;image.Height=plane.Height;image.Source=bitmap;overlay.Width=plane.Width;overlay.Height=plane.Height;status.Text=$"{bitmap.PixelWidth} x {bitmap.PixelHeight} | {row.Path}";if(uv.IsChecked==true)await DrawUv();
  }catch(Exception ex){if(ticket==generation)status.Text="Could not display texture: "+ex.Message;}
  finally{EndLoad(loadId);}
 }
 private static BitmapSource LoadBitmap(string path){var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.UriSource=new Uri(path);b.EndInit();b.Freeze();return b;}
 private void RefreshUvSources()
 {
  var previous=source.SelectedItem as UvSource;
  var choices=current==null?Array.Empty<UvSource>():rows.Where(r=>VisibleShader(r)&&string.Equals(TextureKey(r.Path),TextureKey(current.Path),StringComparison.OrdinalIgnoreCase)).SelectMany(r=>r.Assets).Distinct(StringComparer.OrdinalIgnoreCase).Select(asset=>new UvSource(asset,sourceModels.GetValueOrDefault(asset,asset))).GroupBy(s=>TextureKey(s.Model),StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).OrderBy(s=>s.Label,StringComparer.OrdinalIgnoreCase).ThenBy(s=>s.Model,StringComparer.OrdinalIgnoreCase).ToArray();
  loading=true;
  try{source.ItemsSource=choices;source.SelectedItem=choices.FirstOrDefault(s=>string.Equals(s.Model,previous?.Model,StringComparison.OrdinalIgnoreCase))??choices.FirstOrDefault();if(source.SelectedItem!=null)source.ScrollIntoView(source.SelectedItem);}
  finally{loading=false;}
  sourceHeading.Text=$"UV sources - {choices.Length:N0} CHR/CGF models";sourceEmpty.Visibility=choices.Length==0?Visibility.Visible:Visibility.Collapsed;source.Visibility=choices.Length==0?Visibility.Collapsed:Visibility.Visible;
 }
 private async Task DrawUv()
 {
  var uvTicket=++uvGeneration;overlay.Children.Clear();editor.SetUv(null);if(current==null||image.Source==null||uv.IsChecked!=true)return;if(source.SelectedItem is not UvSource selected){status.Text="No local CHR/CGF source is available for this map.";return;}var asset=selected.Asset;var ticket=generation;var row=current;
  var loadId=BeginLoad("Reading UVs: "+selected.Label);
  try{var exe=blender??BlenderExecutablePicker.SelectExecutable();if(exe==null)return;status.Text="Reading native model UVs...";var result=await lease.Session.ReadUvsAsync(exe,equipment.GameRoot,asset,row.Path,excludeSkin.IsChecked==true,excludeCut.IsChecked==true);if(closed||ticket!=generation||uvTicket!=uvGeneration||uv.IsChecked!=true||(source.SelectedItem as UvSource)?.Asset!=asset)return;
   var geometry=new StreamGeometry();using(var g=geometry.Open())foreach(var edge in result.GetProperty("edges").EnumerateArray()){var a=edge[0];var b=edge[1];g.BeginFigure(new Point(a[0].GetDouble()*plane.Width,(1-a[1].GetDouble())*plane.Height),false,false);g.LineTo(new Point(b[0].GetDouble()*plane.Width,(1-b[1].GetDouble())*plane.Height),true,false);}geometry.Freeze();editor.SetUv(geometry);overlay.Children.Add(new System.Windows.Shapes.Path{Data=geometry,Stroke=TryFindResource("Theme.Accent") as Brush,StrokeThickness=Math.Max(1,plane.Width/1024)});status.Text=$"UV overlay: {result.GetProperty("edges").GetArrayLength():N0} edges from {selected.Label}";
  }catch(Exception ex){if(!closed&&ticket==generation&&uvTicket==uvGeneration)status.Text="UV overlay: "+ex.Message;}
  finally{EndLoad(loadId);}
 }
 private void IssueShortcut(object sender,KeyEventArgs e)
 {
  if(Keyboard.Modifiers!=ModifierKeys.None||!list.IsKeyboardFocusWithin||edit.IsChecked!=true||current==null||!Equals(list.SelectedItem,current))return;
  var number=e.Key>=Key.D1&&e.Key<=Key.D9?(int)e.Key-(int)Key.D0:e.Key>=Key.NumPad1&&e.Key<=Key.NumPad9?(int)e.Key-(int)Key.NumPad0:0;
  if(number==0)return;
  var issue=reviews.Issues().FirstOrDefault(i=>i.Number==number);if(issue==null)return;
  e.Handled=true;if(!e.IsRepeat)ToggleIssue(issue.Id);
 }
 private void ToggleIssue(string issueId)=>Guard(()=>
 {
  if(current==null||edit.IsChecked!=true)return;
  var existing=reviews.Read(Subject(current).Id);if(!existing.Flags.Add(issueId))existing.Flags.Remove(issueId);
  reviews.Save(Subject(current),existing.Comment,existing.Flags);RefreshIssues();
 });
 private void RefreshIssues()
 {
  comment.IsEnabled=current!=null;save.IsEnabled=current!=null&&edit.IsChecked==true;comment.IsReadOnly=edit.IsChecked!=true;addIssue.IsEnabled=edit.IsChecked==true;issueButtons.Children.Clear();counts.Children.Clear();
  var flagged=reviews.FlaggedSubjects();var pending=reviews.PendingSubjects();foreach(var row in rows){row.HasIssue=flagged.Contains(Subject(row).Id);row.Pending=pending.Contains(Subject(row).Id);}
  RefreshHistory();
  var flags=current==null?[]:reviews.Read(Subject(current).Id).Flags;
  foreach(var issue in reviews.Issues()){
   var brush=TryFindResource("Theme.ReviewIssue"+issue.Color) as Brush;var button=new Button{Content=$"{issue.Number}"+(flags.Contains(issue.Id)?" ?":""),Background=brush,Foreground=TryFindResource("Theme.Background") as Brush,ToolTip=issue.Comment+(issue.Number<=9?$"\nShortcut: {issue.Number} (texture list)":""),Focusable=false,IsTabStop=false,Margin=new Thickness(2),MinWidth=30,IsEnabled=current!=null&&edit.IsChecked==true};button.Click+=(_,_)=>ToggleIssue(issue.Id);issueButtons.Children.Add(button);
   counts.Children.Add(new Border{Background=brush,Padding=new Thickness(6,2,6,2),Margin=new Thickness(2),ToolTip=$"Issue {issue.Number}: {issue.Comment}",Child=new TextBlock{Text=issue.Count.ToString(),Foreground=TryFindResource("Theme.Background") as Brush}});
  }
 }
 private static Task<BitmapSource> ReadPreview(string full,int maximum=2048)=>Task.Run<BitmapSource>(()=>System.IO.Path.GetExtension(full).Equals(".dds",StringComparison.OrdinalIgnoreCase)?DdsBitmap.Create(DdsLoader.Load(full,maximum)):LoadBitmap(full));
 private async Task RefreshGallery()
 {
  if(closed||scanningGallery||rows.Count==0)return;scanningGallery=true;var loadId=BeginLoad("Checking agent review gallery...");
  try{
   var paths=rows.Select(r=>r.Path).ToArray();var scanned=await Task.Run(()=>TextureReviewGallery.Scan(GalleryRoot,paths));if(closed)return;
   var changed=false;if(current!=null){scanned.TryGetValue(TextureKey(current.Path),out var next);gallery.TryGetValue(TextureKey(current.Path),out var prior);changed=next?.Revision!=prior?.Revision;}
   gallery=scanned;
   foreach(var group in rows.GroupBy(r=>Subject(r).Id)){
    var row=group.First();if(gallery.TryGetValue(TextureKey(row.Path),out var candidate))reviews.DiscoverUpdate(Subject(row),candidate.Revision,candidate.ModifiedUtc);
    
   }
   var pendingIds=reviews.PendingSubjects();foreach(var row in rows)row.Pending=pendingIds.Contains(Subject(row).Id);
   RefreshIssues();if(changed&&current!=null&&!showingSet)await Select(current);
  }catch(Exception ex){if(!closed)status.Text="Agent gallery: "+ex.Message;}
  finally{scanningGallery=false;EndLoad(loadId);}
 }
 private void RefreshHistory()
 {
  history.Children.Clear();approve.IsEnabled=requestChanges.IsEnabled=modelView.IsEnabled=angleView.IsEnabled=false;reviewState.Text="";if(current==null)return;
  var workflow=reviews.Workflow(Subject(current).Id);reviewState.Text=workflow.State switch{"pending_review"=>"Agent update ready for review","approved_archive_requested"=>"Approved - agent archive requested","changes_requested"=>"Changes requested",_=>"No agent update waiting"};
  requestChanges.IsEnabled=edit.IsChecked==true&&workflow.State=="pending_review"&&gallery.ContainsKey(TextureKey(current.Path));approve.IsEnabled=requestChanges.IsEnabled&&displayedRevision==workflow.Revision;
  if(gallery.TryGetValue(TextureKey(current.Path),out var staged)){modelView.IsEnabled=staged.Model!=null;angleView.IsEnabled=staged.ModelAngle!=null;}
  foreach(var message in workflow.History){var body=new StackPanel();body.Children.Add(new TextBlock{Text=$"{message.Utc.ToLocalTime():g} | {message.Kind}",Opacity=.7});body.Children.Add(new TextBlock{Text=message.Text,TextWrapping=TextWrapping.Wrap});history.Children.Add(new Border{Child=body,Padding=new Thickness(5),Margin=new Thickness(0,2,0,2),Background=TryFindResource("Theme.PanelBackground") as Brush});}
 }
 private void Decide(bool approved)
 {
  if(current==null)return;
  if(!gallery.TryGetValue(TextureKey(current.Path),out var candidate)||TextureReviewGallery.Revision(candidate)!=candidate.Revision)throw new IOException("The agent files changed. Refresh and inspect the new update before deciding.");
  if(approved&&displayedRevision!=candidate.Revision)throw new InvalidOperationException("View the current update before approving it.");
  editor.Save();
  // A decision and its comment are retained as separate history events.
  SaveComment();reviews.SetReviewDecision(Subject(current),approved);
  foreach(var row in rows.Where(r=>Subject(r).Id==Subject(current).Id))row.Pending=false;RefreshIssues();
 }
 private async Task ShowModel(bool angle)
 {
  if(current==null||!gallery.TryGetValue(TextureKey(current.Path),out var staged))return;var path=angle?staged.ModelAngle:staged.Model;if(path==null)return;
  var ticket=generation;var loadId=BeginLoad("Reading model evidence...");
  try{var bitmap=await ReadPreview(path);if(closed||ticket!=generation)return;displayedRevision=staged.Revision;RefreshHistory();var preview=new Window{Owner=this,Title=angle?"Agent evidence - 45 degree views":"Agent evidence - front, side and back",Width=1000,Height=800,Content=new ScrollViewer{Content=new Image{Source=bitmap,Stretch=Stretch.Uniform}}};preview.Show();}
  catch(Exception ex){status.Text="Model evidence: "+ex.Message;}finally{EndLoad(loadId);}
 }
 private void NewIssue()
 {
  var box=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=90};var submit=new Button{Content="Create numbered issue"};var panel=new StackPanel{Margin=new Thickness(12)};panel.Children.Add(new TextBlock{Text="One description, reusable across many texture maps."});panel.Children.Add(box);panel.Children.Add(submit);var dialog=new Window{Owner=this,Title="New texture issue",Width=430,Height=220,Content=panel,Topmost=false};submit.Click+=(_,_)=>{try{reviews.AddIssue(box.Text);dialog.Close();RefreshIssues();}catch(Exception ex){status.Text=ex.Message;}};dialog.ShowDialog();
 }
}
