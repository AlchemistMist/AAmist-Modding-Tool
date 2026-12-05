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
    private async Task Open(OutfitPackSummary pack,EntityDetail? unsaved=null)
    {
        loading=true;try
        {
            var detail=unsaved??await Task.Run(()=>service.Load(pack.Id));var users=unsaved==null?await Task.Run(()=>service.Users(pack.Id)):[];newPack=unsaved!=null;if(closed)return;
            selected=pack with{Users=users};original=detail;draft.Clear();grades.Clear();var record=detail.Records.Single(r=>r.Table==service.Table);
            foreach(var col in record.Columns.Where(c=>c.Name.EndsWith("_id"))){if(col.Name.Contains("grade"))grades[col.Name]=EntityValue.Number(record,col.Name).ToString();else draft[col.Name]=EntityValue.Number(record,col.Name);}
            setting=true;packName.Text=EntityValue.Format(record.Values["name"]);heading.Text=pack.Label;previewNpc=users.FirstOrDefault();setting=false;
            assembled.Clear();previewSourcePackId=null;previewContext=previewNpc?.Context??"";PreviewSelectionChanged?.Invoke();await BuildFields();dirty=newPack;PreviewSelectionChanged?.Invoke();
            _=LoadUsage();status.Text=users.Count==0?UiText.Get("Npcs.OutfitUnusedPackEditHint"):UiText.Get("Npcs.OutfitItemChangeInstructions");
        }catch(Exception ex){status.Text=ex.Message;}finally{setting=false;loading=false;}
    }
    private async Task BuildFields()
    {
        if(selected==null)return;var packId=selected.Id;var slots=draft.OrderBy(p=>p.Key is "belt_id" or "bracelet_id" or "necklace_id"?1:0).ToArray();var items=await Task.WhenAll(slots.Select(p=>Item(p.Value)));if(selected?.Id!=packId)return;
        fields.Children.Clear();
        for(var i=0;i<slots.Length;i++)
        {
            var slot=slots[i].Key;var item=items[i];var row=new Grid{Margin=new Thickness(4,4,4,4),MinHeight=44};
            foreach(var width in new[]{new GridLength(52),new GridLength(38),new GridLength(1,GridUnitType.Star),GridLength.Auto,new GridLength(30)})row.ColumnDefinitions.Add(new ColumnDefinition{Width=width});
            row.RowDefinitions.Add(new(){Height=new GridLength(24)});row.RowDefinitions.Add(new(){Height=new GridLength(19)});
            row.Children.Add(new TextBlock{Text=SlotName(slot),FontWeight=FontWeights.SemiBold,FontSize=11,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=SlotName(slot)});
            var iconData=item.Id==0?null:icons.Load(item.Icon);var image=new Image{Width=32,Height=32,Margin=new Thickness(2),Source=iconData==null?null:DdsBitmap.Create(iconData)};Grid.SetColumn(image,1);Grid.SetRowSpan(image,2);row.Children.Add(image);
            var name=new TextBlock{Text=item.Name,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,ToolTip=$"{item.Id}: {item.Name}"};Grid.SetColumn(name,2);row.Children.Add(name);
            var description=item.Describe(selected.Users);var asset=new TextBlock{Text=description.Text,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,ToolTip=description.Conflict?UiText.Format("Npcs.OutfitVariantAssetNameConflict", description.Text):description.Text};asset.SetResourceReference(TextBlock.ForegroundProperty,description.Conflict?"Theme.OutfitConflict":"Theme.TextDim");Grid.SetColumn(asset,2);Grid.SetRow(asset,1);Grid.SetColumnSpan(asset,3);row.Children.Add(asset);
            var gradeName=slot[..^3]+"_grade_id";
            if(grades.TryGetValue(gradeName,out var value))
            {
                var current=int.TryParse(value,out var parsed)?parsed:0;var box=new ComboBox{Width=46,Height=24,Margin=new Thickness(2,0,2,0),Padding=new Thickness(1),ToolTip=UiText.Get("Npcs.OutfitEquipmentGradeHint")};
                for(var grade=0;grade<=Math.Max(12,current);grade++){var label=new TextBlock{Text=grade.ToString()};label.SetResourceReference(TextBlock.ForegroundProperty,GradeKey(grade));box.Items.Add(new ComboBoxItem{Content=label,Tag=grade});}
                box.SelectedIndex=current;box.SetResourceReference(Control.BorderBrushProperty,GradeKey(current));
                box.SelectionChanged+=(_,_)=>{if(box.SelectedItem is ComboBoxItem choice&&choice.Tag is int grade){grades[gradeName]=grade.ToString();dirty=true;box.SetResourceReference(Control.BorderBrushProperty,GradeKey(grade));}};
                Grid.SetColumn(box,3);row.Children.Add(box);
            }
            var edit=new Button{Content=OutfitIcons.Pencil(),Width=26,Height=24,Padding=new Thickness(3),ToolTip=UiText.Get("Npcs.OutfitChooseOrRemoveItemHint")};Grid.SetColumn(edit,4);row.Children.Add(edit);
            edit.Click+=async(_,_)=>{if(IsBusy)return;var id=ItemPickerWindow.Pick(Window.GetWindow(this),database,icons,allowRemove:true);if(id==null)return;draft[slot]=id.Value;dirty=true;assembled.Clear();PreviewSelectionChanged?.Invoke();await BuildFields();RefreshCards();};
            var border=new Border{Child=row,BorderThickness=new Thickness(0,0,0,1)};border.SetResourceReference(Border.BorderBrushProperty,"Theme.BorderSubtle");fields.Children.Add(border);
        }
        RefreshRelated();
    }
    private static string GradeKey(int grade)=>grade is >=0 and <=5?$"Theme.OutfitGrade.{grade}":"Theme.Text";
    public static string SlotName(string slot)
    {
        var key = slot switch
        {
            "headgear_id" => "Npcs.OutfitSlotHead",
            "shirt_id" => "Npcs.OutfitSlotChest",
            "glove_id" => "Npcs.OutfitSlotGloves",
            "pants_id" => "Npcs.OutfitSlotLegs",
            "shoes_id" => "Npcs.OutfitSlotFeet",
            "back_id" => "Npcs.OutfitSlotCape",
            "cosplay_id" => "Npcs.OutfitSlotCosplay",
            "undershirt_id" => "Npcs.OutfitSlotUndershirt",
            "underpants_id" => "Npcs.OutfitSlotUnderpants",
            "backpack_id" => "Npcs.OutfitSlotBackpack",
            "stabilizer_id" => "Npcs.OutfitSlotStabilizer",
            "mainhand_id" => "Npcs.OutfitSlotMainHand",
            "offhand_id" => "Npcs.OutfitSlotOffHand",
            "ranged_id" => "Npcs.OutfitSlotRangedWeapon",
            "musical_id" => "Npcs.OutfitSlotMusicalInstrument",
            "belt_id" => "Npcs.OutfitSlotBelt",
            "bracelet_id" => "Npcs.OutfitSlotBracelet",
            "necklace_id" => "Npcs.OutfitSlotNecklace",
            _ => null
        };
        return key is null ? slot.Replace("_id", "") : UiText.Get(key);
    }
    private EntityRecord DraftRecord()
    {var record=original!.Records.Single(r=>r.Table==service.Table);var values=new Dictionary<string,object?>(record.Values);foreach(var pair in draft)values[pair.Key]=pair.Value;return record with{Values=values};}
    private async Task Save()
    {
        if(original==null||IsBusy)return;loading=true;try
        {
            var record=original.Records.Single(r=>r.Table==service.Table);var values=new Dictionary<string,long>(draft);
            foreach(var pair in grades){if(!long.TryParse(pair.Value,out var grade)||grade<0)throw new ArgumentException(UiText.Format("Npcs.OutfitGradeMustBeNonNegative", pair.Key));values[pair.Key]=grade;}
            values=values.Where(p=>p.Value!=EntityValue.Number(record,p.Key)).ToDictionary();var name=packName.Text;var inserting=newPack;var saved=await Task.Run(()=>inserting?service.InsertPack(original,name,values):service.SavePack(original,name,values));original=saved;dirty=false;newPack=false;
            var savedItems=new Dictionary<string,long>(draft);
            packCache.Remove(saved.Id);
            if(selected!=null)selected=selected with{Name=name,Items=savedItems};
            setting=true;
            try
            {
                if(inserting)
                {
                    var added=new OutfitPackSummary(saved.Id,name,selected?.Users??[],savedItems);
                    catalogue.Add(added);catalogue=catalogue.OrderBy(p=>p.Id).ToList();matches.Add(added);
                    resultCount.Text=UiText.Format("Npcs.OutfitMatchingPackCount", matches.Count);
                }
                else
                {
                    if(matches.FirstOrDefault(p=>p.Id==saved.Id) is {} match)
                        matches[matches.IndexOf(match)]=match with{Name=name,Items=savedItems};
                    var catIndex=catalogue.FindIndex(p=>p.Id==saved.Id);
                    if(catIndex>=0)catalogue[catIndex]=catalogue[catIndex] with{Name=name,Items=savedItems};
                }
            }
            finally{setting=false;}
            Reselect();
            heading.Text=$"#{saved.Id} - {name}";status.Text=UiText.Get("Npcs.OutfitPackSavedStatus");RefreshCards();
        }catch(Exception ex){status.Text=ex.Message;throw;}finally{loading=false;}
    }
    private async Task<bool> LeaveDraft()
    {
        if(IsBusy)return false;if(!dirty)return true;
        var discard=MessageBox.Show(UiText.Get("Npcs.OutfitDiscardPendingPackChanges"),UiText.Get("Npcs.OutfitEditorDialogTitle"),MessageBoxButton.YesNo)==MessageBoxResult.Yes;
        if(!discard)return false;
        if(newPack){setting=true;original=null;selected=null;newPack=false;dirty=false;draft.Clear();grades.Clear();fields.Children.Clear();packName.Text="";heading.Text="";previewNpc=null;spawnInfo.ItemsSource=null;assembled.Clear();setting=false;}
        else if(selected!=null)await Open(selected);
        RefreshCards();return true;
    }
    private async Task LoadUsage()
    {
        var pack=selected;var version=++usageVersion;if(pack==null)return;
        try{spawnRead??=Task.Run(spawners.Read);var locations=await spawnRead;if(closed||version!=usageVersion)return;
            spawnInfo.ItemsSource=NpcSpawnersService.Summarize(pack.Users,locations);
            if(spawners.Warnings.Count>0)status.Text=string.Join("; ",spawners.Warnings);
        }catch(Exception ex){status.Text=ex.Message;spawnRead=null;}
    }
}
