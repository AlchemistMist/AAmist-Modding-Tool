// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Xml;
using System.Xml.Linq;
namespace MistApp.Equipment;
public sealed record PreviewTextureFile(string Map,string Name,bool Missing){public string Path{get;init;}="";public long MaterialFlags{get;init;}public string Shader{get;init;}="";public string MaterialName{get;init;}="";}
public sealed record PreviewAssetFiles(string SourceFile,string SourceKind,string Model,string Material,bool ModelMissing,bool MaterialMissing,IReadOnlyList<PreviewTextureFile> Textures,IReadOnlyList<string> Warnings){public string ModelPath{get;init;}="";public string MaterialPath{get;init;}="";}
public static class AssetPreviewDetails
{
    public static IReadOnlyList<PreviewAssetFiles> Read(string gameRoot,IEnumerable<string> assets)=>assets.Distinct(StringComparer.OrdinalIgnoreCase).Select(path=>ReadOne(Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRoot)),path)).ToArray();
    private static long Flags(string value)=>long.TryParse(value.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?value[2..]:value,value.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?System.Globalization.NumberStyles.HexNumber:System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out var flags)?flags:0;
    private static string Name(string value)=>Path.GetFileName(value.Replace('\\','/'));
    internal static XDocument Xml(string path)
    {
        var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16*1024*1024};
        if(new FileInfo(path).Length>settings.MaxCharactersInDocument)throw new XmlException(UiText.Get("Equipment.PreviewFiles.AssetDocumentTooLargeError"));
        using var source = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        using var text = new StringReader(source.ReadToEnd().Replace("\uFEFF", ""));
        using var reader = XmlReader.Create(text, settings);
        return XDocument.Load(reader);
    }
    private static string? Resolve(string root,string reference,string directory,string? modelDirectory=null,bool texture=false)
    {
        reference=reference.Trim().Replace('\\','/');if(reference.Length==0||reference.StartsWith('$'))return null;
        var candidates=new List<string>();
        void Add(string path)
        {
            var full=Path.GetFullPath(path);
            if(full.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))candidates.Add(full);
        }
        void References(string value)
        {
            if(Path.IsPathRooted(value)&&!value.StartsWith('/')){Add(value);return;}
            var virtualPath=value.TrimStart('/');if(virtualPath.StartsWith("game/",StringComparison.OrdinalIgnoreCase))virtualPath=virtualPath[5..];
            if(new[]{"objects/","object/","textures/"}.Any(prefix=>virtualPath.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)))
            {
                Add(Path.Combine(root,virtualPath));
                if(virtualPath.StartsWith("object/",StringComparison.OrdinalIgnoreCase))Add(Path.Combine(root,"objects",virtualPath[7..]));
            }
            else{Add(Path.Combine(directory,value));if(modelDirectory!=null)Add(Path.Combine(modelDirectory,value));Add(Path.Combine(root,value));}
        }
        References(reference);
        if(texture&&new[]{".tif",".tiff",".tga",".bmp",".png"}.Contains(Path.GetExtension(reference).ToLowerInvariant()))References(Path.ChangeExtension(reference,".dds"));
        return candidates.FirstOrDefault(File.Exists);
    }
    private static PreviewAssetFiles ReadOne(string root,string relative)
    {
        var warnings=new List<string>();var textures=new List<PreviewTextureFile>();var model="";var material="";var resolvedModel="";var resolvedMaterial="";bool modelMissing=false,materialMissing=false;
        var sourceName=Name(relative);var kind=Path.GetExtension(relative).TrimStart('.').ToUpperInvariant();
        try
        {
            var source=Resolve(root,relative,root);
            if(source==null){warnings.Add(UiText.Format("Equipment.PreviewFiles.MissingAssetWarning", sourceName));return Result();}
            if(!kind.Equals("CDF",StringComparison.Ordinal)){model=sourceName;warnings.Add(UiText.Get("Equipment.PreviewFiles.NoMaterialLinkForModelWarning"));return Result();}
            var node=Xml(source).Root?.Elements().FirstOrDefault(e=>e.Name.LocalName=="Model");
            var modelRef=node?.Attribute("File")?.Value??"";model=Name(modelRef);
            var modelPath=Resolve(root,modelRef,Path.GetDirectoryName(source)!);
            resolvedModel=modelPath==null?"":Path.GetRelativePath(root,modelPath);modelMissing=modelPath==null;
            if(modelMissing)warnings.Add(model.Length>0?UiText.Format("Equipment.PreviewFiles.MissingModelWarning", model):UiText.Get("Equipment.PreviewFiles.MissingCdfModelLinkWarning"));
            var materialRef=node?.Attribute("Material")?.Value??"";
            if(materialRef.Length==0){warnings.Add(UiText.Get("Equipment.PreviewFiles.MissingExplicitMaterialLinkWarning"));return Result();}
            if(!materialRef.EndsWith(".mtl",StringComparison.OrdinalIgnoreCase))materialRef+=".mtl";
            material=Name(materialRef);
            var materialPath=Resolve(root,materialRef,Path.GetDirectoryName(source)!,modelPath==null?null:Path.GetDirectoryName(modelPath));
            resolvedMaterial=materialPath==null?"":Path.GetRelativePath(root,materialPath);
            materialMissing=materialPath==null;if(materialMissing){warnings.Add(UiText.Format("Equipment.PreviewFiles.MissingMaterialWarning", material));return Result();}
            material=Name(materialPath!);
            foreach(var texture in Xml(materialPath!).Descendants().Where(e=>e.Name.LocalName=="Texture"))
            {
                var reference=texture.Attribute("File")?.Value??"";if(reference.Length==0)continue;
                var resolved=Resolve(root,reference,Path.GetDirectoryName(materialPath!)!,modelPath==null?null:Path.GetDirectoryName(modelPath),true);
                var missing=resolved==null&&!reference.StartsWith('$');
                var value=new PreviewTextureFile(texture.Attribute("Map")?.Value??"Texture",Name(resolved??reference),missing){Path=resolved==null?reference:Path.GetRelativePath(root,resolved),MaterialFlags=Flags(texture.Ancestors().FirstOrDefault(e=>e.Name.LocalName=="Material")?.Attribute("MtlFlags")?.Value??"0"),Shader=texture.Ancestors().FirstOrDefault(e=>e.Name.LocalName=="Material")?.Attribute("Shader")?.Value??"",MaterialName=texture.Ancestors().FirstOrDefault(e=>e.Name.LocalName=="Material")?.Attribute("Name")?.Value??""};
                if(!textures.Contains(value))textures.Add(value);
            }
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or XmlException or ArgumentException or NotSupportedException)
        {warnings.Add(UiText.Format("Equipment.PreviewFiles.CdfOrMaterialReadFailureWarning", sourceName));}
        return Result();
        PreviewAssetFiles Result()=>new(sourceName,kind,model,material,modelMissing,materialMissing,textures,warnings){ModelPath=resolvedModel,MaterialPath=resolvedMaterial};
    }
}
