// Author: AAmistAI
namespace MistCore.Blender;

/// <summary>A native game asset, with an optional caller-defined key. No equipment catalogue dependency.</summary>
public sealed record BlenderAsset(string Path,string Key="");

public static class BlenderRuntime
{
    public static string ScriptPath(string name)
    {
        if(name!=Path.GetFileName(name))throw new ArgumentException("Expected a Blender script filename.",nameof(name));
        var path=Path.Combine(AppContext.BaseDirectory,"Blender",name);
        if(!File.Exists(path))throw new FileNotFoundException("The shared Blender runtime script is missing.",path);
        return path;
    }
    public static bool IsExecutablePath(string? path) =>
        !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path)
        && string.Equals(Path.GetFileName(path), "blender.exe", StringComparison.OrdinalIgnoreCase)
        && File.Exists(path);

    public static string? FindInstalledExecutable()
    {
        var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Blender Foundation","Blender 4.3","blender.exe");
        return File.Exists(path)?path:null;
    }
}
