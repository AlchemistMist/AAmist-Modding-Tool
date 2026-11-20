// Author: AAmistAI
using System.Text.Json;
using MistApp.Equipment;
namespace MistTests;
public sealed class SharedAssetFamiliesTests
{
    [Fact]
    public void SeparatesChrOnlyFromChrAndDiffuseAndIncludesSourceFamily()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-shared-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try
        {
            foreach(var name in new[]{"body.chr","red.dds","blue.dds","nu_m_nude_df.dds"})File.WriteAllBytes(Path.Combine(root,name),[]);
            Directory.CreateDirectory(Path.Combine(root,"other"));File.WriteAllBytes(Path.Combine(root,"other/body.chr"),[]);
            var rows=new List<object>();
            foreach(var (family,chr,texture) in new[]{("source","body.chr","red.dds"),("same","body.chr","red.dds"),("other_colour","body.chr","blue.dds"),("filename_collision","other/body.chr","red.dds")})
            {
                File.WriteAllText(Path.Combine(root,family+".cdf"),$"<CharacterDefinition><Model File='{chr}' Material='{family}.mtl'/></CharacterDefinition>");
                File.WriteAllText(Path.Combine(root,family+".mtl"),$"<Material><Textures><Texture Map='Diffuse' File='{texture}'/><Texture Map='Diffuse' File='nu_m_nude_df.dds'/></Textures></Material>");
                rows.Add(new{name=family,cells=new Dictionary<string,object>{{"nu_m",new{parts=new[]{new{part="ar",cdf=family+".cdf"}}}}}});
            }
            using var catalogue=JsonDocument.Parse(JsonSerializer.Serialize(new{families=new[]{new{entries=rows}}}));
            var index=new SharedAssetFamilies();var query=new SharedFamilyFilter("source.cdf","nu_m","source",false);
            var chrMatches=index.Find(root,catalogue.RootElement,query);
            Assert.Equal(new[]{"other_colour","same","source"},chrMatches.Families);Assert.DoesNotContain("nude",chrMatches.Source.Diffuse);
            Assert.Equal(new[]{"same","source"},index.Find(root,catalogue.RootElement,query with{IncludeDiffuse=true}).Families);
            // MTL edits must invalidate the comparison without reopening the manager.
            File.WriteAllText(Path.Combine(root,"same.mtl"),"<Material><Textures><Texture Map='Diffuse' File='blue.dds'/></Textures></Material>");
            Assert.Equal(new[]{"source"},index.Find(root,catalogue.RootElement,query with{IncludeDiffuse=true}).Families);
        }
        finally{Directory.Delete(root,true);}
    }
    [Fact]
    public void ItemNamesAreIndexedByAssetRatherThanWholeFamily()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-item-links-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try
        {
            var file=Path.Combine(root,"game.db");
            using(var db=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+file))
            {
                db.Open();using var command=db.CreateCommand();command.CommandText="""
                    CREATE TABLE item_assets(id INTEGER,path TEXT);
                    CREATE TABLE localized_texts(idx INTEGER,en_us TEXT,tbl_name TEXT,tbl_column_name TEXT);
                    CREATE TABLE item_armor_assets(armor_asset_id INTEGER,asset_id INTEGER);
                    CREATE TABLE armor_assets(id INTEGER,default_asset_id INTEGER);
                    CREATE TABLE item_armors(item_id INTEGER,asset_id INTEGER,asset2_id INTEGER);
                    CREATE TABLE items(id INTEGER,name TEXT,level INTEGER,category_id INTEGER);
                    INSERT INTO item_assets VALUES(1,'objects/nu_m_ar_cloth01.cdf'),(2,'objects/nu_m_hm_cloth01.cdf');
                    INSERT INTO item_armors VALUES(10,1,0),(20,2,0);
                    INSERT INTO armor_assets VALUES(1,1),(2,2);
                    INSERT INTO items VALUES(10,'Chest item',1,1),(20,'Head item',1,1);
                    """;command.ExecuteNonQuery();
            }
            using var game=new MistCore.Db.Game.GameDatabase(file);game.Open();
            var store=new EquipmentStore(Path.Combine(root,"game"),game,Path.Combine(root,"app.db"));
            Assert.Equal(new[]{"Chest item"},store.AssetItemNames["nu_m_ar_cloth01.cdf"]);
            Assert.Equal(new[]{"Head item"},store.AssetItemNames["nu_m_hm_cloth01.cdf"]);
            using var data=JsonDocument.Parse(store.SorterUiData("nu"));
            Assert.Equal("Chest item",data.RootElement.GetProperty("assetNames").GetProperty("nu_m_ar_cloth01.cdf")[0].GetString());
        }
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
    }

}
