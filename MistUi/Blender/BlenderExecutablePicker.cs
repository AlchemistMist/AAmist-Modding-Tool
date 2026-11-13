// Author: AAmistAI
using MistCore.Blender;
namespace MistUi.Blender;

public static class BlenderExecutablePicker
{
    public static string? SelectExecutable()
    {
        var installed=BlenderRuntime.FindInstalledExecutable();if(installed!=null)return installed;
        var dialog=new Microsoft.Win32.OpenFileDialog{Title="Select Blender executable",Filter="Blender|blender.exe"};
        return dialog.ShowDialog()==true?dialog.FileName:null;
    }
}
