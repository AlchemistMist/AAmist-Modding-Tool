// Author: AAmistAI
using MistApp.Equipment;
using Microsoft.Data.Sqlite;
namespace MistTests;
public sealed class EquipmentManagerTests
{
    [Fact]
    public void EditedRowsSurviveRefreshRenameAndDeletionWithoutChangingBaseline()
    {
        var path=Path.Combine(Path.GetTempPath(),"mist-equipment-"+Guid.NewGuid()+".sqlite3");
        try
        {
            var repo=new EquipmentDatabase(path);
            repo.RefreshBaseline([new(){RowId="source1",Family="dynasty_common01",Ilvl="50"},new(){RowId="source2",Family="deleted"}]);
            var rows=repo.LoadEdited();rows.RemoveAll(r=>r.RowId=="source2");
            rows[0].Family="new_family";rows[0].Comment="Move, then review \"head\"\nSecond line";rows[0].Ilvl="80";repo.SaveEdited(rows);
            repo.RefreshBaseline([new(){RowId="source1",Family="dynasty_common01",Ilvl="55"},new(){RowId="source2",Family="deleted"},new(){RowId="source3",Family="added"}]);
            var saved=repo.LoadEdited();Assert.Equal(2,saved.Count);Assert.DoesNotContain(saved,r=>r.Family=="deleted");
            var edit=Assert.Single(saved,r=>r.RowId=="source1");Assert.Equal("80",edit.Ilvl);Assert.Equal("new_family",edit.Family);Assert.Contains("\nSecond line",edit.Comment);
            using var db=new SqliteConnection("Data Source="+path);db.Open();using var cmd=db.CreateCommand();cmd.CommandText="SELECT ilvl FROM equipment_baseline WHERE row_id='source1'";Assert.Equal("55",cmd.ExecuteScalar());
            var other=new EquipmentDatabase(path);var otherRows=other.LoadEdited();otherRows[0].Comment="external edit";other.SaveEdited(otherRows);
            Assert.Throws<InvalidOperationException>(()=>repo.SaveEdited(saved));
        }
        finally{SqliteConnection.ClearAllPools();File.Delete(path);}
    }
    [Theory]
    [InlineData("objects/nu_m_ar_dynasty_common01.cdf", "dynasty_common01")]
    [InlineData("wa_f_hm_ayanad_cloth01.cdf", "ayanad_cloth01")]
    public void FamilyParsingRemovesContextAndSlot(string path,string expected)=>Assert.Equal(expected,EquipmentStore.FamilyOf(path));
    [Fact]
    public void ModuleIsSingleInstanceWithManageContext()
    {var module=new EquipmentModule();Assert.Equal("equipment",module.ModuleId);Assert.True(module.DataWindow.SingleInstance);Assert.Equal(new[]{"Manage",EquipmentModule.ArmourMode},module.DataWindow.Modes.Select(m=>m.Name));}
}
