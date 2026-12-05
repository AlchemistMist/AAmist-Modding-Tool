// Author: AAmistAI
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistApp.Equipment;
namespace MistTests;
public sealed class EquipmentOrganizingTests
{
    [Fact]
    public void GenderRowsInsertAndReorderWithoutChangingOppositeGenderOrSourceIdentity()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-sorter-"+Guid.NewGuid());Directory.CreateDirectory(Path.Combine(root,"game"));
        try{
            var compact=Path.Combine(root,"compact.sqlite3");using(var db=new SqliteConnection("Data Source="+compact)){db.Open();using var cmd=db.CreateCommand();cmd.CommandText="""
                CREATE TABLE item_assets(id INTEGER,path TEXT);CREATE TABLE localized_texts(idx INTEGER,en_us TEXT,tbl_name TEXT,tbl_column_name TEXT);
                CREATE TABLE item_armor_assets(armor_asset_id INTEGER,asset_id INTEGER);CREATE TABLE armor_assets(id INTEGER,default_asset_id INTEGER);
                CREATE TABLE item_armors(item_id INTEGER,asset_id INTEGER,asset2_id INTEGER);CREATE TABLE items(id INTEGER,name TEXT,level INTEGER,category_id INTEGER);
                INSERT INTO item_assets VALUES(1,'objects/nu_m_ar_cloth01.cdf'),(2,'objects/nu_f_ar_cloth01.cdf'),(3,'objects/nu_m_ar_cloth02.cdf'),(4,'objects/nu_f_ar_cloth02.cdf'),(5,'objects/nu_m_ar_cloth03.cdf'),(6,'objects/nu_f_ar_cloth03.cdf'),(7,'objects/nu_f_pt_skirt01.cdf'),(8,'objects/nu_f_pt_pants01.cdf');
                """;cmd.ExecuteNonQuery();}
            using var game=new GameDatabase(compact);game.Open();var app=Path.Combine(root,"app.sqlite3");var store=new EquipmentStore(Path.Combine(root,"game"),game,app);
            var male=store.AssetPlan().Single(p=>p.SourceToken=="ar_cloth01"&&p.Gender=="m");var female=store.AssetPlan().Single(p=>p.SourceToken=="ar_cloth01"&&p.Gender=="f");Assert.NotEqual(male.AssetId,female.AssetId);Assert.Equal(male.LegacyAssetId,female.LegacyAssetId);
            string Row(string family)=>store.Rows.Single(r=>r.Family==family).RowId;
            store.Organize("reorderFamily",Row("cloth01"),null,Row("cloth03"),null,false,"m","below");
            Assert.Equal("cloth03",store.AssetPlan().Single(p=>p.AssetId==male.AssetId).Family);Assert.Equal("cloth01",store.AssetPlan().Single(p=>p.AssetId==female.AssetId).Family);
            Assert.Equal("cloth01",store.AssetPlan().Single(p=>p.SourceToken=="ar_cloth02"&&p.Gender=="m").Family);
            store.Organize("insertRow",Row("cloth02"),null,null,null,false,null,"above");Assert.Contains(store.Rows,r=>r.Family=="cloth02"&&r.Chest=="");Assert.Equal("cloth04",store.AssetPlan().Single(p=>p.AssetId==male.AssetId).Family);Assert.Equal("cloth01",store.AssetPlan().Single(p=>p.AssetId==female.AssetId).Family);Assert.Contains(store.Rows,r=>r.Family=="skirt01");
            store.Organize("movePiece",female.RowId,female.AssetId,Row("cloth02"),null,true,"f");Assert.Equal("cloth02",store.AssetPlan().Single(p=>p.AssetId==female.AssetId).Family);Assert.Equal("cloth04",store.AssetPlan().Single(p=>p.AssetId==male.AssetId).Family);
            var skirt=store.AssetPlan().Single(p=>p.SourceToken=="pt_skirt01");store.Organize("moveVariant",skirt.RowId,skirt.AssetId,Row("cloth02"),null,false,"f");Assert.Equal("cloth02",store.AssetPlan().Single(p=>p.AssetId==skirt.AssetId).Family);
            var pants=store.AssetPlan().Single(p=>p.SourceToken=="pt_pants01");store.Organize("moveVariant",pants.RowId,pants.AssetId,Row("cloth02"),null,false,"f");var variants=store.AssetPlan().Where(p=>p.Family=="cloth02"&&p.Gender=="f"&&p.Slot=="pt").ToArray();Assert.Equal(2,variants.Length);Assert.Equal(2,variants.Select(p=>p.PlannedName).Distinct().Count());
            Assert.True(store.HasUnsavedChanges);Assert.NotEmpty(store.SessionHistory());Assert.Throws<NotSupportedException>(store.SaveChanges);
            var reload=new EquipmentStore(Path.Combine(root,"game"),game,app);Assert.Equal("cloth01",reload.AssetPlan().Single(p=>p.AssetId==female.AssetId).Family);Assert.Equal(male.SourceFiles,reload.AssetPlan().Single(p=>p.AssetId==male.AssetId).SourceFiles);
            var entries=reload.Catalogue.RootElement.GetProperty("families").EnumerateArray().SelectMany(f=>f.GetProperty("entries").EnumerateArray());var cells=entries.Single(e=>e.GetProperty("name").GetString()=="cloth02").GetProperty("cells");Assert.True(cells.TryGetProperty("nu_f",out _));Assert.True(cells.TryGetProperty("nu_m",out _));
            Assert.Empty(reload.Changes());
            Assert.Throws<ArgumentException>(()=>store.Organize("reorderFamily",Row("cloth01"),null,Row("skirt01"),null,false,"m","above"));
        }finally{SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
    }
    [Fact]
    public void RenamesAndSwapsKeepSourceIdentityWithoutSaving()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-organizing-"+Guid.NewGuid());Directory.CreateDirectory(root);Directory.CreateDirectory(Path.Combine(root,"game"));
        try
        {
            var compact=Path.Combine(root,"compact.sqlite3");using(var db=new SqliteConnection("Data Source="+compact))
            {
                db.Open();using var cmd=db.CreateCommand();cmd.CommandText="""
                CREATE TABLE item_assets(id INTEGER,path TEXT);CREATE TABLE localized_texts(idx INTEGER,en_us TEXT,tbl_name TEXT,tbl_column_name TEXT);
                CREATE TABLE item_armor_assets(armor_asset_id INTEGER,asset_id INTEGER);CREATE TABLE armor_assets(id INTEGER,default_asset_id INTEGER);
                CREATE TABLE item_armors(item_id INTEGER,asset_id INTEGER,asset2_id INTEGER);CREATE TABLE items(id INTEGER,name TEXT,level INTEGER,category_id INTEGER);
                INSERT INTO item_assets VALUES(1,'objects/nu_m_hm_guard_cloth01.cdf'),(2,'objects/nu_m_hm_guard_cloth02.cdf'),(3,'objects/nu_m_ar_guard_cloth01.cdf'),(4,'objects/nu_m_cp_guard_cloth01.cdf'),(5,'objects/nu_f_cp_guard_cloth01.cdf'),(6,'objects/nu_m_cp_guard_cloth02.cdf');
                """;cmd.ExecuteNonQuery();
            }
            using var game=new GameDatabase(compact);game.Open();var app=Path.Combine(root,"app.sqlite3");var store=new EquipmentStore(Path.Combine(root,"game"),game,app);
            var asset=store.AssetPlan().Single(p=>p.SourceToken=="hm_guard_cloth01");
            store.Organize("renameSet",asset.RowId,null,null,"guard_elite09",false);
            var renamed=store.AssetPlan().Single(p=>p.AssetId==asset.AssetId);Assert.Equal("hm_guard_elite09",renamed.PlannedName);Assert.Equal(asset.SourceFiles,renamed.SourceFiles);
            store.Rows.Reverse();
            var target=store.Rows.Single(r=>r.Family=="guard_cloth02");
            Assert.Throws<ArgumentException>(()=>store.Organize("movePiece",renamed.RowId,asset.AssetId,target.RowId,null,false));
            store.Organize("movePiece",renamed.RowId,asset.AssetId,target.RowId,null,true);
            Assert.Equal("hm_guard_cloth02",store.AssetPlan().Single(p=>p.AssetId==asset.AssetId).PlannedName);
            Assert.Equal("hm_guard_elite09",store.AssetPlan().Single(p=>p.SourceToken=="hm_guard_cloth02").PlannedName);
            var stale=store.Revision;store.Organize("renamePiece",target.RowId,asset.AssetId,null,"new_family03",false);Assert.Throws<InvalidOperationException>(()=>store.AssertRevision(stale));
            var cape=store.AssetPlan().Single(p=>p.SourceToken=="cp_guard_cloth01"&&p.Gender=="m");Assert.Single(cape.SourceFiles);
            store.Organize("renamePiece",cape.RowId,cape.AssetId,null,"cloaks03",false);
            Assert.Equal("cp_cloaks03",store.AssetPlan().Single(p=>p.AssetId==cape.AssetId).PlannedName);
            Assert.Equal(cape.OriginalRowId,store.AssetPlan().Single(p=>p.SourceToken=="cp_guard_cloth01"&&p.Gender=="f").RowId);
            store.Organize("renameSet",store.AssetPlan().Single(p=>p.AssetId==asset.AssetId).RowId,null,null,"guard_elite09",true);
            Assert.Equal("hm_guard_elite09",store.AssetPlan().Single(p=>p.AssetId==asset.AssetId).PlannedName);
            Assert.True(store.HasUnsavedChanges);Assert.NotEmpty(store.SessionHistory());Assert.Throws<NotSupportedException>(store.SaveChanges);
            var reload=new EquipmentStore(Path.Combine(root,"game"),game,app);Assert.Equal("hm_guard_cloth01",reload.AssetPlan().Single(p=>p.AssetId==asset.AssetId).PlannedName);
            Assert.Empty(reload.Changes());
            using var verify=game.OpenConnection();using var check=verify.CreateCommand();check.CommandText="SELECT path FROM item_assets WHERE id=1";Assert.Equal("objects/nu_m_hm_guard_cloth01.cdf",check.ExecuteScalar());
        }finally{SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
    }
}
