// Author: AAmistAI
using System.Text.Json;
using MistApp.Equipment;
namespace MistTests;
public sealed class EquipmentAssetDetailsTests
{
    [Fact]
    public void CdfMaterialAndCompiledTextureLinksReturnFilenamesOnly()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-details-"+Guid.NewGuid());var folder=Path.Combine(root,"objects/sets");Directory.CreateDirectory(folder);Directory.CreateDirectory(Path.Combine(root,"objects/textures"));
        try
        {
            File.WriteAllText(Path.Combine(folder,"outfit.cdf"),"""<CharacterDefinition><Model File="model.chr" Material="material" /></CharacterDefinition>""");
            File.WriteAllBytes(Path.Combine(folder,"model.chr"),[]);File.WriteAllBytes(Path.Combine(root,"objects/textures/body.dds"),[]);
            File.WriteAllText(Path.Combine(folder,"material.mtl"),"""<Material><SubMaterials><Material><Textures><Texture Map="Diffuse" File="../textures/body.tif"/><Texture Map="Normalmap" File="game/textures/missing.dds"/></Textures></Material></SubMaterials></Material>""");
            var result=Assert.Single(AssetPreviewDetails.Read(root,["objects/sets/outfit.cdf"]));
            Assert.Equal("model.chr",result.Model);Assert.Equal("material.mtl",result.Material);Assert.False(result.ModelMissing);Assert.False(result.MaterialMissing);
            Assert.Contains(result.Textures,t=>t.Name=="body.dds"&&!t.Missing);Assert.Contains(result.Textures,t=>t.Name=="missing.dds"&&t.Missing);
            Assert.DoesNotContain(root,JsonSerializer.Serialize(result));Assert.DoesNotContain("objects/",JsonSerializer.Serialize(result));
        }finally{Directory.Delete(root,true);}
    }
    [Fact]
    public void XmlExternalEntitiesAreNotResolved()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-details-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root,"bad.cdf"),"""<!DOCTYPE CharacterDefinition [<!ENTITY secret SYSTEM "file:///outside.txt">]><CharacterDefinition>&secret;</CharacterDefinition>""");
            var result=Assert.Single(AssetPreviewDetails.Read(root,["bad.cdf"]));Assert.NotEmpty(result.Warnings);Assert.Empty(result.Textures);
        }finally{Directory.Delete(root,true);}
    }
}
