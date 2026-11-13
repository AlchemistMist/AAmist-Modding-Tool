// Author: AAmistAI
using MistApp.Shell;
using MistCore.DataWindow;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;

namespace MistTests.Entities;

public sealed class InformationTests
{
    [Fact]
    public void EnumEditor_KeepsUnknownValuesAndWritesIdsWhileRespectingNullAndViewMode()
    {
        var field = new EntityEditorView.FieldEditor(new("kind_id", "INTEGER", false, false), 999L, false,
            new(new("Requirement meaning", "enum_unit_req_kinds"), [new(42, "Mother faction")]));
        Assert.Equal(999, field.EnumChoice!.Id); Assert.Contains("Unknown", field.EnumChoice.Name);
        Assert.False(field.CanChooseEnum); Assert.False(field.Dirty);
        field.SetEditing(true); Assert.True(field.CanChooseEnum);
        field.EnumChoice = field.EnumOptions.Single(o => o.Id == 42);
        Assert.Equal("42", field.Value); Assert.Equal(42L, field.Capture()); Assert.True(field.Dirty);
        Assert.Contains("Requirement meaning", field.Hint);
        field.IsNull = true; Assert.False(field.CanChooseEnum); Assert.Null(field.Capture());
        field.IsNull = false; Assert.True(field.CanChooseEnum);
        field.SetEditing(false); Assert.False(field.CanChooseEnum);
        var locked = new EntityEditorView.FieldEditor(new("id", "INTEGER", true, true), 42L, true,
            new(new("Identity", "test_enum"), [new(42, "Known")]));
        locked.SetEditing(true); Assert.False(locked.CanChooseEnum);
    }
    [Fact]
    public void GameText_FormatsNamesAndMarkers_PreservesSuffixesRawTextAndUnknownTokens()
    {
        var raw = "|nn;Kill @NPC_NAME(3492)es. |cffffffffUse @ITEM_NAME(1).|r @UNKNOWN(2) @NPC_NAME(999)";
        EntityInformation Resolve(PinnedReference reference) => new(reference, reference.Table == "npcs" ? "Solzreed Fox" : "Test item", null,
            reference.Id != 999, new Dictionary<string, object?>());
        var result = GameTextFormatter.Format(raw, Resolve);
        Assert.Equal("Kill Solzreed Foxes. Use Test item. @UNKNOWN(2) @NPC_NAME(999)", result.PlainText);
        Assert.Equal(raw, result.Raw);
        Assert.Equal(new PinnedReference("npcs", 3492), result.Parts.First(p => p.Entity is not null).Entity!.Reference);
        Assert.Equal(2, result.Parts.Count(p => p.Entity is not null));
    }
}
