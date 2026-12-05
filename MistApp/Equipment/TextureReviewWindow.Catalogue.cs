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
 private static TextureRow WithSources(TextureRow row,IEnumerable<string> assets){row.Assets=assets.Order().ToArray();return row;}
 private bool VisibleShader(TextureRow r)=>(excludeSkin.IsChecked!=true||(!r.Shader.Contains("skin",StringComparison.OrdinalIgnoreCase)&&!r.Path.Contains("nude",StringComparison.OrdinalIgnoreCase)))&&(excludeCut.IsChecked!=true||(!r.Cut&&!r.Shader.Contains("cut",StringComparison.OrdinalIgnoreCase)));

 private async Task LoadCatalogue()
 {
  var loadId=BeginLoad(UiText.Get("Equipment.TextureReview.ReadingAssetLinksStatus"));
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
  });if(closed)return;sourceModels=modelPaths;family.ItemsSource=new[]{UiText.Get("Equipment.TextureReview.AllFamiliesFilter")}.Concat(rows.Select(r=>r.Family).Distinct()).ToArray();family.SelectedIndex=0;slot.ItemsSource=new[]{UiText.Get("Equipment.TextureReview.AllSlotsFilter")}.Concat(rows.Select(r=>r.Slot).Distinct().Order()).ToArray();slot.SelectedIndex=0;Filter();RefreshIssues();}
  catch(Exception ex){status.Text=ex.Message;}
  finally{EndLoad(loadId);}
 }
 private void Filter(){if(rows.Count==0)return;var words=search.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);matches=rows.Where(r=>VisibleShader(r)&&(family.SelectedIndex<=0||r.Family==(string)family.SelectedItem)&&(slot.SelectedIndex<=0||r.Slot==(string)slot.SelectedItem)&&(map.SelectedIndex<=0||r.Map==(map.SelectedItem as MapChoice)?.Id)&&words.All(w=>(r.Family+" "+r.Path).Contains(w,StringComparison.OrdinalIgnoreCase))).ToList();if(hideDuplicates.IsChecked==true)matches=matches.GroupBy(r=>TextureKey(r.Path),StringComparer.OrdinalIgnoreCase).Select(g=>g.FirstOrDefault(r=>r==current)??g.First()).ToList();if(current!=null&&!matches.Contains(current)){try{editor.Save();SaveComment();}catch(Exception ex){status.Text=ex.Message;return;}current=null;generation++;image.Source=null;editor.Clear();overlay.Children.Clear();RefreshUvSources();detail.Text="";commentLoading=true;comment.Clear();commentLoading=false;RefreshIssues();}list.Items.Clear();shown=0;Append();RefreshUvSources();status.Text=UiText.Format("Equipment.TextureReview.FilteredMapsAndExportStatus", matches.Count, reviews.ExportDirectory);if(showingSet)_=ShowSet();}
 private static string TextureKey(string path)=>path.Replace('\\','/');
 private void Append(){for(var end=Math.Min(matches.Count,shown+500);shown<end;shown++)list.Items.Add(matches[shown]);}
}
