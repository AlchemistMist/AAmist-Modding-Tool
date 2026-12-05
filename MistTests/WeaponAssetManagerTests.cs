// Author: AAmistAI
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Input;
using MistApp.Equipment;
using MistCore.Blender;
using MistModules.Items.Services;

namespace MistTests;

public sealed class WeaponAssetManagerTests
{
    [Fact]
    public void WeaponResultsMoveDuringThumbDragAndReachTheLastModel() => AssetGalleryScrollTests.OnSta(root =>
    {
        const int count = 1200;
        for (var i = 1; i <= count; i++)
        {
            var models = Directory.CreateDirectory(Path.Combine(root, "objects", "holdables", "sword", $"family_{i:D4}"));
            File.WriteAllText(Path.Combine(models.FullName, $"blade_{i:D4}.cgf"), "");
            if (i == count)
            {
                File.WriteAllText(Path.Combine(models.FullName, "variant.cgf"), "");
            }
        }
        var unrelated = Directory.CreateDirectory(Path.Combine(root, "objects", "holdables", "sword", "unrelated"));
        File.WriteAllText(Path.Combine(unrelated.FullName, "filtered_out.cgf"), "");
        using var sessions = new BlenderSessionPool();
        var window = new WeaponAssetWindow(null!, root, Path.Combine(root, "cache"), () => [], sessions, null);
        AssetGalleryScrollTests.Show(window, () =>
        {
            var grid = AssetGalleryScrollTests.Find<AssetManagerColumns>(window)!;
            Assert.Equal(5, grid.ColumnDefinitions.Count);
            Assert.Equal(2, grid.Children.OfType<GridSplitter>().Count());
            var rows = Assert.IsType<ListBox>(window.FindName("Rows"));
            var query = Assert.IsType<TextBox>(window.FindName("Query"));
            query.Text = "blade";
            var resultCount = Assert.IsType<TextBlock>(window.FindName("ResultCount"));
            AssetGalleryScrollTests.PumpUntil(() => resultCount.Text ==
                MistCore.Localisation.UiText.Format("Equipment.AssetBrowser.MatchCount", count + 1));
            var scroll = AssetGalleryScrollTests.Find<ScrollViewer>(rows)!;
            AssetGalleryScrollTests.PumpUntil(() => scroll.ExtentHeight == count);
            Assert.False(scroll.IsDeferredScrollingEnabled);
            scroll.ScrollToVerticalOffset(count / 3);
            AssetGalleryScrollTests.PumpUntil(() => rows.ItemContainerGenerator.ContainerFromIndex(count / 3) is not null);
            Assert.Equal(count / 3d, scroll.VerticalOffset);
            scroll.ScrollToVerticalOffset(0);
            AssetGalleryScrollTests.PumpUntil(() => scroll.VerticalOffset == 0);
            AssetGalleryScrollTests.AssertOneJump(rows, item =>
            {
                var group = Assert.IsType<WeaponFolderRow>(item);
                Assert.Equal(new[] { "blade_1200.cgf", "variant.cgf" }, group.Weapons.Select(w => w.Asset.Name));
                var container = Assert.IsType<ListBoxItem>(rows.ItemContainerGenerator.ContainerFromItem(group));
                var tiles = AssetGalleryScrollTests.Find<ListBox>(container)!;
                tiles.SelectedIndex = 1;
                var info = Assert.IsType<TextBlock>(window.FindName("PieceInfo"));
                Assert.Contains("variant.cgf", info.Text);
                var tile = Assert.IsType<ListBoxItem>(tiles.ItemContainerGenerator.ContainerFromIndex(0));
                var bottom = scroll.VerticalOffset;
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120)
                {
                    RoutedEvent = Mouse.PreviewMouseWheelEvent
                };
                tile.RaiseEvent(wheel);
                Assert.True(wheel.Handled);
                AssetGalleryScrollTests.PumpUntil(() => scroll.VerticalOffset < bottom);
            }, count);
        });
    });

    [Fact]
    public void ScanKeepsSharedLinksMissingPathsAndDirectModelsWithoutAssumingFamilies()
    {
        using var temp = new TempFolder();
        var models = Directory.CreateDirectory(Path.Combine(temp.Path, "objects", "item", "nested", "sword_1h"));
        foreach (var name in new[] { "blade.cgf", "blade.cdf", "blade_lod1.cgf", "blade_lod2.cgf", "other.chr" })
            File.WriteAllText(Path.Combine(models.FullName, name), "");
        var rows = WeaponAssetCatalogue.Scan(temp.Path, [
            new ItemModelLink(@"objects\item\nested\sword_1h\BLADE.cgf", 2, 120, "First", "sod", "onehand"),
            new ItemModelLink("objects/item/nested/sword_1h/blade.cgf", 2, 121, "Second", "sod", "onehand"),
            new ItemModelLink("objects/item/nested/sword_1h/blade_lod2.cgf", 4, 122, "Direct LOD", "sod", "onehand"),
            new ItemModelLink("objects/item/weapon/sword_1h/missing.cgf", 3, 123, "Third", "sod", "onehand")
        ]);
        Assert.Equal(5, rows.Length);
        var blade = Assert.Single(rows, r => r.Name == "blade.cgf");
        Assert.Equal(2, blade.Links.Length);
        Assert.True(blade.Matches("121"));
        Assert.True(blade.Matches("Second"));
        Assert.Contains(rows, r => r.Name == "blade.cdf");
        var missing = Assert.Single(rows, r => !r.OnDisk);
        Assert.Equal("missing.cgf", missing.Name);
        Assert.Equal("sword_1h", missing.Kind);
    }

    [Fact]
    public void ShieldPreviewPresetsApplyToBothFamilyAndLegacyPaths()
    {
        var poses = WeaponThumbnailPoses.Defaults;
        var family = new WeaponAsset("objects/holdables/shield/round/shield_01_1.cgf", true, []);
        var legacy = new WeaponAsset("objects/item/weapon/shield/shield_monster/shield_kraken_up2.cgf", true, []);
        Assert.True(family.IsShield);
        Assert.True(legacy.IsShield);
        Assert.Equal(new double[] { 0, 0, 0 }, poses.For(family));
        Assert.Equal(new double[] { 0, 90, 0 }, poses.For(legacy));
    }

    [Fact]
    public void AxeLiveAndThumbnailPresetsShowTheBladeSide()
    {
        var family = new WeaponAsset("objects/holdables/axe/basic_axe/axe_1h_01_1.cgf", true, []);
        var legacy = new WeaponAsset("objects/item/weapon/axe_2h/axe_2h_16_1.cgf", true, []);
        foreach (var axe in new[] { family, legacy })
        {
            Assert.Equal(new double[] { 90, 0, 0 }, WeaponThumbnailPoses.LiveFor(axe));
            Assert.Equal(new double[] { 82, 5, 28 }, WeaponThumbnailPoses.Defaults.For(axe));
        }
    }

    [Fact]
    public void CleanupKeepsLiveImagesAndCannotDeleteOtherCachesOrArbitraryFiles()
    {
        using var temp = new TempFolder();
        var assets = new[] { new WeaponAsset("objects/item/sword_1h/blade.cgf", true, []) };
        var poses = WeaponThumbnailPoses.Load(Path.Combine(temp.Path, "poses.json"));
        var live = assets[0].Key;
        var stale = new string('a', 64);
        var interrupted = new string('b', 64);
        var root = Path.Combine(temp.Path, "weapons");
        var images = Directory.CreateDirectory(Path.Combine(root, "images")).FullName;
        foreach (var name in new[] { live + ".png", stale + ".png", interrupted + ".tmp.png", "keep.png" })
            File.WriteAllText(Path.Combine(images, name), "");
        var outside = Path.Combine(temp.Path, "keep.png");
        File.WriteAllText(outside, "");
        File.WriteAllText(Path.Combine(root, "thumbnail-manifest.json"), JsonSerializer.Serialize(new Dictionary<string, object> {
            [live] = new { image = $"images/{live}.png" },
            [stale] = new { image = $"images/{stale}.png" },
            [interrupted] = new { image = "../keep.png" }
        }));
        var catalogue = JsonSerializer.SerializeToElement(WeaponAssetCatalogue.RenderCatalogue(assets, poses));
        Assert.Equal(2, WeaponThumbnailCache.Prune(root, catalogue, armour: false));
        Assert.Equal(new[] { live + ".png", "keep.png" }.Order(), Directory.GetFiles(images).Select(Path.GetFileName).Order());
        Assert.True(File.Exists(outside));
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "thumbnail-manifest.json")));
        Assert.Equal(live, Assert.Single(manifest.RootElement.EnumerateObject()).Name);
        File.WriteAllText(Path.Combine(images, stale + ".png"), "");
        Assert.Equal(1, WeaponThumbnailCache.PruneUnreferencedEquipmentImages(root));
        Assert.True(File.Exists(Path.Combine(images, live + ".png")));
        Assert.True(File.Exists(Path.Combine(images, "keep.png")));
    }

    private sealed class TempFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("MistWeaponAssets").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
