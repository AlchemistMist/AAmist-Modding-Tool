// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
namespace MistApp.Equipment;
public sealed record ChrOwnership(string ChrPath,string OwnerAssetId,string OwnerCdf);
public sealed record ChrOwnershipPlan(string SourceChr,string OwnerAssetId,string OwnerCdf,string Family,string PlannedFileName);
public sealed partial class EquipmentStore
{
    private Dictionary<string,ChrOwnership> chrOwners=new(StringComparer.OrdinalIgnoreCase);
    private string savedOwners="{}";
    private readonly AssetHoverDetailsCache ownershipDetails=new();
    private string SnapshotOwners()=>JsonSerializer.Serialize(chrOwners.OrderBy(p=>p.Key).ToDictionary(p=>p.Key,p=>p.Value));
    public IReadOnlyList<ChrOwnershipPlan> ChrOwnershipPlans()
    {
        lock(sessionGate)
        {
            var plans=AssetPlan().ToDictionary(p=>p.AssetId);
            return chrOwners.Values.Select(o=>
            {
                if(!plans.TryGetValue(o.OwnerAssetId,out var piece))throw new InvalidOperationException(UiText.Get("Equipment.Sorter.PlannedChrOwnerNoLongerInSorterError"));
                var file=Path.GetFileName(o.OwnerCdf.Replace('\\','/'));var context=string.Join("_",file.Split('_').Take(2));
                return new ChrOwnershipPlan(o.ChrPath,o.OwnerAssetId,o.OwnerCdf,piece.Family,context+"_"+piece.PlannedName+".chr");
            }).OrderBy(p=>p.SourceChr,StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }
    public void MakeChrOwner(string assetId,string cdf)
    {
        lock(sessionGate)
        {
            var piece=AssetPlan().SingleOrDefault(p=>p.AssetId==assetId&&p.SourceFiles.Any(f=>f.Replace('\\','/').Equals(cdf.Replace('\\','/'),StringComparison.OrdinalIgnoreCase)))
                ??throw new ArgumentException(UiText.Get("Equipment.Sorter.PieceUnavailableReloadSorterError"));
            var details=ownershipDetails.Read(GameRoot,cdf);
            if(details.ChrKey.Length==0||!details.ChrKey.EndsWith(".chr",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(UiText.Get("Equipment.Sorter.ReadableChrForOwnershipRequired"));
            var owner=new ChrOwnership(details.ChrKey,piece.AssetId,cdf);
            if(chrOwners.GetValueOrDefault(details.ChrKey)==owner)return;
            var before=new Dictionary<string,ChrOwnership>(chrOwners,StringComparer.OrdinalIgnoreCase);
            chrOwners[details.ChrKey]=owner;
            AddHistory(new(),new(),new(comments),"Planned CHR owner: "+piece.Family, before);
            InvalidateSession(false);Saved?.Invoke();
        }
    }
    public ChrOwnershipPlan? PlannedChrOwner(string key)=>ChrOwnershipPlans().FirstOrDefault(p=>p.SourceChr.Equals(key,StringComparison.OrdinalIgnoreCase));
}
