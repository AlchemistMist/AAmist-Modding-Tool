// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;
using MistApp.Shell;

namespace MistTests.Entities;

public sealed class UnitModifierInformationTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistModifierInfo_" + Guid.NewGuid());
    private readonly GameDatabase _db;
    public UnitModifierInformationTests()
    {
        Directory.CreateDirectory(_folder); var path = Path.Combine(_folder, "modifiers.sqlite3");
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = """
                CREATE TABLE npcs (id INTEGER PRIMARY KEY,name TEXT);
                INSERT INTO npcs VALUES (7,'Test NPC');
                CREATE TABLE enum_unit_attribute (id INTEGER PRIMARY KEY,name TEXT);
                INSERT INTO enum_unit_attribute VALUES (6,'max_health'),(16,'melee_critical'),(36,'mainhand_speed');
                CREATE TABLE enum_unit_modifier_type (id INTEGER PRIMARY KEY,name TEXT);
                INSERT INTO enum_unit_modifier_type VALUES (0,'value'),(1,'percent');
                CREATE TABLE unit_modifiers (id INTEGER PRIMARY KEY,owner_id INTEGER,owner_type TEXT,unit_attribute_id INTEGER,unit_modifier_type_id INTEGER,value INTEGER,linear_level_bonus INTEGER,dynamic_value INTEGER,enable boolean);
                INSERT INTO unit_modifiers VALUES (1,7,'Npc',6,1,-15,0,0,'t'),(2,7,'Npc',16,0,1000,0,0,'t'),(3,7,'Npc',999,999,10000,0,0,'t');
                """; cmd.ExecuteNonQuery();
        }
        _db = new(path); _db.Open();
    }
    private EntityService Service() => new(_db, new("Test", "npcs", [new("npcs", "id", "unit_modifiers", "owner_id", "owner_type", "Npc")], [], []));
    [Fact]
    public void CommonMetadata_DecodesModifierEnumsWithoutModuleOptIn_AndLeavesValuesRaw()
    {
        var service = Service(); var detail = service.Load(7); var fields = service.GetFieldPresentations(detail);
        Assert.Equal("Max health", fields["unit_modifiers.unit_attribute_id"].Options.Single(o => o.Id == 6).Name);
        Assert.Equal("Percent", fields["unit_modifiers.unit_modifier_type_id"].Options.Single(o => o.Id == 1).Name);
        Assert.Equal("Value", fields["unit_modifiers.unit_modifier_type_id"].Options.Single(o => o.Id == 0).Name);
        Assert.Null(fields["unit_modifiers.value"].Definition.EnumTable);
        Assert.Contains("No normalization", fields["unit_modifiers.value"].Definition.Description);
        Assert.Equal(new long[] {-15,1000,10000}, detail.Records.Where(r=>r.Table=="unit_modifiers").Select(r=>EntityValue.Number(r,"value")));
        var unknown = detail.Records.Single(r=>r.Table=="unit_modifiers" && r.Id==3);
        var editor = new EntityEditorView.FieldEditor(unknown.Columns.Single(c=>c.Name=="unit_attribute_id"),999L,false,fields["unit_modifiers.unit_attribute_id"]);
        Assert.Equal(999,editor.EnumChoice!.Id); Assert.False(editor.Dirty);
    }
    [Fact]
    public void EditingAnAttribute_SavesTheSelectedIdWithoutRescalingItsValue()
    {
        var service = Service(); var detail = service.Load(7);
        var row = detail.Records.Single(r=>r.Table=="unit_modifiers" && r.Id==2);
        var field = new EntityEditorView.FieldEditor(row.Columns.Single(c=>c.Name=="unit_attribute_id"),16L,false,service.GetFieldPresentations(detail)["unit_modifiers.unit_attribute_id"]);
        field.SetEditing(true); field.EnumChoice = field.EnumOptions.Single(o=>o.Id==36);
        var edited = detail.Records.Select(r=>r==row ? r with {Values = new(r.Values) { ["unit_attribute_id"] = field.Capture() }} : r).ToList();
        var saved = service.Apply(detail,edited).Records.Single(r=>r.Table=="unit_modifiers" && r.Id==2);
        Assert.Equal(36L,saved.Values["unit_attribute_id"]); Assert.Equal(1000L,saved.Values["value"]);
    }
    [Fact]
    public void MissingModifierTypeTable_UsesVerifiedFallbacks()
    {
        using (var c = _db.OpenConnection(false))
        {
            using var cmd = c.CreateCommand(); cmd.CommandText="DROP TABLE enum_unit_modifier_type"; cmd.ExecuteNonQuery();
        }
        var service = Service();
        Assert.Equal(new long[] {0,1},service.GetFieldPresentations(service.Load(7))["unit_modifiers.unit_modifier_type_id"].Options.Select(o=>o.Id));
    }
    public void Dispose() { _db.Dispose(); Directory.Delete(_folder,true); }
}
