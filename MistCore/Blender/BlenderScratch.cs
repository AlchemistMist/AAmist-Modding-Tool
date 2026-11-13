// Author: AAmistAI
using System.Diagnostics;
using System.IO;
namespace MistCore.Blender;

/// <summary>Private command, metrics and optional snapshot files for one Blender session.</summary>
public sealed class BlenderScratch : IDisposable
{
    private static readonly string ScratchRoot=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"MistModdingTool","BlenderSessions"));
    private static readonly HashSet<string> Pending=[];
    private static readonly object Gate=new();
    public string DirectoryPath {get;}
    static BlenderScratch()
    {
        AppDomain.CurrentDomain.ProcessExit+=(_,_)=>
        {
            string[] paths;lock(Gate)paths=Pending.ToArray();
            foreach(var path in paths)TryDelete(ScratchRoot,path);
        };
    }
    public BlenderScratch()
    {
        DirectoryPath=Path.Combine(ScratchRoot,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);File.WriteAllText(Path.Combine(DirectoryPath,".mist-blender-session"),"AAmistAI");
        lock(Gate)Pending.Add(DirectoryPath);
    }
    public static string ReadImage(string directory,string relative)
    {
        var path=Path.GetFullPath(Path.Combine(directory,relative));
        if(!path.StartsWith(Path.GetFullPath(directory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||Path.GetExtension(path)!=".png")
            throw new InvalidDataException("Invalid temporary preview image path.");
        return "data:image/png;base64,"+Convert.ToBase64String(File.ReadAllBytes(path));
    }
    public void Dispose()
    {
        if(TryDelete(ScratchRoot,DirectoryPath))lock(Gate)Pending.Remove(DirectoryPath);
    }
    internal static bool TryDelete(string root,string target)
    {
        // Check the absolute deletion target and do not follow directory junctions.
        root=Path.GetFullPath(root);target=Path.GetFullPath(target);
        if(!target.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!Guid.TryParseExact(Path.GetFileName(target),"N",out _))return false;
        if(!Directory.Exists(target))return true;
        try
        {
            var directories=new Stack<string>();directories.Push(root);directories.Push(target);
            while(directories.TryPop(out var directory))
            {
                if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)return false;
                if(directory==root)continue;
                foreach(var entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    var attributes=File.GetAttributes(entry);
                    if((attributes&FileAttributes.ReparsePoint)!=0)return false;
                    if((attributes&FileAttributes.Directory)!=0)directories.Push(entry);
                }
            }
            Directory.Delete(target,true);return true;
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    public static bool DeleteLegacyDirectory(string root,string target)
    {
        if(!File.Exists(Path.Combine(target,"request.json"))||!File.Exists(Path.Combine(target,"thumbnail-manifest.json")))return false;
        return TryDelete(root,target);
    }
    public static void CleanupStale()
    {
        var processes=Process.GetProcessesByName("MistApp");
        try{if(processes.Any(p=>p.Id!=Environment.ProcessId))return;}
        finally{foreach(var process in processes)process.Dispose();}
        if(Directory.Exists(ScratchRoot)&&(File.GetAttributes(ScratchRoot)&FileAttributes.ReparsePoint)==0)
            foreach(var directory in Directory.EnumerateDirectories(ScratchRoot))
            {
                bool active;lock(Gate)active=Pending.Contains(directory);
                if(!active&&File.Exists(Path.Combine(directory,".mist-blender-session")))TryDelete(ScratchRoot,directory);
            }
    }
}
