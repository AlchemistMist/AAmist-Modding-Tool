// Author: AAmistAI
using MistApp.Equipment;
namespace MistTests;
public sealed class AssetHoverDetailsTests
{
    [Fact]
    public void ReadsLocalDiffuseAndRefreshesAfterCdfAndMaterialEdits()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-hover-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try
        {
            var cdf=Path.Combine(root,"piece.cdf");var mtl=Path.Combine(root,"piece.mtl");
            File.WriteAllText(cdf,"<CharacterDefinition><Model File='first.chr' Material='piece.mtl'/></CharacterDefinition>");
            File.WriteAllBytes(Path.Combine(root,"first.chr"),[]);File.WriteAllBytes(Path.Combine(root,"second.chr"),[]);
            File.WriteAllBytes(Path.Combine(root,"main.dds"),[]);File.WriteAllBytes(Path.Combine(root,"changed.dds"),[]);
            File.WriteAllText(mtl,"<Material><Textures><Texture Map='Diffuse' File='main.tif'/><Texture Map='Normalmap' File='normal.dds'/></Textures></Material>");
            var cache=new AssetHoverDetailsCache();var first=cache.Read(root,"piece.cdf");
            Assert.Equal("first.chr",first.Chr);Assert.Equal("main.dds",first.Diffuse);
            Assert.Equal(first,cache.Read(root,"piece.cdf"));
            File.WriteAllText(mtl,"<Material><Textures><Texture Map='Diffuse' File='changed.dds'/></Textures></Material>");
            Assert.Equal("changed.dds",cache.Read(root,"piece.cdf").Diffuse);
            File.WriteAllText(cdf,"<CharacterDefinition><Model File='second.chr' Material='piece.mtl'/></CharacterDefinition>");
            File.SetLastWriteTimeUtc(cdf,DateTime.UtcNow.AddSeconds(2));
            Assert.Equal("second.chr",cache.Read(root,"piece.cdf").Chr);
        }
        finally{Directory.Delete(root,true);}
    }
    [Fact]
    public void MissingAndOutsideCdfsReturnReadableStatus()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-hover-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try
        {
            var cache=new AssetHoverDetailsCache();
            Assert.Contains("Unavailable",cache.Read(root,"missing.cdf").Chr);
            Assert.Contains("outside",cache.Read(root,"../outside.cdf").Chr);
        }
        finally{Directory.Delete(root,true);}
    }
}
