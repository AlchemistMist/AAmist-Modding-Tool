// Author: AAmistAI
using System.IO;
using System.Text.RegularExpressions;
namespace MistApp.Equipment;

public sealed record AssetOwnershipDetails(bool ChrOwner,bool DiffuseOwner);
/// <summary>Current ownership from the family entry and referenced filenames, not migration choices or folders.</summary>
public static class AssetOwnership
{
    public static AssetOwnershipDetails Read(string cdf,string family,string slot,AssetHoverDetails details)
    {
        var context=Regex.Match(Path.GetFileName(cdf.Replace('\\','/')),@"^(nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_",RegexOptions.IgnoreCase);
        if(!context.Success)return new(false,false);
        bool Matches(string path,bool diffuse)
        {
            var stem=Path.GetFileNameWithoutExtension(path.Replace('\\','/'));
            var match=Regex.Match(stem,@"^(?:(nu|ha|el|fe|dw|wa|wb|fa|da)_)?(?:([mf])_)?((?:hm|ar|gv|pt|bo|bt|cp|sh|ac|eb)_.+)$",RegexOptions.IgnoreCase);
            if(!match.Success)return false;
            if(match.Groups[2].Success && !match.Groups[2].Value.Equals(context.Groups[2].Value,StringComparison.OrdinalIgnoreCase))return false;
            if(match.Groups[1].Success && !match.Groups[1].Value.Equals(context.Groups[1].Value,StringComparison.OrdinalIgnoreCase))return false;
            var token=match.Groups[3].Value;
            if(diffuse && token.EndsWith("_df",StringComparison.OrdinalIgnoreCase))token=token[..^3];
            if(token.StartsWith("bt_",StringComparison.OrdinalIgnoreCase))token="bo_"+token[3..];
            return token.Equals(slot+"_"+family,StringComparison.OrdinalIgnoreCase);
        }
        var diffuse=details.DiffuseKey.Split('|',StringSplitOptions.RemoveEmptyEntries);
        return new(details.ChrKey.Length>0 && Matches(details.ChrKey,false),diffuse.Any(p=>Matches(p,true)));
    }
}
public sealed partial class EquipmentStore
{
    public AssetOwnershipDetails CurrentOwnership(string cdf,AssetHoverDetails details)
    {
        lock(sessionGate)
        {
            var path=cdf.Replace('\\','/');
            var piece=AssetPlan().FirstOrDefault(p=>p.SourceFiles.Any(f=>f.Replace('\\','/').Equals(path,StringComparison.OrdinalIgnoreCase)));
            return piece==null?new(false,false):AssetOwnership.Read(cdf,piece.Family,piece.Slot,details);
        }
    }
}
