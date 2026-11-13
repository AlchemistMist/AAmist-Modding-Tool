// Author: AAmistAI
using System.Xml.Linq;
using MistCore.Review;
using MistTests.Helpers;
namespace MistTests;
public sealed class ReviewAnnotationTests
{
 [Fact]public void SvgAndJsonPreserveCoordinatesTextAndCsvLinks()
 {
  var root=Path.Combine(Path.GetTempPath(),"mist-annotation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  try{
   var subject=ReviewSubject.Create("texture","objects/map.dds","family01","ar","Diffuse");var store=new ReviewStore(Path.Combine(root,"app.db"),"texture",root);store.Save(subject,"Original comment",[]);
   var theme=XDocument.Load(Path.Combine(ProjectTestHelper.RepoRoot,"MistApp","Themes","DarkTheme.xaml"));var color=theme.Descendants().First(e=>e.Attributes().Any(a=>a.Name.LocalName=="Key"&&a.Value=="Theme.PreviewPending")).Attribute("Color")!.Value;
   ReviewMark[] marks=[new("circle",10,20,30,40,""),new("text",5,6,0,0,"Fix <edge> & seam"),new("rectangle",2,3,20,30,""),new("mask",40,50,12,12,"")];ReviewAnnotations.Save(root,new(subject.Id,subject.Path,512,256,marks),[1,2,3],color);
   var svg=XDocument.Load(Path.Combine(root,"annotations",subject.Id+".svg"));Assert.Equal("0 0 512 256",svg.Root!.Attribute("viewBox")!.Value);Assert.Contains(svg.Descendants(),e=>e.Name.LocalName=="text"&&e.Value=="Fix <edge> & seam");Assert.Contains(svg.Descendants(),e=>e.Name.LocalName=="rect");Assert.Contains(svg.Descendants(),e=>e.Attribute("fill-opacity")?.Value=="0.3");Assert.Equal(marks,ReviewAnnotations.Load(root,subject.Id));store.Export();Assert.Contains("annotations/"+subject.Id+".svg",File.ReadAllText(Path.Combine(root,"review.csv")));Assert.Equal("Original comment",store.Read(subject.Id).Comment);
   Assert.Throws<ArgumentException>(()=>ReviewAnnotations.Load(root,"../outside"));
  }finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
 }
}
