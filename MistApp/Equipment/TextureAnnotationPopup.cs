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
public sealed class TextureAnnotationPopup:Grid
{
 private readonly Canvas surface=new(){HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top},marksLayer=new();private readonly Border viewport=new(){ClipToBounds=true};private readonly TextBox text=new(){Width=220,Text=UiText.Get("Equipment.TextureReview.DefaultAnnotationText")};private readonly TextBlock status=new();
 private readonly List<ReviewMark> marks;private readonly BitmapSource bitmap;private readonly ReviewSubject subject;private readonly ReviewStore reviews;private readonly Action close;
 private string mode="Pan";private Point start,last;private bool dragging,dirty;private double scale=1,x,y;private Ellipse? draft;
 public TextureAnnotationPopup(BitmapSource bitmap,ReviewSubject subject,ReviewStore reviews,bool editable,Action close,Geometry? uvGeometry=null)
 {
  this.bitmap=bitmap;this.subject=subject;this.reviews=reviews;this.close=close;marks=ReviewAnnotations.Load(reviews.ExportDirectory,subject.Id).ToList();
  Background=Brush("Theme.AnnotationScrim");Focusable=true;var panel=new DockPanel{Margin=new Thickness(24),Background=Brush("Theme.PanelBackground")};Children.Add(panel);
  var tools=new WrapPanel{Margin=new Thickness(6)};DockPanel.SetDock(tools,Dock.Top);panel.Children.Add(tools);
  void Button(string label,Action action,bool enabled=true){var b=new Button{Content=label,Margin=new Thickness(3),IsEnabled=enabled};b.Click+=(_,_)=>action();tools.Children.Add(b);}
  Button(UiText.Get("Equipment.Annotation.PanTool"),()=>mode="Pan");Button(UiText.Get("Equipment.Annotation.CircleTool"),()=>mode="Circle",editable);Button(UiText.Get("Equipment.Annotation.TextTool"),()=>mode="Text",editable);tools.Children.Add(text);Button(UiText.Get("Equipment.Annotation.UndoButton"),()=>{if(marks.Count>0){marks.RemoveAt(marks.Count-1);dirty=true;Draw();}},editable);Button(UiText.Get("Equipment.Annotation.SaveSvgButton"),Save,editable);Button(UiText.Get("Equipment.Annotation.FitViewButton"),Fit);Button(UiText.Get("Common.Close"),ClosePopup);
  status.Text=editable?UiText.Get("Equipment.Annotation.EditInteractionHint"):UiText.Get("Equipment.Annotation.ReadOnlyInteractionHint");status.Margin=new Thickness(6);DockPanel.SetDock(status,Dock.Bottom);panel.Children.Add(status);
  surface.Width=bitmap.PixelWidth;surface.Height=bitmap.PixelHeight;surface.ClipToBounds=true;surface.Children.Add(new Image{Source=bitmap,Width=surface.Width,Height=surface.Height,IsHitTestVisible=false});marksLayer.Width=surface.Width;marksLayer.Height=surface.Height;marksLayer.IsHitTestVisible=false;if(uvGeometry!=null){var wire=new System.Windows.Shapes.Path{Data=uvGeometry,Stroke=Brush("Theme.Accent"),StrokeThickness=Math.Max(1,bitmap.PixelWidth/1024.0),IsHitTestVisible=false};surface.Children.Add(wire);var toggle=new CheckBox{Content="UV",IsChecked=true,Margin=new Thickness(5)};toggle.Checked+=(_,_)=>wire.Visibility=Visibility.Visible;toggle.Unchecked+=(_,_)=>wire.Visibility=Visibility.Hidden;tools.Children.Add(toggle);}surface.Children.Add(marksLayer);viewport.Child=surface;viewport.Background=Brush("Theme.Background");panel.Children.Add(viewport);
  viewport.MouseWheel+=(_,e)=>{var p=e.GetPosition(viewport);var next=Math.Clamp(scale*(e.Delta>0?1.15:1/1.15),.02,40);x=p.X-(p.X-x)*next/scale;y=p.Y-(p.Y-y)*next/scale;scale=next;Transform();e.Handled=true;};
  viewport.MouseLeftButtonDown+=(_,e)=>{var p=e.GetPosition(surface);if(mode=="Text"){marks.Add(new("text",p.X,p.Y,0,0,text.Text));dirty=true;Draw();return;}dragging=true;start=p;last=e.GetPosition(viewport);viewport.CaptureMouse();if(mode=="Circle"){draft=new Ellipse{Stroke=Brush("Theme.PreviewPending"),StrokeThickness=StrokeWidth};marksLayer.Children.Add(draft);}e.Handled=true;};
  viewport.MouseMove+=(_,e)=>{if(!dragging)return;if(mode=="Pan"){var p=e.GetPosition(viewport);x+=p.X-last.X;y+=p.Y-last.Y;last=p;Transform();}else if(draft!=null){var p=e.GetPosition(surface);Canvas.SetLeft(draft,Math.Min(start.X,p.X));Canvas.SetTop(draft,Math.Min(start.Y,p.Y));draft.Width=Math.Abs(p.X-start.X);draft.Height=Math.Abs(p.Y-start.Y);}};
  viewport.MouseLeftButtonUp+=(_,e)=>{if(!dragging)return;dragging=false;viewport.ReleaseMouseCapture();if(draft!=null){if(draft.Width>1&&draft.Height>1){marks.Add(new("circle",Canvas.GetLeft(draft),Canvas.GetTop(draft),draft.Width,draft.Height,""));dirty=true;}draft=null;Draw();}e.Handled=true;};
  viewport.LostMouseCapture+=(_,_)=>{if(!dragging)return;dragging=false;if(draft!=null){draft=null;Draw();}};
  MouseDown+=(_,e)=>{if(e.OriginalSource==this)ClosePopup();};PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){ClosePopup();e.Handled=true;}};Loaded+=(_,_)=>{Draw();Fit();Focus();};
 }
 private Brush? Brush(string key)=>TryFindResource(key) as Brush;
 private double StrokeWidth=>Math.Max(1,bitmap.PixelWidth/700.0);
 private void Transform()=>surface.RenderTransform=new MatrixTransform(scale,0,0,scale,x,y);
 private void Fit(){scale=Math.Min(viewport.ActualWidth/bitmap.PixelWidth,viewport.ActualHeight/bitmap.PixelHeight)*.95;x=(viewport.ActualWidth-bitmap.PixelWidth*scale)/2;y=(viewport.ActualHeight-bitmap.PixelHeight*scale)/2;Transform();}
 private void Draw(){marksLayer.Children.Clear();foreach(var m in marks){FrameworkElement shape=m.Kind=="circle"?new Ellipse{Width=m.Width,Height=m.Height,Stroke=Brush("Theme.PreviewPending"),StrokeThickness=StrokeWidth}:new TextBlock{Text=m.Text,FontSize=Math.Max(12,bitmap.PixelWidth/55.0),Foreground=Brush("Theme.PreviewPending")};Canvas.SetLeft(shape,m.X);Canvas.SetTop(shape,m.Y);marksLayer.Children.Add(shape);}}
 public void Save()
 {
  if(!dirty)return;
  var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=new MemoryStream();encoder.Save(stream);
  var color=((SolidColorBrush)Brush("Theme.PreviewPending")!).Color;var rgb=$"#{color.R:X2}{color.G:X2}{color.B:X2}";
  ReviewAnnotations.Save(reviews.ExportDirectory,new(subject.Id,subject.Path,bitmap.PixelWidth,bitmap.PixelHeight,marks),stream.ToArray(),rgb);
  var old=reviews.Read(subject.Id);reviews.Save(subject,old.Comment,old.Flags);dirty=false;status.Text=UiText.Get("Equipment.Annotation.SavedSvgForReviewStatus");
 }
 private void ClosePopup(){try{Save();close();}catch(Exception ex){status.Text=UiText.Format("Equipment.Annotation.SaveAnnotationsError", ex.Message);}}
}
