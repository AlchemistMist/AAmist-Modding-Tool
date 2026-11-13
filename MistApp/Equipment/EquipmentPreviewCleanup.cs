// Author: AAmistAI
using System.IO;
using MistCore.Blender;
namespace MistApp.Equipment;
public static class EquipmentPreviewCleanup
{
    public static void Run(string cacheRoot)
    {
        BlenderScratch.CleanupStale();
        var root=Path.GetFullPath(Path.Combine(cacheRoot,"images","sets"));
        if(!Directory.Exists(root)||(File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)return;
        // Only the old, explicitly identified per-window assembled-preview cache.
        // Shared piece and catalogue thumbnails are outside this directory.
        foreach(var directory in Directory.EnumerateDirectories(root))
            if(File.Exists(Path.Combine(directory,"request.json"))&&File.Exists(Path.Combine(directory,"thumbnail-manifest.json")))BlenderScratch.DeleteLegacyDirectory(root,directory);
    }
}
