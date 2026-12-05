// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MistCore.Review;
namespace MistApp.Equipment;
// Shared texture coordinates keep pan, zoom and annotations aligned in both panes.
public sealed class TextureReviewCanvas:DockPanel
{
 private readonly WrapPanel tools=new(){Margin=new Thickness(3)},zoomTools=new(){Margin=new Thickness(3,0,3,3)};
 private readonly CheckBox fitImage=new(){Content=UiText.Get("Equipment.Canvas.FitImageToggle"),IsChecked=false,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0),ToolTip=UiText.Get("Equipment.Canvas.FitNewImageHint")};
 private readonly Grid panes=new(),viewport=new(){ClipToBounds=true};private readonly TextBlock zoom=new(){Margin=new Thickness(5)},help=new(){Text=UiText.Get("Equipment.Canvas.MarkAreaControlsHint"),TextWrapping=TextWrapping.Wrap};
 private readonly TextBox note=new(){Width=130,Text=UiText.Get("Equipment.TextureReview.DefaultAnnotationText")};private readonly Slider size=new(){Minimum=2,Maximum=160,Value=24,Width=90,ToolTip=UiText.Get("Equipment.Canvas.BrushSizeHint")};
 private readonly List<(Border View,Canvas Surface,Canvas Marks)> views=[];private readonly List<Button> editTools=[];
 private readonly List<ReviewMark> marks=[];private readonly Stack<ReviewMark[]> undo=new(),redo=new();
 private BitmapSource? original;private ReviewSubject? subject;private ReviewStore? store;private Geometry? uvGeometry;
 private string mode="Pan";private bool editable,dirty,dragging,initialLayoutPending;private Point start,last;private Border? active;private double scale=1,x,y;private ReviewMark? draft;
 public TextureReviewCanvas()
 {
  DockPanel.SetDock(tools,Dock.Top);Children.Add(tools);DockPanel.SetDock(zoomTools,Dock.Top);Children.Add(zoomTools);DockPanel.SetDock(help,Dock.Bottom);Children.Add(help);viewport.Children.Add(panes);Children.Add(viewport);
  void Tool(string label,Action action,bool edit=false,Panel? target=null){var b=new Button{Content=label,Margin=new Thickness(2)};b.Click+=(_,_)=>{Finish();action();};(target??tools).Children.Add(b);if(edit)editTools.Add(b);}
  foreach(var m in new[]{"Pan","Circle","Rectangle","Mask","Erase","Text"}){var selected=m;Tool(ToolLabel(m),()=>{mode=selected;UpdateHelp();},m!="Pan");}
  tools.Children.Add(note);tools.Children.Add(size);Tool(UiText.Get("Equipment.Annotation.UndoButton"),()=>{if(undo.Count>0){redo.Push(marks.ToArray());Restore(undo.Pop());}},true);Tool(UiText.Get("Equipment.Canvas.RedoButton"),()=>{if(redo.Count>0){undo.Push(marks.ToArray());Restore(redo.Pop());}},true);
  Tool(UiText.Get("Equipment.Canvas.SaveMarksButton"),()=>{try{Save();}catch(Exception ex){help.Text=ex.Message;}},true);Tool(UiText.Get("Equipment.Annotation.FitViewButton"),Fit,target:zoomTools);Tool("100%",ActualSize,target:zoomTools);zoomTools.Children.Add(zoom);zoomTools.Children.Add(fitImage);
  SizeChanged+=(_,_)=>{if(original!=null)Transform();};
 }
 private static string ToolLabel(string mode) => mode switch
 {
  "Pan" => UiText.Get("Equipment.Annotation.PanTool"),
  "Circle" => UiText.Get("Equipment.Annotation.CircleTool"),
  "Rectangle" => UiText.Get("Equipment.Canvas.RectangleTool"),
  "Mask" => UiText.Get("Equipment.Canvas.MaskTool"),
  "Erase" => UiText.Get("Equipment.Canvas.EraseTool"),
  "Text" => UiText.Get("Equipment.Annotation.TextTool"),
  _ => mode
 };
 private Brush? Brush(string key)=>TryFindResource(key) as Brush;
 private void UpdateHelp()=>help.Text=UiText.Format("Equipment.Canvas.AnnotationControlsAndHint", ToolLabel(mode), UiText.Get(editable ? "Equipment.Canvas.MarkOrPanHint" : "Equipment.Canvas.EnableEditingToMarkHint"));
 public void SetEditable(bool value){Finish();editable=value;foreach(var b in editTools)b.IsEnabled=value;note.IsEnabled=size.IsEnabled=value;if(!value)mode="Pan";UpdateHelp();}
 public void SetSourceSelector(UIElement selector){Panel.SetZIndex(selector,10);viewport.Children.Add(selector);}
 public void SetUv(Geometry? geometry){uvGeometry=geometry;Draw();}
 public void Clear(){Finish();if(Mouse.Captured is DependencyObject captured&&IsAncestorOf(captured))Mouse.Capture(null);original=null;subject=null;scale=1;x=y=0;initialLayoutPending=true;marks.Clear();undo.Clear();redo.Clear();views.Clear();panes.Children.Clear();panes.ColumnDefinitions.Clear();zoom.Text="";dirty=false;}
 public void Load(BitmapSource bitmap,BitmapSource? updated,ReviewSubject target,ReviewStore reviews,bool canEdit)
 {
  Clear();original=bitmap;subject=target;store=reviews;marks.AddRange(ReviewAnnotations.Load(reviews.ExportDirectory,target.Id));uvGeometry=null;
  AddPane(UiText.Get("Equipment.Canvas.OriginalPaneTitle"),bitmap);if(updated!=null)AddPane(UiText.Get("Equipment.Canvas.AgentUpdatePaneTitle"),updated);SetEditable(canEdit);Draw();ApplyLoadZoom();
 }
 private void AddPane(string label,BitmapSource bitmap)
 {
  var index=views.Count;panes.ColumnDefinitions.Add(new());var panel=new DockPanel{Margin=new Thickness(2)};var title=new TextBlock{Text=label,Margin=new Thickness(5),FontWeight=FontWeights.Bold};DockPanel.SetDock(title,Dock.Top);panel.Children.Add(title);
  var surface=new Canvas{Width=original!.PixelWidth,Height=original.PixelHeight,IsHitTestVisible=false,ClipToBounds=true};surface.Children.Add(new Image{Source=bitmap,Width=surface.Width,Height=surface.Height,Stretch=Stretch.Fill});var layer=new Canvas{Width=surface.Width,Height=surface.Height,IsHitTestVisible=false};surface.Children.Add(layer);
  var view=new Border{ClipToBounds=true,Background=Brush("Theme.Background"),Child=surface};surface.HorizontalAlignment=HorizontalAlignment.Left;surface.VerticalAlignment=VerticalAlignment.Top;panel.Children.Add(view);Grid.SetColumn(panel,index);panes.Children.Add(panel);views.Add((view,surface,layer));
  view.MouseWheel+=(_,e)=>{if(original==null)return;Finish();var p=e.GetPosition(view);var next=Math.Clamp(scale*(e.Delta>0?1.15:1/1.15),.02,40);x=p.X-(p.X-x)*next/scale;y=p.Y-(p.Y-y)*next/scale;initialLayoutPending=false;scale=next;Transform();e.Handled=true;};
  view.MouseLeftButtonDown+=(_,e)=>{if(original==null)return;active=view;start=PointOn(e.GetPosition(view));last=e.GetPosition(view);if(mode!="Pan"&&!editable)return;
   if(mode=="Text"){Snapshot();marks.Add(new("text",start.X,start.Y,0,0,note.Text));dirty=true;Draw();return;}
   if(mode!="Pan")Snapshot();dragging=true;view.CaptureMouse();if(mode=="Mask")Mask(start,start);if(mode=="Erase")Erase(start);e.Handled=true;};
  view.MouseMove+=(_,e)=>{if(!dragging||active!=view)return;var p=e.GetPosition(view);var logical=PointOn(p);if(mode=="Pan"){x+=p.X-last.X;y+=p.Y-last.Y;Transform();}else if(mode=="Mask")Mask(PointOn(last),logical);else if(mode=="Erase")Erase(logical);else{draft=new(mode=="Circle"?"circle":"rectangle",Math.Min(start.X,logical.X),Math.Min(start.Y,logical.Y),Math.Abs(start.X-logical.X),Math.Abs(start.Y-logical.Y),"");Draw();}last=p;};
  view.MouseLeftButtonUp+=(_,e)=>{Finish();e.Handled=true;};view.LostMouseCapture+=(_,_)=>Finish();view.SizeChanged+=(_,_)=>{if(initialLayoutPending)ApplyLoadZoom();};
 }
 private Point PointOn(Point p)=>new(Math.Clamp((p.X-x)/scale,0,original!.PixelWidth),Math.Clamp((p.Y-y)/scale,0,original!.PixelHeight));
 private void Snapshot(){undo.Push(marks.ToArray());redo.Clear();}
 private void Restore(ReviewMark[] saved){marks.Clear();marks.AddRange(saved);dirty=true;Draw();}
 private void Mask(Point a,Point b){var distance=(b-a).Length;var steps=Math.Max(1,(int)Math.Ceiling(distance/Math.Max(1,size.Value/4)));for(int i=0;i<=steps;i++){var p=a+(b-a)*(i/(double)steps);marks.Add(new("mask",p.X-size.Value/2,p.Y-size.Value/2,size.Value,size.Value,""));}dirty=true;Draw();}
 private void Erase(Point p)
 {
  var radius=size.Value/2;var removed=marks.RemoveAll(m=>m.Kind=="mask"&&Math.Pow(m.X+m.Width/2-p.X,2)+Math.Pow(m.Y+m.Height/2-p.Y,2)<=Math.Pow(radius+m.Width/2,2));
  var hit=marks.FindLastIndex(m=>m.Kind!="mask"&&(m.Kind=="text"?Math.Abs(m.X-p.X)<50&&Math.Abs(m.Y-p.Y)<30:p.X>=m.X&&p.X<=m.X+m.Width&&p.Y>=m.Y&&p.Y<=m.Y+m.Height));
  if(hit>=0){marks.RemoveAt(hit);removed++;}if(removed>0){dirty=true;Draw();}
 }

 private void Finish(){if(!dragging)return;dragging=false;var captured=active;active=null;if(draft is {Width:>1,Height:>1}){marks.Add(draft);dirty=true;}draft=null;captured?.ReleaseMouseCapture();Draw();}
 private void Transform(){foreach(var v in views)v.Surface.RenderTransform=new MatrixTransform(scale,0,0,scale,x,y);zoom.Text=UiText.Format("Equipment.Canvas.PreviewZoomPercentage", scale * 100);}
 private void ApplyLoadZoom(){if(fitImage.IsChecked==true)Fit();else ActualSize();}
 private void ActualSize()
 {
  if(original==null||views.Count==0)return;var v=views[0].View;scale=1;x=y=0;
  if(v.ActualWidth>0&&v.ActualHeight>0){initialLayoutPending=false;x=(v.ActualWidth-original.PixelWidth)/2;y=(v.ActualHeight-original.PixelHeight)/2;}
  Transform();
 }
 private void Fit(){if(original==null||views.Count==0)return;var v=views[0].View;if(v.ActualWidth<=0||v.ActualHeight<=0)return;initialLayoutPending=false;scale=Math.Min(v.ActualWidth/original.PixelWidth,v.ActualHeight/original.PixelHeight)*.95;x=(v.ActualWidth-original.PixelWidth*scale)/2;y=(v.ActualHeight-original.PixelHeight*scale)/2;Transform();}
 private void Draw()
 {
  if(original==null)return;foreach(var v in views){v.Marks.Children.Clear();if(uvGeometry!=null)v.Marks.Children.Add(new System.Windows.Shapes.Path{Data=uvGeometry,Stroke=Brush("Theme.Accent"),StrokeThickness=Math.Max(1,original.PixelWidth/1024.0)});
   foreach(var m in draft==null?marks:marks.Append(draft)){FrameworkElement shape;if(m.Kind=="text")shape=new TextBlock{Text=m.Text,FontSize=Math.Max(12,original.PixelWidth/55.0),Foreground=Brush("Theme.PreviewPending")};else{Shape s=m.Kind=="rectangle"?new Rectangle():new Ellipse();s.Width=m.Width;s.Height=m.Height;s.Stroke=Brush("Theme.PreviewPending");s.StrokeThickness=Math.Max(1,original.PixelWidth/700.0);if(m.Kind=="mask"){s.Fill=Brush("Theme.PreviewPending");s.Opacity=.3;}shape=s;}Canvas.SetLeft(shape,m.X);Canvas.SetTop(shape,m.Y);v.Marks.Children.Add(shape);}
  }
 }
 public void Save()
 {
  Finish();if(!dirty||original==null||subject==null||store==null)return;
  var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(original));using var stream=new MemoryStream();encoder.Save(stream);var color=((SolidColorBrush)Brush("Theme.PreviewPending")!).Color;
  ReviewAnnotations.Save(store.ExportDirectory,new(subject.Id,subject.Path,original.PixelWidth,original.PixelHeight,marks.ToArray()),stream.ToArray(),$"#{color.R:X2}{color.G:X2}{color.B:X2}");store.Export();dirty=false;help.Text=UiText.Get("Equipment.Canvas.MarksSavedStatus");
 }
}
