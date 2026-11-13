// Author: AAmistAI
using MistCore.Data.Imaging;
using MistModules.Maps.Services;
using MistTests.Helpers;
using System.Windows;

namespace MistTests.MapWindow;

public sealed class MainWorldCellLayerTests
{
    [Fact]
    public void CellLayers_PlaceAbsoluteCellsAndIgnoreOutsideGridAndDuplicateRoots()
    {
        var root = Path.Combine(Path.GetTempPath(), "MistCells_" + Guid.NewGuid());
        try
        {
            var folder = Path.Combine(root, "world_map_layers", "main_world", "tiled_ready");
            Directory.CreateDirectory(folder);
            foreach (var name in new[] { "main_world_001_002", "main_world_003_002", "bad" })
                File.WriteAllBytes(Path.Combine(folder, name + ".dds"), []);
            var warnings = new List<string>();
            var layers = MainWorldCellLayers.Load(new(3, 3, []), [root, root], warnings);
            var layer = Assert.Single(layers);
            Assert.True(layer.IsVisible);
            Assert.Equal(new Rect(1024, 2048, 1024, 1024), Assert.Single(layer.Images).WorldBounds);
            Assert.Contains(warnings, w => w.StartsWith("Cell DDS outside"));
            Assert.Contains(warnings, w => w.StartsWith("Unrecognized"));
        }
        finally { Directory.Delete(root, true); }
    }

    [SkippableTheory]
    [InlineData("ctc_cells", "000_022.dds")]
    [InlineData("tiled_ready", "main_world_000_022.dds")]
    [InlineData("heightmap", "000_022_hmap.dds")]
    [InlineData("height_shadow", "000_022_hslope.dds")]
    [InlineData("material_cells", "000_022_mat_colour.dds")]
    [InlineData("contour_cells", "000_022_contour.dds")]
    public void RealCellDds_SelectsStoredMipWithIdenticalPixels(string folder, string filename)
    {
        var path = Path.Combine(ProjectTestHelper.RepoRoot, "MistBin", "Mist_game_data", "world_map_layers", "main_world", folder, filename);
        Skip.IfNot(File.Exists(path), "Converted cell DDS is absent.");
        var full = DdsLoader.Load(path);
        foreach (var size in new[] { 32, 128, 512, 2048 })
        {
            var expected = full.GetMipLevel(full.SelectMipLevel(size, size));
            var selected = DdsLoader.Load(path, size);
            Assert.Equal(expected.Width, selected.Width);
            Assert.Equal(expected.Height, selected.Height);
            Assert.Equal(expected.Data, selected.PixelData);
            Assert.Empty(selected.MipLevels);
        }
    }
}
