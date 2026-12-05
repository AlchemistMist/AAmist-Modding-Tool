// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using MistApp.Equipment;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;
using MistModules.Items.Layout;
using MistModules.Npcs.Services;
using MistUi.Blender;
namespace MistApp.Shell;

public sealed partial class NpcOutfitView
{
    public async Task AddPiece(OutfitPackSummary pack,string race,string gender,OutfitPiece piece)
    {
        if(IsBusy)return;if(selected?.Id!=pack.Id){if(!await LeaveDraft())return;await Open(pack);}
        var editedPack=selected;if(editedPack==null||editedPack.Id!=pack.Id)return;
        if(piece.Path.Length==0){status.Text=UiText.Get("Npcs.OutfitNoAssetForNpcContext");return;}
        var npc=editedPack.Users.FirstOrDefault(n=>n.Context==race+"_"+gender);if(npc==null)return;
        if(previewContext!=npc.Context||previewSourcePackId!=editedPack.Id){assembled.Clear();previewContext=npc.Context;previewNpc=npc;}
        previewSourcePackId=editedPack.Id;previewCaption.Text=UiText.Format("Npcs.OutfitBlenderPreviewContext", editedPack.Label,npc.Context);
        if(assembled.TryGetValue(piece.PreviewKey,out var existing)&&existing.Path==piece.Path)assembled.Remove(piece.PreviewKey);
        else assembled[piece.PreviewKey]=new(piece.Path,piece.PreviewKey);
        PreviewSelectionChanged?.Invoke();await Render();
    }
    public async Task ShowPack(OutfitPackSummary pack,string race,string gender)
    {
        if(IsBusy)return;if(selected?.Id!=pack.Id){if(!await LeaveDraft())return;await Open(pack);}
        if(selected?.Id!=pack.Id)return;
        var npc=selected?.Users.FirstOrDefault(n=>n.RaceCode==race&&n.Gender==gender);if(npc==null){status.Text=UiText.Get("Npcs.OutfitNoMatchingRaceAndGender");return;}
        previewNpc=npc;
        await ShowOutfit();
    }
    private void RefreshRelated()
    {
        relatedPacks.SetContext(catalogue,selected?.Id,draft,selected?.Users??[],selected==null?"":CardRace(selected));
    }
    private async Task PreviewRelated(OutfitPackSummary pack,OutfitNpc npc)
    {
        if(IsBusy||closed)return;loading=true;
        try
        {
            // Read a separate snapshot. Never open/select this pack in the editor or change its draft.
            var detail=await Task.Run(()=>service.Load(pack.Id));var record=detail.Records.Single(r=>r.Table==service.Table);
            var pieces=await Task.Run(()=>service.Pieces(record,npc));if(closed)return;
            assembled.Clear();foreach(var piece in pieces.Where(p=>p.Path.Length>0))assembled[piece.PreviewKey]=new(piece.Path,piece.PreviewKey);
            previewSourcePackId=pack.Id;previewContext=npc.Context;previewCaption.Text=UiText.Format("Npcs.OutfitRelatedPreviewContext", pack.Label,npc.Context);PreviewSelectionChanged?.Invoke();await Render();
        }catch(Exception ex){status.Text=ex.Message;throw;}finally{loading=false;}
    }

    private async Task ShowOutfit()
    {
        if(original==null||previewNpc is not OutfitNpc npc||IsBusy)return;var record=DraftRecord();var pieces=await Task.Run(()=>service.Pieces(record,npc));assembled.Clear();foreach(var piece in pieces.Where(p=>p.Path.Length>0))assembled[piece.PreviewKey]=new(piece.Path,piece.PreviewKey);previewContext=npc.Context;previewSourcePackId=selected?.Id;previewCaption.Text=UiText.Format("Npcs.OutfitBlenderPreviewContext", selected?.Label,npc.Context);PreviewSelectionChanged?.Invoke();await Render();
    }
    private async Task Render()
    {
        if(rendering||closed)return;var executable=BlenderExecutablePicker.SelectExecutable();if(executable==null)return;rendering=true;
        try{viewport.PrepareFrame();status.Text=UiText.Get("Npcs.OutfitUpdatingBlenderPreview");string[] warnings=[];await native.UpdateAsync(executable,BootPaths.GameAssetsDir,assembled.Values.ToArray(),true,w=>warnings=w,snapshot:false);status.Text=warnings.Length==0?UiText.Get("Npcs.OutfitPreviewReadyControlsHint"):string.Join("; ",warnings);}catch(Exception ex){status.Text=ex.Message;}finally{viewport.FinishFrame();rendering=false;}
    }
    private async Task Generate()
    {
        if(IsBusy||original==null||selected==null)return;var executable=BlenderExecutablePicker.SelectExecutable();if(executable==null)return;
        thumbnailJob=new();try{var record=DraftRecord();var models=selected.Users.DistinctBy(n=>n.Context).ToList();var pieces=await Task.Run(()=>models.SelectMany(n=>service.Pieces(record,n).Select(p=>(n.Context,p))).ToArray());
            await thumbnails.GenerateAsync(executable,BootPaths.GameAssetsDir,pieces,thumbnailJob,new Progress<BlenderProgress>(p=>status.Text=UiText.Format("Npcs.OutfitThumbnailGenerationProgress", p.Processed,p.Total,p.Failed)));RefreshCards();status.Text=UiText.Get("Npcs.OutfitThumbnailsUpdatedStatus");
        }finally{thumbnailJob=null;}
    }

    private void OnClosed(object? sender,EventArgs e){closed=true;thumbnailJob?.Cancel();native.Stop();viewport.Dispose();native.Dispose();if(owner!=null)owner.Closed-=OnClosed;}
}
