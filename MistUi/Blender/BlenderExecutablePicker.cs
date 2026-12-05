// Author: AAmistAI
using MistCore.Localisation;
using MistCore.Blender;
namespace MistUi.Blender;

public static class BlenderExecutablePicker
{
    public static string? PreferredPath { get; set; }

    public static string? SelectExecutable()
    {
        if (BlenderRuntime.IsExecutablePath(PreferredPath)) return PreferredPath;
        if (string.IsNullOrEmpty(PreferredPath) && BlenderRuntime.FindInstalledExecutable() is { } installed)
            return installed;
        return Browse();
    }

    public static string? Browse(System.Windows.Window? owner = null)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Title=UiText.Get("Common.ChooseBlenderExecutableTitle"),Filter="Blender|blender.exe"};
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true ? dialog.FileName : null;
    }
}
