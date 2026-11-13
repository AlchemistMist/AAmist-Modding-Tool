// Author: AAmistAI
using MistCore.Data.Assets;

namespace MistTests.Items;

public sealed class AssetRelationsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MistRelations_" + Guid.NewGuid());
    public AssetRelationsTests() => Directory.CreateDirectory(_root);
    private void Cdf(string relative, string mesh)
    {
        var file = Path.Combine(_root, "objects", "characters", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $"<CharacterDefinition><Model File=\"{mesh}\" /></CharacterDefinition>");
    }
    [Fact]
    public void ScanAndCsvRoundTrip_FindBothGenderSeedsAndOnlyTheirSharedMeshes()
    {
        Cdf("dwarf/male/parts/pt/dw_m_pt_leather200.cdf", "objects/characters/dwarf/male/a.chr");
        Cdf("dwarf/male/parts/pt/dw_m_pt_cloth035.cdf", "objects/characters/dwarf/male/a.chr");
        Cdf("dwarf/female/parts/pt/dw_f_pt_leather201.cdf", "objects/characters/dwarf/female/b.chr");
        Cdf("dwarf/female/parts/pt/dw_f_pt_cloth150.cdf", "objects/characters/dwarf/female/b.chr");
        Cdf("elf/male/parts/pt/el_m_unrelated.cdf", "objects/characters/elf/male/c.chr");
        Cdf("elf/male/parts/pt/el_m_ignore.cdf", "objects/characters/elf/male/c.cgf");
        var csv = Path.Combine(_root, "index.csv");
        var scan = new AssetRelations(csv).Rebuild(_root);
        Assert.Equal(5, scan.Links);
        var index = new AssetRelations(csv);
        var related = index.Related(["dw_m_pt_leather200.cdf", "DW_F_PT_LEATHER201.CDF"]);
        Assert.Equal(4, related.Count);
        Assert.Contains(related, r => r.Asset == "pt_cloth150" && r.Gender == "female");
        Assert.DoesNotContain(related, r => r.Race == "elf");
        Assert.Equal(2, index.Related([], "pt_cloth035").Count);
        Assert.DoesNotContain(_root, File.ReadAllText(csv));
    }
    [Fact]
    public void EmptyOrBrokenScan_KeepsExistingIndex()
    {
        var csv = Path.Combine(_root, "index.csv");
        File.WriteAllText(csv, "old index");
        File.WriteAllText(Path.Combine(_root, "broken.cdf"), "<bad");
        Assert.Throws<InvalidDataException>(() => new AssetRelations(csv).Rebuild(_root));
        Assert.Equal("old index", File.ReadAllText(csv));
    }
    [Theory]
    [InlineData("objects/Characters/dwarf/male/parts/pt/dw_m_pt_cloth035.cdf", "pt_cloth035")]
    [InlineData("nu_f_hm_cloth252.cdf", "hm_cloth252")]
    [InlineData("pt_cloth035", "pt_cloth035")]
    public void Names_RemoveOnlyRaceAndGenderPrefix(string path, string expected)
        => Assert.Equal(expected, AssetRelations.AssetName(path));
    public void Dispose() => Directory.Delete(_root, true);
}
