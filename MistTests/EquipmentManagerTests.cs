// Author: AAmistAI
using MistApp.Equipment;
using Microsoft.Data.Sqlite;
namespace MistTests;
public sealed class EquipmentManagerTests
{
    [Fact]
    public void RetiringSorterDropsOnlyItsPlanTablesAndDoesNotRecreateThem()
    {
        var path = Path.Combine(Path.GetTempPath(), "mist-equipment-" + Guid.NewGuid() + ".sqlite3");
        try
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE equipment_baseline (family TEXT);
                CREATE TABLE equipment_edited (family TEXT);
                CREATE TABLE equipment_annotations (subject_key TEXT PRIMARY KEY, note TEXT NOT NULL, action TEXT NOT NULL);
                INSERT INTO equipment_annotations VALUES ('asset:1', 'Keep this note', '');
                """;
            cmd.ExecuteNonQuery();

            EquipmentDatabase.RemoveRetiredSorterTables(path);
            EquipmentDatabase.RemoveRetiredSorterTables(path);
            var repo = new EquipmentDatabase(path);
            Assert.Throws<NotSupportedException>(repo.SaveEdited);
            Assert.Equal("Keep this note", repo.LoadComments()["asset:1"].Note);
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE name IN ('equipment_baseline', 'equipment_edited')";
            Assert.Equal(0L, cmd.ExecuteScalar());
        }
        finally { File.Delete(path); }
    }
    [Theory]
    [InlineData("objects/nu_m_ar_dynasty_common01.cdf", "dynasty_common01")]
    [InlineData("wa_f_hm_ayanad_cloth01.cdf", "ayanad_cloth01")]
    public void FamilyParsingRemovesContextAndSlot(string path,string expected)=>Assert.Equal(expected,EquipmentStore.FamilyOf(path));
    [Fact]
    public void ModuleIsSingleInstanceWithManageContext()
    {var module=new EquipmentModule();Assert.Equal("equipment",module.ModuleId);Assert.True(module.DataWindow.SingleInstance);Assert.Equal(new[]{"Manage",EquipmentModule.ArmourMode,EquipmentModule.WeaponMode},module.DataWindow.Modes.Select(m=>m.Name));}
}
