// Author: AAmistAI
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
namespace MistCore.Review;
public sealed record ReviewMark(string Kind,double X,double Y,double Width,double Height,string Text);
public sealed record ReviewAnnotationDocument(string SubjectId,string TexturePath,int Width,int Height,IReadOnlyList<ReviewMark> Marks);
public static class ReviewAnnotations
{
 private static string FileName(string id){if(id.Length!=64||id.Any(c=>!Uri.IsHexDigit(c)))throw new ArgumentException("Invalid review subject ID.");return id.ToLowerInvariant();}
 public static IReadOnlyList<ReviewMark> Load(string directory,string id)
 {
  var file=Path.Combine(directory,"annotations",FileName(id)+".json");return File.Exists(file)?JsonSerializer.Deserialize<ReviewAnnotationDocument>(File.ReadAllText(file))!.Marks:[];
 }
 public static void Save(string directory,ReviewAnnotationDocument document,byte[] texturePng,string stroke)
 {
  var name=FileName(document.SubjectId);if(document.Width<1||document.Height<1||document.Width>16384||document.Height>16384)throw new ArgumentException("Invalid annotation dimensions.");
  if(stroke.Length!=7||stroke[0]!='#'||stroke.Skip(1).Any(c=>!Uri.IsHexDigit(c)))throw new ArgumentException("Invalid annotation colour.");
  XNamespace ns="http://www.w3.org/2000/svg";var svg=new XElement(ns+"svg",new XAttribute("width",document.Width),new XAttribute("height",document.Height),new XAttribute("viewBox",$"0 0 {document.Width} {document.Height}"),new XElement(ns+"title",document.TexturePath),new XElement(ns+"image",new XAttribute("width",document.Width),new XAttribute("height",document.Height),new XAttribute("href","data:image/png;base64,"+Convert.ToBase64String(texturePng))));
  string N(double value){if(!double.IsFinite(value))throw new ArgumentException("Invalid annotation coordinate.");return value.ToString("0.###",CultureInfo.InvariantCulture);}
  foreach(var mark in document.Marks){XElement shape;
   if(mark.Kind=="circle"){if(mark.Width<=0||mark.Height<=0)throw new ArgumentException("Invalid circle size.");shape=new XElement(ns+"ellipse",new XAttribute("cx",N(mark.X+mark.Width/2)),new XAttribute("cy",N(mark.Y+mark.Height/2)),new XAttribute("rx",N(mark.Width/2)),new XAttribute("ry",N(mark.Height/2)),new XAttribute("fill","none"),new XAttribute("stroke",stroke),new XAttribute("stroke-width",N(Math.Max(1,document.Width/700.0))));}
   else if(mark.Kind is "mask" or "rectangle")
   {
    if(mark.Width<=0||mark.Height<=0)throw new ArgumentException("Invalid mark size.");
    shape=mark.Kind=="mask"?new XElement(ns+"ellipse",new XAttribute("cx",N(mark.X+mark.Width/2)),new XAttribute("cy",N(mark.Y+mark.Height/2)),new XAttribute("rx",N(mark.Width/2)),new XAttribute("ry",N(mark.Height/2)),new XAttribute("fill",stroke),new XAttribute("fill-opacity","0.3")):new XElement(ns+"rect",new XAttribute("x",N(mark.X)),new XAttribute("y",N(mark.Y)),new XAttribute("width",N(mark.Width)),new XAttribute("height",N(mark.Height)),new XAttribute("fill","none"),new XAttribute("stroke",stroke),new XAttribute("stroke-width",N(Math.Max(1,document.Width/700.0))));
   }
   else if(mark.Kind=="text")shape=new XElement(ns+"text",new XAttribute("x",N(mark.X)),new XAttribute("y",N(mark.Y)),new XAttribute("dominant-baseline","hanging"),new XAttribute("font-family","sans-serif"),new XAttribute("fill",stroke),new XAttribute("font-size",N(Math.Max(12,document.Width/55.0))),mark.Text);
   else throw new ArgumentException("Unknown annotation type.");svg.Add(shape);
  }
  var folder=Path.Combine(directory,"annotations");Directory.CreateDirectory(folder);
  void Write(string ext,string text){var file=Path.Combine(folder,name+ext);File.WriteAllText(file+".tmp",text);File.Move(file+".tmp",file,true);}
  Write(".json",JsonSerializer.Serialize(document,new JsonSerializerOptions{WriteIndented=true}));Write(".svg",svg.ToString());
 }
}
