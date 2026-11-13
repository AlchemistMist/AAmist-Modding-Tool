// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Npcs.Services;
namespace MistTests;

public sealed class NpcOutfitEditorTests
{
    private static OutfitNpc Npc(string context,long model=10)=>new(1,"NPC",1,model,context,"objects/"+context+".cdf",0);
    [Fact]
    public void CommonAssetsCollapseWithoutRaceGenderOrExtension()
    {
        var item=new OutfitItem(1,"Item","",[new(10,"objects/nu_m_ar_same.cdf"),new(11,"objects/nu_f_ar_same.cdf")]);
        var label=item.Describe([Npc("nu_m")]);Assert.Equal("ar_same",label.Text);Assert.False(label.Conflict);
    }
    [Fact]
    public void GenderVariantsAreNamedAndOrangeEvenWhenOnlyOneGenderUsesPack()
    {
        var item=new OutfitItem(1,"Item","",[new(10,"objects/nu_m_ar_plate.cdf"),new(11,"objects/nu_f_ar_dress.cdf")]);
        var label=item.Describe([Npc("nu_m")]);Assert.Equal("m_ar_plate, f_ar_dress",label.Text);Assert.True(label.Conflict);
    }
    [Fact]
    public void RacePrefixesAppearOnlyWhenUsedRacesDiffer()
    {
        var item=new OutfitItem(1,"Item","",[new(10,"nu_m_ar_plate.cdf"),new(16,"el_m_ar_leather.cdf"),new(20,"fe_m_ar_fur.cdf")]);
        var label=item.Describe([Npc("nu_m"),Npc("el_m",16)]);Assert.Contains("nu_m_ar_plate",label.Text);Assert.Contains("el_m_ar_leather",label.Text);Assert.DoesNotContain("fe_",label.Text);Assert.True(label.Conflict);
        var single=item.Describe([Npc("nu_m")]);Assert.Equal("ar_plate",single.Text);Assert.True(single.Conflict);
    }
    [Fact]
    public void GalleryUsageIsBasedOnNpcModelsNotAvailableAssets()
    {
        var pack=new OutfitPackSummary(1,"Pack",[Npc("nu_m"),Npc("nu_m"),Npc("da_f",70)]);
        Assert.Equal(new[]{"nu","da"},pack.Races);Assert.Equal("m",pack.Users[0].Gender);Assert.Equal("f",pack.Users[2].Gender);
    }
    [Fact]
    public void FiltersRequireTheSameNpcToMatchRaceAndZoneAndCountEachPackOnce()
    {
        var nu=Npc("nu_m") with{Id=1};var elf=Npc("el_f",16) with{Id=2};
        var packs=new[]{new OutfitPackSummary(1,"Both",[nu,elf]),new OutfitPackSummary(2,"Elf",[elf]),new OutfitPackSummary(3,"Unused",[])};
        var zones=new Dictionary<long,HashSet<string>>{{1,["Forest"]},{2,["Cinema"]}};
        Assert.Equal(2,NpcOutfitService.Filter(packs,"","Cinema","All races",zones).Count);
        Assert.Empty(NpcOutfitService.Filter(packs,"","Cinema","nu",zones));
        Assert.Single(NpcOutfitService.Filter(packs,"","Forest","nu",zones));
        Assert.Single(NpcOutfitService.Filter(packs,"unused","","All races",zones));
    }
    [Fact]
    public void ZoneSummaryAlignsCountsAndUsesOneRowPerNpc()
    {
        var npc=Npc("nu_m");var placements=new[]{new NpcSpawnLocation(1,1,10,"Forest","","worlds/main_world/level_design/zone/1/editor/npc_spawners.g"),new(1,1,10,"Forest","","worlds/main_world/level_design/zone/1/zone_server/npc_spawners.g"),new(1,1,11,"Forest","","worlds/main_world/level_design/zone/1/editor/npc_spawners.g"),new(1,0,0,"Cinema","","worlds/main_world/cinemas/a.xml","entity1")};
        var summary=Assert.Single(NpcSpawnersService.Summarize([npc,npc],placements));Assert.Equal("Cinema\nForest",summary.Zones);Assert.Equal("1\n2",summary.Count);
    }
    [Theory]
    [InlineData("Airain Rock [192]","Airain Rock")]
    [InlineData("Solzreed 1 [100]","Solzreed")]
    [InlineData("Solzreed_3 [102]","Solzreed")]
    [InlineData("Zone key 129","Zone key 129")]
    [InlineData("Cinema","Cinema")]
    public void ZoneSegmentsFoldUnderTheirDisplayName(string source,string expected)
        =>Assert.Equal(expected,NpcSpawnersService.ZoneGroupName(source));
    [Fact]
    public void FoldedZoneCountsKeepDistinctSegmentPlacements()
    {
        var npc=Npc("nu_m");var placements=new[]{new NpcSpawnLocation(1,1,10,"Solzreed 1 [100]","","worlds/main_world/level_design/zone/100/editor/npc_spawners.g"),new(1,1,10,"Solzreed 2 [101]","","worlds/main_world/level_design/zone/101/editor/npc_spawners.g")};
        var summary=Assert.Single(NpcSpawnersService.Summarize([npc],placements));Assert.Equal("Solzreed",summary.Zones);Assert.Equal("2",summary.Count);
        var zones=placements.GroupBy(p=>p.NpcId).ToDictionary(g=>g.Key,g=>g.Select(p=>NpcSpawnersService.ZoneGroupName(p.Zone)).ToHashSet());
        Assert.Single(NpcOutfitService.Filter([new(1,"Pack",[npc])],"","Solzreed","nu",zones));
    }
    [Fact]
    public void AssetTraceUsesArmorMappingsFallbackAndChainedAssetsAndSavesOnlyPack()
    {
        var path=Path.Combine(Path.GetTempPath(),"mist-outfit-editor-"+Guid.NewGuid()+".sqlite3");
        try
        {
            using(var c=new SqliteConnection("Data Source="+path)){c.Open();using var cmd=c.CreateCommand();cmd.CommandText="""
                CREATE TABLE equip_pack_cloths(id INTEGER PRIMARY KEY,name TEXT,shirt_id INTEGER DEFAULT 0,shirt_grade_id INTEGER DEFAULT 0);
                INSERT INTO equip_pack_cloths VALUES(1,'Pack',100,0);
                CREATE TABLE items(id INTEGER PRIMARY KEY,name TEXT,icon_id INTEGER);
                INSERT INTO items VALUES(100,'Original item',1),(101,'Replacement item',1);
                CREATE TABLE icons(id INTEGER,filename TEXT);INSERT INTO icons VALUES(1,'icon.dds');
                CREATE TABLE localized_texts(id INTEGER PRIMARY KEY,idx INTEGER,tbl_name TEXT,tbl_column_name TEXT,en_us TEXT);
                INSERT INTO localized_texts VALUES(1,1,'equip_pack_cloths','name','Translated pack'),(2,100,'items','name','Localized item');
                CREATE TABLE item_armors(item_id INTEGER,asset_id INTEGER);INSERT INTO item_armors VALUES(100,20);
                CREATE TABLE armor_assets(id INTEGER,default_asset_id INTEGER);INSERT INTO armor_assets VALUES(20,30);
                CREATE TABLE item_armor_assets(armor_asset_id INTEGER,asset_id INTEGER);INSERT INTO item_armor_assets VALUES(20,31);
                CREATE TABLE item_assets(id INTEGER,model_id INTEGER,path TEXT,more_asset_id INTEGER);
                INSERT INTO item_assets VALUES(30,10,'nu_m_ar_base.cdf',0),(31,11,'nu_f_ar_dress.cdf',32),(32,16,'',0);
                CREATE TABLE models(id INTEGER,sub_id INTEGER,sub_type TEXT);INSERT INTO models VALUES(16,9,'ActorModel');
                CREATE TABLE actor_models(id INTEGER,model_file TEXT);INSERT INTO actor_models VALUES(9,'el_m_ar_model.cdf');
                CREATE TABLE item_weapons(item_id INTEGER,asset_id INTEGER);
                """;cmd.ExecuteNonQuery();}
            using var db=new GameDatabase(path);db.Open();var service=new NpcOutfitService(db);
            var item=service.Item(100);Assert.Equal("Localized item",item.Name);Assert.Equal(3,item.Assets.Count);Assert.Contains(item.Assets,a=>a.Path=="el_m_ar_model.cdf");
            var original=service.Load(1);Assert.DoesNotContain(original.Records,r=>r.Table=="items");
            var saved=service.SavePack(original,"Edited",new Dictionary<string,long>{{"shirt_id",101},{"shirt_grade_id",4}});
            Assert.Equal(101,EntityValue.Number(saved.Records.Single(r=>r.Table==service.Table),"shirt_id"));
            Assert.Throws<InvalidOperationException>(()=>service.SavePack(original,"Stale",new Dictionary<string,long>{{"shirt_id",100}}));
            Assert.Throws<ArgumentException>(()=>service.SavePack(saved,"Invalid",new Dictionary<string,long>{{"shirt_id",999}}));
            using var check=db.OpenConnection();using var read=check.CreateCommand();read.CommandText="SELECT name FROM items WHERE id=100";Assert.Equal("Original item",read.ExecuteScalar());
            var newDraft=service.NewPackDraft();Assert.Equal(2,newDraft.Id);read.CommandText="SELECT COUNT(*) FROM equip_pack_cloths";Assert.Equal(1L,read.ExecuteScalar());
            service.InsertPack(newDraft,"New saved pack",new Dictionary<string,long>{{"shirt_id",101},{"shirt_grade_id",3}});
            read.CommandText="SELECT shirt_grade_id FROM equip_pack_cloths WHERE id=2";Assert.Equal(3L,read.ExecuteScalar());
        }finally{SqliteConnection.ClearAllPools();File.Delete(path);}
    }
}
