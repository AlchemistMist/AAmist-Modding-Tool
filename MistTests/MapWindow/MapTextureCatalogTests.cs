// Author: AAmistAI
using MistModules.Maps.Services;
using MistTests.Helpers;

namespace MistTests.MapWindow;

public class MapTextureCatalogTests
{
    [Fact]
    public void Catalog_PrefersLocalizedTexturesAndFirstRootWithFlatLayoutFallback()
    {
        var root = Path.Combine(Path.GetTempPath(), "MistMapCatalog_" + Guid.NewGuid());
        try
        {
            void Asset(string relative)
            {
                var file = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, []);
            }
            Asset("first/ui/map/map_resources/main_world/en_us/world.dds");
            Asset("first/ui/map/map_resources/main_world/world.dds");
            Asset("second/ui/map/map_resources/main_world/en_us/world.dds");
            Asset("first/ui/map/map_resources/zone/world.dds");
            Asset("first/ui/map/map_resources/roads_only/road_100.dds");
            Asset("first/ui/map/world/en_us/legacy.dds");
            var catalog = new MapTextureCatalog(Path.Combine(root, "first"), Path.Combine(root, "second"));
            var maps = catalog.FindMaps();
            Assert.Equal(new[] { "main_world", "legacy", "zone" }, maps.Select(m => m.Name));
            Assert.Equal(Path.Combine(root, "first", "ui", "map", "map_resources", "main_world", "en_us", "world.dds"), maps[0].FilePath);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void MissingAssets_ReturnEmptyCatalog()
        => Assert.Empty(new MapTextureCatalog(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FindMaps());

    [SkippableFact]
    public void RealGameMap_DecodesWithStoredMipChain()
    {
        var catalog = new MapTextureCatalog(Path.Combine(ProjectTestHelper.RepoRoot, "game"));
        var map = catalog.FindMaps().FirstOrDefault(m => m.Name == "main_world");
        Skip.If(map is null, "Extracted main_world DDS is absent.");
        var image = catalog.Load(map!.FilePath);
        Assert.True(image.Width > 0);
        Assert.NotEmpty(image.MipLevels);
        Assert.Equal(0, image.SelectMipLevel(image.Width, image.Height));
        Assert.True(image.SelectMipLevel(image.Width / 4, image.Height / 4) >= 2);
    }
}
