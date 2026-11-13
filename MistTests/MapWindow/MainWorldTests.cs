// Author: AAmistAI
using System.Text;
using System.Windows;
using Microsoft.Data.Sqlite;
using MistModules.Maps.Services;
using MistTests.Helpers;
using MistUi.MapViewport;

namespace MistTests.MapWindow;

public sealed class MainWorldTests
{
    [Fact]
    public void XmlOwnership_UsesAbsoluteCellsAndUnionsZonesWithoutAddingOrigins()
    {
        var world = Read("""
            <World name="main_world" cellXCount="3" cellYCount="3" resolution="1024" unitSize="2">
              <ZoneList><Zone id="129" originX="1" originY="2"><cellList><cell x="1" y="2">
                <sectorList><sector x="3" y="4"/><sector x="3" y="4"/></sectorList>
              </cell></cellList></Zone></ZoneList>
            </World>
            """);
        Assert.Equal(new Rect(0, 0, 3072, 3072), world.Bounds);
        Assert.Equal((19, 36), Assert.Single(world.Zones[0].Sectors));
        Assert.Equal(new Rect(1216, 2304, 64, 64), Assert.Single(MainWorldDefinition.BuildMask(world.Zones[0].Sectors)));
    }

    [Fact]
    public void HoverOwnership_UsesSectorsPreservesNamesAndRejectsOutsideWorld()
    {
        var world = Read("""
            <World name="main_world" cellXCount="3" cellYCount="3"><ZoneList>
              <Zone id="129" name="forest" originX="1" originY="2"><cellList><cell x="1" y="2">
                <sectorList><sector x="3" y="4"/></sectorList>
              </cell></cellList></Zone>
            </ZoneList></World>
            """);
        Assert.Equal("forest", Assert.Single(world.ZonesAt(new(1216, 2304))).Name);
        Assert.Equal(129, Assert.Single(world.ZonesAt(new(1279.9, 2367.9))).ZoneKey);
        Assert.Empty(world.ZonesAt(new(1280, 2304)));
        Assert.Empty(world.ZonesAt(new(-1, 2304)));
        Assert.Empty(world.ZonesAt(new(3072, 2304)));
        Assert.Empty(world.ZonesAt(new(double.NaN, 2304)));
    }

    [Fact]
    public void OwnershipMask_PreservesHolesAndMergesAdjacentSectors()
    {
        var rectangles = MainWorldDefinition.BuildMask([(1, 2), (2, 2), (4, 2), (1, 3), (1, 2)]);
        Assert.Equal(new[] { new Rect(64, 128, 128, 64), new Rect(256, 128, 64, 64), new Rect(64, 192, 64, 64) }, rectangles);
        Assert.DoesNotContain(rectangles, r => r.Contains(new Point(224, 160)));
        Assert.Contains(rectangles, r => r.Contains(new Point(160, 160)));
    }

    [Theory]
    [InlineData("garden_world", "0", "0")]
    [InlineData("main_world", "3", "0")]
    [InlineData("main_world", "0", "16")]
    public void WrongWorldOrInvalidOwnership_IsRejected(string name, string cellX, string sectorX)
        => Assert.Throws<InvalidDataException>(() => Read($"""
            <World name="{name}" cellXCount="3" cellYCount="3"><ZoneList><Zone id="1"><cellList>
              <cell x="{cellX}" y="0"><sectorList><sector x="{sectorX}" y="0"/></sectorList></cell>
            </cellList></Zone></ZoneList></World>
            """));

    [Fact]
    public void NorthUpPlacement_PreservesNegativeWorldCoordinates()
    {
        Assert.Equal(new Rect(-10, -120, 50, 80), WorldMapCoordinates.ToViewPlane(new(-10, 40, 50, 80)));
        var plane = WorldMapCoordinates.ToViewPlane(new(1024, 2048, 64, 64));
        Assert.Equal(-2112, plane.Top);
        Assert.Equal(-2048, plane.Bottom);
    }

