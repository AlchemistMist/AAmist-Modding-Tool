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

public sealed partial class TextureReviewWindow
{
 private async Task ShowSet()
 {
  var loadId=BeginLoad(UiText.Get("Equipment.TextureReview.ReadingTextureSetStatus"));
  try
  {
  var ticket=++setGeneration;setCards.Children.Clear();
  var target=current?.Family??(family.SelectedIndex>0?family.SelectedItem as string:comparisonFamily);
  if(target==null){setCards.Children.Add(new TextBlock{Text=UiText.Get("Equipment.TextureReview.SelectTextureOrFamilyHint"),Margin=new Thickness(12)});return;}
  var type=(map.SelectedItem as MapChoice)?.Id??current?.Map??comparisonMap??"Diffuse";comparisonFamily=target;comparisonMap=type;
  setCards.Children.Add(new TextBlock{Text=target+" - "+MapLabel(type),FontWeight=FontWeights.Bold,Margin=new Thickness(8)});
  var order=new[]{"hm","ar","gv","pt","bo","cp"};var labels=new Dictionary<string,string>{{"hm",UiText.Get("Equipment.AssetBrowser.ApparelHeadSlot")},{"ar",UiText.Get("Equipment.AssetBrowser.ApparelChestSlot")},{"gv",UiText.Get("Equipment.AssetBrowser.ApparelGlovesSlot")},{"pt",UiText.Get("Equipment.AssetBrowser.ApparelLegsSlot")},{"bo",UiText.Get("Equipment.AssetBrowser.ApparelFeetSlot")},{"cp",UiText.Get("Equipment.AssetBrowser.ApparelCapeSlot")}};
  var groups=rows.Where(r=>r.Family==target&&r.Map==type&&VisibleShader(r)).GroupBy(r=>r.Slot=="bt"?"bo":r.Slot).OrderBy(g=>Array.IndexOf(order,g.Key)<0?99:Array.IndexOf(order,g.Key)).ToArray();
  foreach(var group in groups)
  {
   var section=new StackPanel();section.Children.Add(new TextBlock{Text=labels.GetValueOrDefault(group.Key,group.Key),FontWeight=FontWeights.Bold,Margin=new Thickness(8)});var tiles=new WrapPanel();section.Children.Add(tiles);setCards.Children.Add(section);
   foreach(var row in group.GroupBy(r=>r.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()))
   {
    if(closed||ticket!=setGeneration||!showingSet)return;
    var thumbnail=new Image{Width=220,Height=220,Stretch=Stretch.Uniform};var label=new TextBlock{Text=System.IO.Path.GetFileName(row.Path),TextWrapping=TextWrapping.Wrap};var body=new StackPanel();body.Children.Add(thumbnail);body.Children.Add(label);
    var tile=new Button{Content=body,Width=240,Margin=new Thickness(4),ToolTip=row.Path,Tag=row};tiles.Children.Add(tile);
    tile.Click+=async(_,_)=>{showingSet=false;showSet.Content=UiText.Get("Equipment.TextureReview.ShowSetButton");setScroll.Visibility=Visibility.Collapsed;editor.Visibility=Visibility.Visible;setGeneration++;await Select(row);};
    try{var full=System.IO.Path.GetFullPath(System.IO.Path.Combine(equipment.GameRoot,row.Path));if(!full.StartsWith(System.IO.Path.GetFullPath(equipment.GameRoot)+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException(UiText.Get("Equipment.TextureReview.TextureOutsideGameRootError"));var bitmap=await Task.Run<BitmapSource>(()=>System.IO.Path.GetExtension(full).Equals(".dds",StringComparison.OrdinalIgnoreCase)?DdsBitmap.Create(DdsLoader.Load(full,512)):LoadBitmap(full));if(closed||ticket!=setGeneration)return;thumbnail.Source=bitmap;}
    catch(Exception ex){label.Text+=UiText.Format("Equipment.TextureReview.TileUnavailableError", ex.Message);}
   }
  }
  if(groups.Length==0)setCards.Children.Add(new TextBlock{Text=UiText.Get("Equipment.TextureReview.NoMapsInSetStatus"),Margin=new Thickness(8)});
  }
  finally{EndLoad(loadId);}
 }

 private async Task Select(TextureRow row)
 {
  try{editor.Save();SaveComment();}catch(Exception ex){status.Text=ex.Message;return;}var ticket=++generation;var previousFamily=current?.Family;var previousMap=current?.Map;current=row;uvGeneration++;displayedRevision=null;editor.Clear();if(showingSet&&(previousFamily!=row.Family||previousMap!=row.Map))_=ShowSet();overlay.Children.Clear();image.Source=null;RefreshUvSources();
  detail.Text=$"{row.Family}\n{row.Slot} - {MapLabel(row.Map)}\n{row.Path}";commentLoading=true;comment.Clear();commentLoading=false;dirty=false;RefreshIssues();
  var loadId=BeginLoad(UiText.Format("Equipment.TextureReview.ReadingImageStatus", System.IO.Path.GetFileName(row.Path)));
  try{
   var full=System.IO.Path.GetFullPath(System.IO.Path.Combine(equipment.GameRoot,row.Path));if(!full.StartsWith(System.IO.Path.GetFullPath(equipment.GameRoot)+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException(UiText.Get("Equipment.TextureReview.TextureOutsideGameRootError"));
   var bitmap=await Task.Run<BitmapSource>(()=>System.IO.Path.GetExtension(full).Equals(".dds",StringComparison.OrdinalIgnoreCase)?DdsBitmap.Create(DdsLoader.Load(full,2048)):LoadBitmap(full));
   BitmapSource? updated=null;
   gallery.TryGetValue(TextureKey(row.Path),out var staged);
   if(staged?.Texture!=null)updated=await ReadPreview(staged.Texture,2048);
   if(closed||ticket!=generation)return;editor.Load(bitmap,updated,Subject(row),reviews,edit.IsChecked==true);displayedRevision=updated!=null?staged?.Revision:null;RefreshHistory();plane.Width=bitmap.PixelWidth;plane.Height=bitmap.PixelHeight;image.Width=plane.Width;image.Height=plane.Height;image.Source=bitmap;overlay.Width=plane.Width;overlay.Height=plane.Height;status.Text=$"{bitmap.PixelWidth} x {bitmap.PixelHeight} | {row.Path}";if(uv.IsChecked==true)await DrawUv();
  }catch(Exception ex){if(ticket==generation)status.Text=UiText.Format("Equipment.TextureReview.DisplayTextureError", ex.Message);}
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
  sourceHeading.Text=UiText.Format("Equipment.TextureReview.UvSourceCountHeading", choices.Length);sourceEmpty.Visibility=choices.Length==0?Visibility.Visible:Visibility.Collapsed;source.Visibility=choices.Length==0?Visibility.Collapsed:Visibility.Visible;
 }
 private async Task DrawUv()
 {
  var uvTicket=++uvGeneration;overlay.Children.Clear();editor.SetUv(null);if(current==null||image.Source==null||uv.IsChecked!=true)return;if(source.SelectedItem is not UvSource selected){status.Text=UiText.Get("Equipment.TextureReview.NoLocalSourceForMap");return;}var asset=selected.Asset;var ticket=generation;var row=current;
  var loadId=BeginLoad(UiText.Format("Equipment.TextureReview.ReadingUvsForAssetStatus", selected.Label));
  try{var exe=blender??BlenderExecutablePicker.SelectExecutable();if(exe==null)return;status.Text=UiText.Get("Equipment.TextureReview.ReadingNativeModelUvsStatus");var result=await lease.Session.ReadUvsAsync(exe,equipment.GameRoot,asset,row.Path,excludeSkin.IsChecked==true,excludeCut.IsChecked==true);if(closed||ticket!=generation||uvTicket!=uvGeneration||uv.IsChecked!=true||(source.SelectedItem as UvSource)?.Asset!=asset)return;
   var geometry=new StreamGeometry();using(var g=geometry.Open())foreach(var edge in result.GetProperty("edges").EnumerateArray()){var a=edge[0];var b=edge[1];g.BeginFigure(new Point(a[0].GetDouble()*plane.Width,(1-a[1].GetDouble())*plane.Height),false,false);g.LineTo(new Point(b[0].GetDouble()*plane.Width,(1-b[1].GetDouble())*plane.Height),true,false);}geometry.Freeze();editor.SetUv(geometry);overlay.Children.Add(new System.Windows.Shapes.Path{Data=geometry,Stroke=TryFindResource("Theme.Accent") as Brush,StrokeThickness=Math.Max(1,plane.Width/1024)});status.Text=UiText.Format("Equipment.TextureReview.UvOverlaySourceEdgesStatus", result.GetProperty("edges").GetArrayLength(), selected.Label);
  }catch(Exception ex){if(!closed&&ticket==generation&&uvTicket==uvGeneration)status.Text=UiText.Format("Equipment.TextureReview.UvOverlayError", ex.Message);}
  finally{EndLoad(loadId);}
 }

 private static Task<BitmapSource> ReadPreview(string full,int maximum=2048)=>Task.Run<BitmapSource>(()=>System.IO.Path.GetExtension(full).Equals(".dds",StringComparison.OrdinalIgnoreCase)?DdsBitmap.Create(DdsLoader.Load(full,maximum)):LoadBitmap(full));
}
