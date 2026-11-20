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

public sealed partial class TextureReviewWindow
{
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

 private static Task<BitmapSource> ReadPreview(string full,int maximum=2048)=>Task.Run<BitmapSource>(()=>System.IO.Path.GetExtension(full).Equals(".dds",StringComparison.OrdinalIgnoreCase)?DdsBitmap.Create(DdsLoader.Load(full,maximum)):LoadBitmap(full));
}