    [Fact]
    public void MapService_UsesAuthoritativeFoldersAndGroupsAndMasksContinents()
    {
        var root = Path.Combine(Path.GetTempPath(), "MistMainWorld_" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "worlds", "main_world"));
            File.WriteAllText(Path.Combine(root, "worlds", "main_world", "world.xml"), """
                <World name="main_world" cellXCount="3" cellYCount="3"><ZoneList>
                  <Zone id="129"><cellList><cell x="1" y="1"><sectorList><sector x="0" y="0"/></sectorList></cell></cellList></Zone>
                  <Zone id="130"><cellList><cell x="1" y="1"><sectorList><sector x="2" y="0"/></sectorList></cell></cellList></Zone>
                </ZoneList></World>
                """);
            void Asset(string folder)
            {
                var path = Path.Combine(root, "ui", "map", "map_resources", folder, "en_us");
                Directory.CreateDirectory(path);
                File.WriteAllBytes(Path.Combine(path, "world.dds"), []);
            }
            Asset("main_world"); Asset("land_west"); Asset("folder_override"); Asset("other_world");
            var database = Path.Combine(root, "test.sqlite3");
            using (var conn = new SqliteConnection($"Data Source={database};Pooling=False"))
            {
                conn.Open();
                using var command = conn.CreateCommand();
                command.CommandText = """
                    CREATE TABLE world_groups(id INTEGER PRIMARY KEY,name TEXT,x REAL,y REAL,w REAL,h REAL,map_target_id INTEGER,map_target_type TEXT);
                    CREATE TABLE zones(id INTEGER PRIMARY KEY,zone_key INTEGER,group_id INTEGER);
                    CREATE TABLE zone_groups(id INTEGER PRIMARY KEY,name TEXT,x REAL,y REAL,w REAL,h REAL,target_id INTEGER);
                    CREATE TABLE map_resources(id INTEGER PRIMARY KEY,folder_name TEXT,map_target_id INTEGER,map_target_type TEXT,enable TEXT);
                    INSERT INTO world_groups VALUES (2,'main_world',-100,0,3000,3000,1,'WorldGroup'),(3,'west',0,0,2500,2500,2,'WorldGroup'),(7,'garden_world',0,0,500,500,110,'ZoneGroup');
                    INSERT INTO zone_groups VALUES (1,'different_from_folder',1024,1024,512,512,3),(99,'other',0,0,512,512,7);
                    INSERT INTO zones VALUES (1,129,1),(2,130,1),(3,999,99);
                    INSERT INTO map_resources VALUES (1,'main_world',2,'WorldGroup','t'),(2,'land_west',3,'WorldGroup','t'),(3,'folder_override',1,'ZoneGroup','f'),(4,'other_world',99,'ZoneGroup','t'),(5,'other_world',7,'WorldGroup','t');
                    """;
                command.ExecuteNonQuery();
            }
            var result = new MainWorldMapService(database, root).Load();
            Assert.Empty(result.Warnings);
            Assert.Equal(3, result.Scene.Layers.Count);
            Assert.Null(Assert.Single(result.Scene.Layers[0].Images).Mask);
            var continent = Assert.Single(result.Scene.Layers[1].Images);
            var zone = Assert.Single(result.Scene.Layers[2].Images);
            Assert.Equal("folder_override", zone.Name);
            Assert.Equal(new Rect(1024, 1024, 512, 512), zone.WorldBounds);
            Assert.Equal(2, zone.Mask!.Count);
            Assert.Equal(zone.Mask, continent.Mask);
            Assert.DoesNotContain(result.Scene.Layers.SelectMany(l => l.Images), i => i.Name == "other_world");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [SkippableFact]
    public void RealMainWorld_PlacementsIncludeOwnedZonesAndThreeContinents()
    {
        var root = Path.Combine(ProjectTestHelper.RepoRoot, "game");
        Skip.IfNot(File.Exists(Path.Combine(root, "worlds", "main_world", "world.xml")), "Extracted main_world is absent.");
        Skip.IfNot(File.Exists(Path.Combine(root, "db", "compact.sqlite3")), "Client database is absent.");
        var metadata = Path.Combine(ProjectTestHelper.RepoRoot, "MistModules", "Maps", "Resources", "main_world_map_metadata.sqlite3");
        var result = new MainWorldMapService(metadata, root).Load();
        Assert.Equal(new Rect(0, 0, 35 * 1024, 38 * 1024), result.Scene.WorldBounds);
        Assert.Single(result.Scene.Layers[0].Images);
        Assert.Equal(3, result.Scene.Layers[1].Images.Count);
        Assert.True(result.Scene.Layers[2].Images.Count > 30);
        Assert.All(result.Scene.Layers.Skip(1).SelectMany(l => l.Images), i => Assert.NotEmpty(i.Mask!));
        var forest = result.Scene.Layers[2].Images.Single(i => i.Name == "w_gweonid_forest");
        Assert.Equal(8888, forest.WorldBounds.X);
        Assert.Equal(14196, forest.WorldBounds.Y);
        Assert.DoesNotContain(result.Warnings, w => w.StartsWith("Map w_gweonid_forest:"));
    }

    private static MainWorldDefinition Read(string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return MainWorldDefinition.Read(stream);
    }
}
