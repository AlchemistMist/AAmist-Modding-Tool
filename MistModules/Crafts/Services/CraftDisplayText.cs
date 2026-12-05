// Author: AAmistAI
using System.Globalization;
using MistCore.Localisation;

namespace MistModules.Crafts.Services;

internal static class CraftDisplayText
{
    // Translate only known app labels. Leave new game slot names available as data.
    public static string EquipmentSlot(string slot) => slot switch
    {
        "head" => UiText.Get("Crafts.EquipmentSlotHead"),
        "chest" => UiText.Get("Crafts.EquipmentSlotChest"),
        "waist" => UiText.Get("Crafts.EquipmentSlotWaist"),
        "legs" => UiText.Get("Crafts.EquipmentSlotLegs"),
        "hands" => UiText.Get("Crafts.EquipmentSlotHands"),
        "feet" => UiText.Get("Crafts.EquipmentSlotFeet"),
        "arms" => UiText.Get("Crafts.EquipmentSlotArms"),
        "Other" => UiText.Get("Crafts.EquipmentSlotOther"),
        "Non-equipment" => UiText.Get("Crafts.NonEquipmentSlot"),
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(slot)
    };
}
