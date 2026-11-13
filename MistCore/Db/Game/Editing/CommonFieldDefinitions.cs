// Author: AAmistAI
using MistModules.Contracts;

namespace MistCore.Db.Game.Editing;

/// <summary>Shared table meanings used across NPC, skill, buff and other module relationship graphs.</summary>
public static class CommonFieldDefinitions
{
    public static IReadOnlyDictionary<string, FieldDefinition> All { get; } = new Dictionary<string, FieldDefinition>
    {
        ["unit_modifiers.unit_attribute_id"] = new("Attribute affected by this modifier. Attribute units vary; names come from the loaded database.",
            "enum_unit_attribute"),
        ["unit_modifiers.unit_modifier_type_id"] = new("Value adds a flat amount in the attribute's own units. Percent applies a percentage to the composed attribute value.",
            "enum_unit_modifier_type", new Dictionary<long, string> { [0] = "Value", [1] = "Percent" }),
        ["unit_modifiers.value"] = new("Raw stored modifier value. For Percent, -15 means -15%. For Value, the scale depends on the attribute and its consumer; it is not universally divided by 100 or 1000. No normalization is applied when viewing or editing."),
        ["unit_modifiers.linear_level_bonus"] = new("Stored level-dependent bonus parameter. Its application depends on the modifier's owner and server handler; this view does not calculate a final character-level value."),
        ["unit_modifiers.dynamic_value"] = new("Stored dynamic modifier parameter. Its meaning depends on the owner and handler; this view does not evaluate it."),
        ["unit_modifiers.enable"] = new("Stored enable flag for this modifier. Whether this flag is enforced depends on its server loader.")
    };
}
