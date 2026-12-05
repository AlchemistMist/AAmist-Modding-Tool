// Author: AAmistAI
using MistCore.Localisation;
using MistModules.Contracts;

namespace MistCore.Db.Game.Editing;

/// <summary>Shared table meanings used across NPC, skill, buff and other module relationship graphs.</summary>
public static class CommonFieldDefinitions
{
    public static IReadOnlyDictionary<string, FieldDefinition> All => new Dictionary<string, FieldDefinition>
    {
        ["unit_modifiers.unit_attribute_id"] = new(UiText.Get("Entities.ModifierAttributeFieldHelp"),
            "enum_unit_attribute"),
        ["unit_modifiers.unit_modifier_type_id"] = new(UiText.Get("Entities.ModifierTypeFieldHelp"),
            "enum_unit_modifier_type", new Dictionary<long, string> { [0] = UiText.Get("Entities.FlatModifierTypeLabel"), [1] = UiText.Get("Entities.PercentModifierTypeLabel") }),
        ["unit_modifiers.value"] = new(UiText.Get("Entities.ModifierRawValueFieldHelp")),
        ["unit_modifiers.linear_level_bonus"] = new(UiText.Get("Entities.ModifierLevelBonusFieldHelp")),
        ["unit_modifiers.dynamic_value"] = new(UiText.Get("Entities.ModifierDynamicValueFieldHelp")),
        ["unit_modifiers.enable"] = new(UiText.Get("Entities.ModifierEnableFieldHelp"))
    };
}
