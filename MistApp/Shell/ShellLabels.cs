// Author: AAmistAI
using MistCore.Localisation;
using MistModules.Localisation;

namespace MistApp.Shell;

/// <summary>Presentation captions. Registry, session, automation and menu identities remain unchanged.</summary>
internal static class ShellLabels
{
    public static string ModuleTitle(string id, string fallback) => id switch
    {
        "items" => UiText.Get("Shell.ItemsModuleTitle"),
        "crafts" => UiText.Get("Shell.CraftsModuleTitle"),
        "loot" => UiText.Get("Shell.LootModuleTitle"),
        "skills" => UiText.Get("Shell.SkillsModuleTitle"),
        "buffs" => UiText.Get("Shell.BuffsModuleTitle"),
        "doodads" => UiText.Get("Shell.DoodadsModuleTitle"),
        "npcs" => UiText.Get("Shell.NpcsModuleTitle"),
        "vendors" => UiText.Get("Shell.VendorsModuleTitle"),
        "quests" => UiText.Get("Shell.QuestsModuleTitle"),
        "trade" => UiText.Get("Shell.TradeModuleTitle"),
        "icons" => UiText.Get("Shell.IconsModuleTitle"),
        "equipment" => UiText.Get("Shell.EquipmentModuleTitle"),
        "spreadsheets" => UiText.Get("Shell.SpreadsheetsModuleTitle"),
        LocalisationModule.Id => UiText.Get("Shell.LocalisationModuleTitle"),
        "simulator" => UiText.Get("Shell.SimulatorModuleTitle"),
        "maps" => UiText.Get("Shell.MapsModuleTitle"),
        "sample" => UiText.Get("Shell.SampleModuleTitle"),
        _ => fallback
    };

    public static string ModeLabel(string name) => name switch
    {
        "Browse" => UiText.Get("Common.Browse"),
        "View" => UiText.Get("Common.View"),
        "Asset lookup" => UiText.Get("Shell.AssetLookupModeLabel"),
        "AH bot" => UiText.Get("Shell.AuctionBotModeLabel"),
        "Crafting skills" => UiText.Get("Shell.CraftingSkillsModeLabel"),
        "Folio" => UiText.Get("Shell.FolioModeLabel"),
        "Workbenches" => UiText.Get("Shell.WorkbenchesModeLabel"),
        "Equipment crafting" => UiText.Get("Shell.EquipmentCraftingModeLabel"),
        "Loot packs" => UiText.Get("Shell.LootPacksModeLabel"),
        "Select items" => UiText.Get("Shell.SelectItemsModeLabel"),
        "Loot Sheets" => UiText.Get("Shell.LootSheetsModeLabel"),
        "Summons" => UiText.Get("Shell.SummonsModeLabel"),
        "NPC Outfit" => UiText.Get("Shell.NpcOutfitModeLabel"),
        "Weapon Packs" => UiText.Get("Shell.WeaponPacksModeLabel"),
        "NPC Spawners" => UiText.Get("Shell.NpcSpawnersModeLabel"),
        "NPC Cards" => UiText.Get("Shell.NpcCardsModeLabel"),
        "Quest Info" => UiText.Get("Shell.QuestInfoModeLabel"),
        "Editor" => UiText.Get("Shell.EditorModeLabel"),
        "Pack browser" => UiText.Get("Shell.TradePackBrowserModeLabel"),
        "Turn-in browser" => UiText.Get("Shell.TradeTurnInBrowserModeLabel"),
        "Cargo" => UiText.Get("Shell.CargoModeLabel"),
        "Pack prices" => UiText.Get("Shell.PackPricesModeLabel"),
        "Manage" => UiText.Get("Shell.ManageEquipmentModeLabel"),
        MistApp.Equipment.EquipmentModule.ArmourMode => UiText.Get("Shell.ArmourAssetManagerModeLabel"),
        MistApp.Equipment.EquipmentModule.WeaponMode => UiText.Get("Shell.WeaponAssetManagerModeLabel"),
        "Library" => UiText.Get("Shell.SpreadsheetLibraryModeLabel"),
        LocalisationModule.EditMode => MistApp.Localisation.UiText.Get("EditTranslations"),
        "Skills" => UiText.Get("Shell.SkillsModuleTitle"),
        "Attribute Weights" => UiText.Get("Shell.AttributeWeightsModeLabel"),
        "Main world" => UiText.Get("Shell.MainWorldModeLabel"),
        _ => name
    };

    public static string ToolMenuSegment(string segment) => segment switch
    {
        "Sample" => UiText.Get("Shell.SampleToolsMenuLabel"),
        "Game DB" => UiText.Get("Shell.GameDatabaseToolsMenuLabel"),
        "Hello" => UiText.Get("Shell.HelloToolMenuLabel"),
        "Build mist_compact" => UiText.Get("Shell.BuildCompactToolMenuLabel"),
        "Dump sql_base" => UiText.Get("Shell.DumpSqlBaseToolMenuLabel"),
        _ => segment
    };
}
