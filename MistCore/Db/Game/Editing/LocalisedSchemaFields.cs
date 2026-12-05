// Author: AAmistAI
namespace MistCore.Db.Game.Editing;

/// <summary>Known fields protected before they have translation rows. Shared by the compiler and runtime checks.</summary>
internal static class LocalisedSchemaFields
{
    internal static readonly (string Table, string Field)[] Known =
    [
        ("items", "name"), ("items", "description"), ("skills", "name"),
        ("crafts", "title"), ("crafts", "desc")
    ];
}
