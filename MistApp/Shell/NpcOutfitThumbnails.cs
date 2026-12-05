// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using MistCore.Blender;
using MistModules.Npcs.Services;
using MistApp.Equipment;

namespace MistApp.Shell;

/// <summary>Shares the equipment piece cache and renders NPC-specific missing pieces with the same worker.</summary>
public sealed class NpcOutfitThumbnails
{
    private readonly string root=Path.Combine(Path.GetDirectoryName(BootPaths.AppDatabase)!,"npc-outfits");
    private readonly string equipment=Path.Combine(Path.GetDirectoryName(BootPaths.AppDatabase)!,"equipment");
    public async Task<BitmapSource?> FindAsync(string context,OutfitPiece piece)
    {
        if(piece.Path.Length==0)return null;
        return await Task.Run(()=>
        {
            foreach(var folder in new[]{root,equipment})
            {
                var found=PiecePreviewCache.Find(folder,context,new PreviewPart(piece.PreviewKey,piece.Path));if(found==null)continue;
                var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.UriSource=new Uri(Path.Combine(folder,found.Value.Image));bitmap.EndInit();bitmap.Freeze();return bitmap;
            }
            return null;
        });
    }
    public async Task GenerateAsync(string blender,string gameRoot,IEnumerable<(string Context,OutfitPiece Piece)> pieces,BlenderRenderJob job,IProgress<BlenderProgress> progress)
    {
        var entries=pieces.Where(p=>p.Piece.Path.Length>0).DistinctBy(p=>(p.Context,p.Piece.Path)).Select(p=>new{id="npc-outfit-piece",cells=new Dictionary<string,object>{[p.Context]=new{jobKey=PiecePreviewCache.Key(p.Context,new(p.Piece.PreviewKey,p.Piece.Path)),parts=new[]{new{part=p.Piece.PreviewKey,cdf=p.Piece.Path}}}}}).ToArray();
        if(entries.Length==0)throw new InvalidOperationException(UiText.Get("Npcs.OutfitNoAssetsToRender"));
        var output=Path.Combine(root,"images","pieces");Directory.CreateDirectory(output);var input=Path.Combine(output,"thumbnail-request.json");
        await File.WriteAllTextAsync(input,JsonSerializer.Serialize(new{gameRoot,output,width=PiecePreviewCache.Size,height=PiecePreviewCache.Size,catalogue=new{families=new[]{new{entries}}}}));
        await job.RunAsync(blender,input,output,progress);
    }
}
