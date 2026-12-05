// Author: AAmistAI
using MistCore.Localisation;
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
public sealed partial class TextureReviewWindow:Window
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
  public string Label=>$"{(pending?UiText.Get("Equipment.TextureReview.PendingUpdatePrefix"):"")}{Family} | {Slot} | {MapLabel(Map)} | {System.IO.Path.GetFileName(Path)}";
  public event PropertyChangedEventHandler? PropertyChanged;
  public override string ToString()=>Label;
 }
 private sealed record UvSource(string Asset,string Model)
 {
  public string Label=>System.IO.Path.GetFileName(Model.Replace('\\','/'));
  public string Description=>UiText.Format("Equipment.TextureReview.TextureSourceDescription", Model, Asset);
  public override string ToString()=>Label;
 }
 private readonly ListBox source=new(){MaxHeight=122,Padding=new Thickness(0)};
 private readonly Border sourcePanel=new(){Width=320,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(8),Padding=new Thickness(6),BorderThickness=new Thickness(1),Visibility=Visibility.Collapsed};
 private readonly TextBlock sourceHeading=new(),sourceEmpty=new(){Text=UiText.Get("Equipment.TextureReview.NoLocalSourceForTexture"),TextWrapping=TextWrapping.Wrap};
 private Dictionary<string,string> sourceModels=new(StringComparer.OrdinalIgnoreCase);private int uvGeneration;
 private const string GalleryRoot=@"E:\Mist-texture-remaster\remaster-parts\texture-one-offs\game-staging-review-gallery";
 private readonly TextureReviewCanvas editor=new();
 private readonly StackPanel history=new();private readonly TextBlock reviewState=new(){TextWrapping=TextWrapping.Wrap};
 private readonly Button approve=new(){Content=UiText.Get("Equipment.TextureReview.ApproveUpdateButton")},requestChanges=new(){Content=UiText.Get("Equipment.TextureReview.RequestChangesButton")},modelView=new(){Content=UiText.Get("Equipment.TextureReview.ModelEvidenceButton")},angleView=new(){Content=UiText.Get("Equipment.TextureReview.AngleEvidenceButton")};
 private IReadOnlyDictionary<string,GalleryTexture> gallery=new Dictionary<string,GalleryTexture>(StringComparer.OrdinalIgnoreCase);
 private bool scanningGallery;private string? displayedRevision;

 private readonly EquipmentStore equipment;private readonly ReviewStore reviews;private readonly BlenderSessionLease lease;private readonly string? blender;
 private readonly TextBox search=new(){Width=210},comment=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=100};
 private sealed record MapChoice(string? Id, string Label);
 private static string MapLabel(string value) => value switch
 {
  "Diffuse" => UiText.Get("Equipment.TextureReview.MapDiffuseLabel"),
  "Specular" => UiText.Get("Equipment.TextureReview.MapSpecularLabel"),
  "Normal" => UiText.Get("Equipment.TextureReview.MapNormalLabel"),
  _ => value
 };
 private readonly ComboBox family=new(){Width=190},slot=new(){Width=90},map=new(){Width=100};
 private readonly CheckBox excludeSkin=new(){Content=UiText.Get("Equipment.TextureReview.ExcludeSkinShaderToggle"),IsChecked=true},excludeCut=new(){Content=UiText.Get("Equipment.TextureReview.ExcludeCutShaderToggle"),IsChecked=true};
 private readonly CheckBox hideDuplicates=new(){Content=UiText.Get("Equipment.TextureReview.HideDuplicateTexturesToggle"),IsChecked=true,ToolTip=UiText.Get("Equipment.TextureReview.HideDuplicateTexturesHint")};
 private readonly CheckBox edit=new(){Content=UiText.Get("Equipment.TextureReview.EditModeToggle")},uv=new(){Content=UiText.Get("Equipment.TextureReview.ChrUvOverlayToggle")};
 private readonly Button showSet=new(){Content=UiText.Get("Equipment.TextureReview.ShowSetButton")};
 private readonly Grid displayArea=new();private readonly StackPanel setCards=new();private readonly ScrollViewer setScroll=new(){Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
 private bool showingSet;private int setGeneration;private string? comparisonFamily,comparisonMap;
 private readonly ListBox list=new();private readonly Image image=new();private readonly Canvas overlay=new(){IsHitTestVisible=false,ClipToBounds=true};
 private readonly Grid plane=new(){ClipToBounds=true};private readonly WrapPanel issueButtons=new(),counts=new();private readonly StackPanel actions=new();
 private readonly TextBlock status=new(){TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center},detail=new(){TextWrapping=TextWrapping.Wrap};private readonly Button save=new(){Content=UiText.Get("Equipment.TextureReview.SendCommentButton")},addIssue=new(){Content=UiText.Get("Equipment.TextureReview.AddIssueButton")};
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
  this.equipment=equipment;this.reviews=reviews;this.blender=blender;lease=pool.Acquire();Title=UiText.Get("Equipment.TextureReview.WindowTitle");Width=1450;Height=900;Topmost=false;
  var root=new DockPanel{Margin=new Thickness(8)};var tools=new WrapPanel();DockPanel.SetDock(tools,Dock.Top);
  foreach(var control in new UIElement[]{new TextBlock{Text=UiText.Get("Equipment.TextureReview.SearchTextureLabel")},search,family,slot,map,excludeSkin,excludeCut,hideDuplicates,uv,edit,showSet}){if(control is FrameworkElement e)e.Margin=new Thickness(3);tools.Children.Add(control);}root.Children.Add(tools);
  var footer=new StackPanel();footer.Children.Add(counts);
  var statusLine=new StatusBar{ItemsPanel=new ItemsPanelTemplate(new FrameworkElementFactory(typeof(DockPanel)))};var busy=new StackPanel{Orientation=Orientation.Horizontal};busy.Children.Add(loadStatus);busy.Children.Add(loadProgress);var busyItem=new StatusBarItem{Content=busy,HorizontalContentAlignment=HorizontalAlignment.Right};DockPanel.SetDock(busyItem,Dock.Right);statusLine.Items.Add(busyItem);statusLine.Items.Add(new StatusBarItem{Content=status,HorizontalContentAlignment=HorizontalAlignment.Stretch});footer.Children.Add(statusLine);DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
  var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(350)});grid.ColumnDefinitions.Add(new());grid.ColumnDefinitions.Add(new(){Width=new GridLength(260)});
  VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(list,true);grid.Children.Add(list);
  displayArea.Children.Add(editor);setScroll.Content=setCards;displayArea.Children.Add(setScroll);Grid.SetColumn(displayArea,1);grid.Children.Add(displayArea);
  showSet.Click+=async(_,_)=>{showingSet=!showingSet;showSet.Content=showingSet?UiText.Get("Equipment.TextureReview.ShowSingleTextureButton"):UiText.Get("Equipment.TextureReview.ShowSetButton");editor.Visibility=showingSet?Visibility.Collapsed:Visibility.Visible;setScroll.Visibility=showingSet?Visibility.Visible:Visibility.Collapsed;setGeneration++;if(showingSet)await ShowSet();else setCards.Children.Clear();};
  sourcePanel.SetResourceReference(Border.BackgroundProperty,"Theme.PanelBackground");sourcePanel.SetResourceReference(Border.BorderBrushProperty,"Theme.BorderSubtle");
  var sourceBody=new StackPanel();sourceBody.Children.Add(sourceHeading);sourceBody.Children.Add(source);sourceBody.Children.Add(sourceEmpty);sourcePanel.Child=sourceBody;editor.SetSourceSelector(sourcePanel);
  ScrollViewer.SetVerticalScrollBarVisibility(source,ScrollBarVisibility.Auto);ScrollViewer.SetHorizontalScrollBarVisibility(source,ScrollBarVisibility.Disabled);ScrollViewer.SetCanContentScroll(source,true);VirtualizingPanel.SetIsVirtualizing(source,true);VirtualizingPanel.SetVirtualizationMode(source,VirtualizationMode.Recycling);
  var sourceStyle=new Style(typeof(ListBoxItem),TryFindResource(typeof(ListBoxItem)) as Style);sourceStyle.Setters.Add(new Setter(FrameworkElement.HeightProperty,24.0));sourceStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding(nameof(UvSource.Description))));source.ItemContainerStyle=sourceStyle;
  var sourceLabel=new FrameworkElementFactory(typeof(TextBlock));sourceLabel.SetBinding(TextBlock.TextProperty,new Binding(nameof(UvSource.Label)));sourceLabel.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);source.ItemTemplate=new DataTemplate{VisualTree=sourceLabel};
  actions.Margin=new Thickness(8);actions.Children.Add(detail);
  var commentButton=new Button{Content=UiText.Get("Equipment.TextureReview.CommentOnMapButton")};commentButton.Click+=(_,_)=>comment.Focus();actions.Children.Add(reviewState);actions.Children.Add(approve);actions.Children.Add(requestChanges);
  actions.Children.Add(modelView);actions.Children.Add(angleView);
  actions.Children.Add(new TextBlock{Text=UiText.Get("Equipment.TextureReview.ReviewHistoryHeading"),FontWeight=FontWeights.Bold});
  actions.Children.Add(new ScrollViewer{Content=history,MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
  actions.Children.Add(commentButton);actions.Children.Add(comment);actions.Children.Add(save);actions.Children.Add(addIssue);actions.Children.Add(issueButtons);var actionScroll=new ScrollViewer{Content=actions,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetColumn(actionScroll,2);grid.Children.Add(actionScroll);root.Children.Add(grid);windowRoot.Children.Add(root);Content=windowRoot;
  var rowStyle=new Style(typeof(ListBoxItem),TryFindResource(typeof(ListBoxItem)) as Style);var issueTrigger=new DataTrigger{Binding=new Binding(nameof(TextureRow.HasIssue)),Value=true};issueTrigger.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Theme.TextureIssue")));rowStyle.Triggers.Add(issueTrigger);list.ItemContainerStyle=rowStyle;
  var label=new FrameworkElementFactory(typeof(TextBlock));label.SetBinding(TextBlock.TextProperty,new Binding(nameof(TextureRow.Label)));list.ItemTemplate=new DataTemplate{VisualTree=label};
  var refreshGallery=new Button{Content=UiText.Get("Equipment.TextureReview.RefreshGalleryButton"),Margin=new Thickness(3)};tools.Children.Add(refreshGallery);refreshGallery.Click+=async(_,_)=>await RefreshGallery();
  modelView.Click+=async(_,_)=>await ShowModel(false);angleView.Click+=async(_,_)=>await ShowModel(true);
  approve.Click+=(_,_)=>Guard(()=>Decide(true));requestChanges.Click+=(_,_)=>Guard(()=>Decide(false));
  family.ItemsSource=new[]{UiText.Get("Equipment.TextureReview.AllFamiliesFilter")};family.SelectedIndex=0;slot.ItemsSource=new[]{UiText.Get("Equipment.TextureReview.AllSlotsFilter")};slot.SelectedIndex=0;map.ItemsSource=new MapChoice[]{new(null, UiText.Get("Equipment.TextureReview.AllMapsFilter")),new("Diffuse",MapLabel("Diffuse")),new("Specular",MapLabel("Specular")),new("Normal",MapLabel("Normal"))};map.DisplayMemberPath=nameof(MapChoice.Label);map.SelectedIndex=0;
  foreach(var toggle in new[]{excludeSkin,excludeCut}){toggle.Checked+=(_,_)=>{Filter();if(uv.IsChecked==true)_=DrawUv();};toggle.Unchecked+=(_,_)=>{Filter();if(uv.IsChecked==true)_=DrawUv();};}
  hideDuplicates.Checked+=(_,_)=>Filter();hideDuplicates.Unchecked+=(_,_)=>Filter();
  search.TextChanged+=(_,_)=>Filter();family.SelectionChanged+=(_,_)=>Filter();slot.SelectionChanged+=(_,_)=>Filter();map.SelectionChanged+=(_,_)=>Filter();
  list.SelectionChanged+=async(_,_)=>{if(list.SelectedItem is TextureRow row)await Select(row);};list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{var sc=e.OriginalSource as ScrollViewer;if(sc!=null&&sc.VerticalOffset+sc.ViewportHeight>=sc.ExtentHeight-10)Append();}));
  list.PreviewKeyDown+=IssueShortcut;
  comment.TextChanged+=(_,_)=>{if(!commentLoading&&edit.IsChecked==true)dirty=true;};
  edit.Checked+=(_,_)=>{editor.SetEditable(true);RefreshIssues();};edit.Unchecked+=(_,_)=>{Guard(()=>{editor.Save();SaveComment();});editor.SetEditable(false);RefreshIssues();};uv.Checked+=async(_,_)=>{RefreshUvSources();sourcePanel.Visibility=Visibility.Visible;await DrawUv();};uv.Unchecked+=(_,_)=>{uvGeneration++;sourcePanel.Visibility=Visibility.Collapsed;overlay.Children.Clear();editor.SetUv(null);};source.SelectionChanged+=async(_,_)=>{if(!loading&&uv.IsChecked==true)await DrawUv();};
  save.Click+=(_,_)=>Guard(()=>{SaveComment();RefreshIssues();status.Text=UiText.Get("Equipment.TextureReview.CommentSavedStatus");});
  addIssue.Click+=(_,_)=>NewIssue();
  Closing+=(_,e)=>{try{editor.Save();SaveComment();}catch(Exception ex){status.Text=ex.Message;e.Cancel=true;}};
  Closed+=(_,_)=>{closed=true;generation++;lease.Dispose();};Loaded+=async(_,_)=>await LoadCatalogue();RefreshIssues();
 }
}
