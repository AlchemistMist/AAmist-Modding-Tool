// Author: AAmistAI
using System.Text.Json;
namespace MistApp.Equipment;
internal sealed record EquipmentSourceOrigin(string Row,string Family,Dictionary<string,string[]> Files);
public sealed class EquipmentSourceIndex
{
 internal Dictionary<string,EquipmentSourceOrigin> Origins{get;}=new(StringComparer.OrdinalIgnoreCase);
 private readonly Dictionary<string,string[]> extraTokens=new();
 internal EquipmentSourceIndex(IReadOnlyList<EquipmentRow> baseline)
 {
  var paths=new Dictionary<string,(string Row,string Family,HashSet<string> Paths)>(StringComparer.OrdinalIgnoreCase);
  foreach(var row in baseline){using var cells=JsonDocument.Parse(row.SourceParts);foreach(var cell in cells.RootElement.EnumerateObject())foreach(var part in cell.Value.GetProperty("parts").EnumerateArray()){var path=part.GetProperty("cdf").GetString()!;var token=EquipmentAssetPlanning.Normalize(path);if(!paths.TryGetValue(token,out var value))value=(row.RowId,row.Family,new(StringComparer.OrdinalIgnoreCase));value.Paths.Add(path);paths[token]=value;}}
  foreach(var pair in paths)Origins[pair.Key]=new(pair.Value.Row,pair.Value.Family,pair.Value.Paths.GroupBy(EquipmentAssetPlanning.PathGender).Where(g=>g.Key.Length>0).ToDictionary(g=>g.Key,g=>g.Order().ToArray()));
 }
 internal IEnumerable<string> Tokens(EquipmentRow row)
 {
  foreach(var field in new[]{row.Head,row.Chest,row.Gloves,row.Legs,row.Feet})foreach(var token in field.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))yield return token;
  if(!extraTokens.TryGetValue(row.SourceParts,out var extras)){if(extraTokens.Count>5000)extraTokens.Clear();var onlyExtras=new EquipmentRow{SourceParts=row.SourceParts};extraTokens[row.SourceParts]=extras=EquipmentAssetPlanning.Tokens(onlyExtras).ToArray();}
  foreach(var token in extras)yield return token;
 }
}
