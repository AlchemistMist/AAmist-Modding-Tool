// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using System.Text.RegularExpressions;
namespace MistApp.Equipment;
public sealed partial class EquipmentStore
{
 private void MaterializeGenderTokens(List<EquipmentRow> rows,IEnumerable<EquipmentRow> targets)
 {
  var plan=EquipmentAssetPlanning.Create(rows,BaselineRows,SourceIndex).ToLookup(p=>(p.RowId,p.Slot));
  foreach(var row in targets)foreach(var slot in EquipmentAssetPlanning.CoreSlots)
   Property(slot)!.SetValue(row,string.Join(';',plan[(row.RowId,slot)].Select(p=>p.Gender+":"+p.SourceToken).Distinct().Order()));
 }
 private static (string Prefix,int Index,string Suffix,int Width) FamilyIndex(EquipmentRow row)
 {
  var match=Regex.Match(row.Family,@"^(.*?)([0-9]+)([a-z]?)$",RegexOptions.IgnoreCase);
  if(!match.Success||!int.TryParse(match.Groups[2].Value,out var index))throw new ArgumentException(UiText.Get("Equipment.Sorter.NumberedIndexRequiredError"));
  return(match.Groups[1].Value,index,match.Groups[3].Value,match.Groups[2].Length);
 }
 private static void InsertFamilyRow(List<EquipmentRow> rows,EquipmentRow anchor,string? placement)
 {
  if(placement is not ("above" or "below"))throw new ArgumentException(UiText.Get("Equipment.Sorter.ChooseAboveOrBelowError"));var key=FamilyIndex(anchor);var at=checked(key.Index+(placement=="below"?1:0));
  foreach(var row in rows){var match=Regex.Match(row.Family,@"^(.*?)([0-9]+)([a-z]?)$");if(!match.Success||!match.Groups[1].Value.Equals(key.Prefix,StringComparison.OrdinalIgnoreCase))continue;var value=FamilyIndex(row);if(value.Index>=at)row.Family=value.Prefix+checked(value.Index+1).ToString("D"+value.Width,CultureInfo.InvariantCulture)+value.Suffix;}
  rows.Add(new(){RowId=Guid.NewGuid().ToString("N"),Family=key.Prefix+at.ToString("D"+key.Width,CultureInfo.InvariantCulture)});
 }
 private List<(string Token,List<(string Context,System.Text.Json.Nodes.JsonNode Part)> Extra)> TakeGender(List<EquipmentRow> rows,EquipmentRow row,string gender)
 {
  return EquipmentAssetPlanning.Create(rows,BaselineRows,SourceIndex).Where(p=>p.RowId==row.RowId&&p.Gender==gender).Select(p=>Take(row,p.SourceToken,p.Gender)).ToList();
 }
 private void ReorderGenderFamily(List<EquipmentRow> rows,EquipmentRow source,EquipmentRow target,string? gender,string? placement)
 {
  if(gender is not ("m" or "f" or "both"))throw new ArgumentException(UiText.Get("Equipment.Sorter.ChooseGenderGroupError"));if(placement is not ("above" or "below" or "at"))throw new ArgumentException(UiText.Get("Equipment.Sorter.ChooseAboveOrBelowError"));if(source==target)return;
  var key=FamilyIndex(source);if(!FamilyIndex(target).Prefix.Equals(key.Prefix,StringComparison.OrdinalIgnoreCase))throw new ArgumentException(UiText.Get("Equipment.Sorter.ReorderWithinSameFamilyError"));
  var group=rows.Select(r=>(Row:r,Match:Regex.Match(r.Family,@"^(.*?)[0-9]+[a-z]?$"))).Where(p=>p.Match.Success&&p.Match.Groups[1].Value.Equals(key.Prefix,StringComparison.OrdinalIgnoreCase)).Select(p=>p.Row).OrderBy(r=>FamilyIndex(r).Index).ThenBy(r=>FamilyIndex(r).Suffix,StringComparer.OrdinalIgnoreCase).ThenBy(r=>r.Family,StringComparer.OrdinalIgnoreCase).ToList();
  var order=group.ToList();var targetIndex=group.IndexOf(target);order.Remove(source);order.Insert(placement=="at"?targetIndex:order.IndexOf(target)+(placement=="below"?1:0),source);
  if(order.SequenceEqual(group))return;
  if(gender=="both"){var names=group.Select(r=>r.Family).ToArray();for(int i=0;i<order.Count;i++)order[i].Family=names[i];return;}
  MaterializeGenderTokens(rows,group);
  var plan=EquipmentAssetPlanning.Create(rows,BaselineRows,SourceIndex).Where(p=>p.Gender==gender).ToLookup(p=>p.RowId);var chunks=group.ToDictionary(r=>r.RowId,r=>plan[r.RowId].Select(p=>Take(r,p.SourceToken,gender)).ToList());
  for(int i=0;i<group.Count;i++)foreach(var piece in chunks[order[i].RowId])Put(group[i],piece);
 }
 private void RenameGenderFamily(List<EquipmentRow> rows,EquipmentRow source,string name,string gender,bool swap)
 {
  if(gender is not ("m" or "f"))throw new ArgumentException(UiText.Get("Equipment.Sorter.ChooseOneGenderError"));var target=rows.FirstOrDefault(r=>r.Family.Equals(name,StringComparison.OrdinalIgnoreCase));
  if(target==source)return;if(target==null){target=new(){RowId=Guid.NewGuid().ToString("N"),Family=name};rows.Add(target);}
  MaterializeGenderTokens(rows,new[]{source,target});
  var occupied=EquipmentAssetPlanning.Create(rows,BaselineRows,SourceIndex).Any(p=>p.RowId==target.RowId&&p.Gender==gender);if(occupied&&!swap)throw new ArgumentException(UiText.Get("Equipment.Sorter.OccupiedGenderGroupUseSwapError"));
  var pieces=TakeGender(rows,source,gender);var others=TakeGender(rows,target,gender);foreach(var p in pieces)Put(target,p);foreach(var p in others)Put(source,p);
 }
}
