// Author: AAmistAI
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using MistApp.Equipment;
namespace MistTests;
public sealed class EquipmentPieceCacheTests
{
    [Fact]
    public void SharedCacheAcceptsWarningImagesAndRejectsChangedDependencies()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-piece-"+Guid.NewGuid());Directory.CreateDirectory(Path.Combine(root,"images/pieces/images"));
        try
        {
            var source=Path.Combine(root,"texture.dds");File.WriteAllText(source,"original");var image=Path.Combine(root,"images/pieces/images/test.png");File.WriteAllBytes(image,[1,2,3]);
            string Hash(string p)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));
            var part=new PreviewPart("gv","objects/nu_m_gv_test.cdf");
            var record=new{status="partial",width=512,height=512,dependencies=new Dictionary<string,string>{{source,Hash(source)}},image="images/test.png",imageHash=Hash(image),warnings=new[]{"Missing diffuse texture"},identity=JsonSerializer.Serialize(new object[]{"piece-preview","nu_m",new[]{new{part="gv",cdf=part.Cdf}}})};
            File.WriteAllText(Path.Combine(root,"images/pieces/thumbnail-manifest.json"),JsonSerializer.Serialize(new Dictionary<string,object>{{PiecePreviewCache.Key("nu_m",part),record}}));
            var hit=PiecePreviewCache.Find(root,"nu_m",part);Assert.NotNull(hit);Assert.Single(hit.Value.Warnings);
            Assert.Contains("nu_m|"+part.Cdf,PiecePreviewCache.Index(root).Keys);
            File.WriteAllText(source,"changed");Assert.Null(PiecePreviewCache.Find(root,"nu_m",part));
        }finally{Directory.Delete(root,true);}
    }
    [Fact]
    public void PieceGenerationDeduplicatesSourcePathsPerContext()
    {
        using var doc=JsonDocument.Parse("""{"families":[{"entries":[{"cells":{"nu_m":{"parts":[{"part":"ar","cdf":"same.cdf"}]}}},{"cells":{"nu_m":{"parts":[{"part":"ar","cdf":"same.cdf"}]},"nu_f":{"parts":[{"part":"ar","cdf":"other.cdf"}]}}}]}]}""");
        using var plan=JsonDocument.Parse(JsonSerializer.Serialize(PiecePreviewCache.Catalogue(doc.RootElement)));
        Assert.Equal(2,plan.RootElement.GetProperty("families")[0].GetProperty("entries").GetArrayLength());
    }
}
