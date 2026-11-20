// Author: AAmistAI
using System.Windows;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed partial class EquipmentSetEditor
{
    private void PickCategory(Entry entry,Action refresh)
    {
        Commit();var values=entry.Other.First(r=>r.Table=="crafts").Values;
        long? Id(string key)=>long.TryParse(CraftField.Format(values.GetValueOrDefault(key)),out var id)&&id>0?id:null;
        long.TryParse(CraftField.Format(values.GetValueOrDefault("skill_id")),out var skillId);
        var dialog=new CategoryEditorWindow(_service,_icons,entry.Original.IsNew?null:entry.Original.Id,skillId,
            new(Id("craft_c_category_id"),Id("craft_d_category_id")),assignment=>
            {
                values["craft_c_category_id"]=assignment.C;values["craft_d_category_id"]=assignment.D;
                if(!entry.Original.IsNew)entry.Original=entry.Original with { Records=entry.Original.Records.Select(r=>r.Table!="crafts"?r:r with
                    { Values=new(r.Values) { ["craft_c_category_id"]=assignment.C,["craft_d_category_id"]=assignment.D } }).ToList() };
            });
        dialog.Owner=Window.GetWindow(this);dialog.ShowDialog();refresh();
    }
    private void PickWorkbenches(Entry entry, Action refresh)
    {
        Commit();
        var values = entry.Other.First(r => r.Table == "crafts").Values;
        long.TryParse(CraftField.Format(values.GetValueOrDefault("skill_id")),out var skillId);
        var dialog = new WorkbenchEditorWindow(_service,_icons,entry.Original.IsNew ? null : entry.Original.Id,skillId,
            entry.Slot.ItemId,entry.Product.Name,entry.Product.IconFilename,entry.PendingPacks,()=>entry.PendingPacks.Clear());
        dialog.Owner=Window.GetWindow(this);dialog.ShowDialog();refresh();
    }
}
