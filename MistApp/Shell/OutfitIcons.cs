// Author: AAmistAI
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
namespace MistApp.Shell;
internal static class OutfitIcons
{
    public static FrameworkElement Pencil()=>Draw("M2,11 L1,15 5,14 14,5 10,1 Z M9,2 L13,6 M2,11 L5,14");
    public static FrameworkElement Camera(string brush="Theme.Text")=>Draw("M1,5 L5,5 6,2 10,2 11,5 15,5 15,14 1,14 Z M11,9 A3,3 0 1 1 5,9 A3,3 0 1 1 11,9",brush);
    private static FrameworkElement Draw(string data,string brush="Theme.Text"){var path=new Path{Data=Geometry.Parse(data),Width=14,Height=14,StrokeThickness=1.3,Stretch=Stretch.Uniform};path.SetResourceReference(Shape.StrokeProperty,brush);return path;}
}
