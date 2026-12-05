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
    private void Reselect(){setting=true;gallery.SelectedItem=matches.FirstOrDefault(p=>p.Id==selected?.Id);setting=false;}
    private async Task Initialize()
    {
        searching=true;try
        {
            status.Text=UiText.Get("Npcs.OutfitLoadingPackAndSpawnUsage");
            var readCatalogue=Task.Run(service.Catalogue);spawnRead=Task.Run(spawners.Read);await Task.WhenAll(readCatalogue,spawnRead);
            catalogue=await readCatalogue;locations=await spawnRead;IndexZones();BuildFilters();
        }catch(Exception ex){status.Text=ex.Message;}finally{searching=false;}
        await Search();
    }
    private async Task ReadSpawns()
    {
        if(IsBusy)return;searching=true;try{spawnRead=Task.Run(spawners.Read);locations=await spawnRead;IndexZones();BuildFilters();}finally{searching=false;}
    }
    private void IndexZones(){npcZones.Clear();foreach(var group in locations.GroupBy(l=>l.NpcId))npcZones[group.Key]=group.Select(l=>NpcSpawnersService.ZoneGroupName(l.Zone)).ToHashSet();}
    private void BuildFilters()
    {
        var prior=(zoneFilter.SelectedItem as ZoneChoice)?.Key??"";filtering=true;
        var choices=new List<ZoneChoice>{new("",UiText.Get("Npcs.OutfitAllZonesFilter"))};foreach(var zone in locations.Select(l=>NpcSpawnersService.ZoneGroupName(l.Zone)).Distinct().Order())
        {var count=catalogue.Count(p=>p.Users.Any(n=>npcZones.TryGetValue(n.Id,out var zones)&&zones.Contains(zone)));choices.Add(new(zone,UiText.Format("Npcs.OutfitZoneAndPackCount", NpcSpawnersService.DisplayZone(zone),count)));}
        zoneFilter.ItemsSource=choices;zoneFilter.SelectedItem=choices.FirstOrDefault(c=>c.Key==prior)??choices[0];BuildRaceChoices();filtering=false;
    }
    private void BuildRaceChoices()
    {
        var prior=(raceFilter.SelectedItem as RaceChoice)?.Code??"All races";var zone=(zoneFilter.SelectedItem as ZoneChoice)?.Key??"";
        var choices=new List<RaceChoice>{new("All races",UiText.Get("Npcs.OutfitAllRacesFilter"))};
        foreach(var code in NpcOutfitService.RaceCodes)
        {var count=catalogue.Count(p=>p.Users.Any(n=>n.RaceCode==code&&(zone.Length==0||npcZones.TryGetValue(n.Id,out var zones)&&zones.Contains(zone))));choices.Add(new(code,UiText.Format("Npcs.OutfitRaceAndPackCount", NpcOutfitService.RaceDisplayName(code),count)));}
        var wasFiltering=filtering;filtering=true;raceFilter.ItemsSource=choices;raceFilter.SelectedValue=prior;filtering=wasFiltering;
    }
    private Task Search()
    {
        if(searching||loading||closed)return Task.CompletedTask;
        query=search.Text.Trim();var zone=(zoneFilter.SelectedItem as ZoneChoice)?.Key??"";var race=(raceFilter.SelectedItem as RaceChoice)?.Code??"All races";
        matches=new(NpcOutfitService.Filter(catalogue,query,zone,race,npcZones));
        packCache.Clear();
        // Publish all summaries as one list. Virtualized cards load their own details and thumbnails.
        setting=true;gallery.ItemsSource=matches;setting=false;
        if(matches.Count>0)gallery.ScrollIntoView(matches[0]);
        resultCount.Text=zone.Length>0?UiText.Format("Npcs.OutfitMatchingPacksInZone", matches.Count,NpcSpawnersService.DisplayZone(zone)):UiText.Format("Npcs.OutfitMatchingPackCount",matches.Count);
        UpdateGalleryLayout();
        return Task.CompletedTask;
    }
    private void UpdateGalleryLayout()
    {
        galleryHeadings.Children.Clear();galleryHeadings.Visibility=Compact?Visibility.Collapsed:Visibility.Visible;
        galleryHeadings.Children.Add(new TextBlock{Width=34});foreach(var slot in GallerySlots)galleryHeadings.Children.Add(new TextBlock{Text=SlotName(slot),Width=90,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,3,0,3)});
        GalleryChanged?.Invoke();
    }
    private Task<EntityDetail> Pack(long id){if(!packCache.TryGetValue(id,out var task))packCache[id]=task=Task.Run(()=>service.Load(id));return task;}
    private Task<OutfitItem> Item(long id){if(!itemCache.TryGetValue(id,out var task))itemCache[id]=task=Task.Run(()=>service.Item(id));return task;}
    public async Task<List<(string Gender,OutfitPiece[] Pieces)>> CardPieces(OutfitPackSummary pack,string race)
    {
        await cardWork.WaitAsync();try
        {
            var detail=await Pack(pack.Id);var record=selected?.Id==pack.Id&&original!=null?DraftRecord():detail.Records.Single(r=>r.Table==service.Table);
            var slots=GallerySlots;var ids=slots.Select(slot=>EntityValue.Number(record,slot)).ToArray();var items=await Task.WhenAll(ids.Select(Item));
            return pack.Users.Where(n=>n.RaceCode==race).DistinctBy(n=>n.Gender).OrderBy(n=>n.Gender=="m"?0:1).Select(n=>(n.Gender,slots.Select((slot,i)=>new OutfitPiece(slot,ids[i],items[i].Name,items[i].Icon,Resolve(items[i],n))).ToArray())).ToList();
        }finally{cardWork.Release();}
    }
    private static string Resolve(OutfitItem item,OutfitNpc npc)=>item.Assets.FirstOrDefault(a=>a.Model==npc.Model)?.Path??item.Assets.FirstOrDefault(a=>a.Context==npc.Context&&a.Context.Length>0)?.Path??item.Assets.FirstOrDefault(a=>a.Model==0&&a.Context.Length==0)?.Path??"";
    public Task<System.Windows.Media.Imaging.BitmapSource?> Thumbnail(string context,OutfitPiece piece)=>thumbnails.FindAsync(context,piece);

    private sealed record RaceChoice(string Code,string Label);
    private sealed record ZoneChoice(string Key,string Label);
}
