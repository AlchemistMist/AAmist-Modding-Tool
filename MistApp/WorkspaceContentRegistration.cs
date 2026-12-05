using System.IO;
using MistApp.Shell;
using MistCore;
using MistCore.Db.App;
using MistCore.Db.Game;
using MistModules.Contracts;

namespace MistApp;

internal static class WorkspaceContentRegistration
{
    internal static (DataWindowContentRegistry Data, MapWindowContentRegistry Map) Create(
        GameDatabase gameDb, AppDatabase appDb, Router router)
    {
        var contentRegistry = new DataWindowContentRegistry();
        contentRegistry.Register("spreadsheets", new DataWindowContentRegistration(new()
        {
            ["Library"] = new DataWindowModeFactory { ViewFactory = () => new MistApp.Spreadsheets.SpreadsheetWorkspace(BootPaths.AppDatabase) }
        }));
        contentRegistry.Register("equipment", new DataWindowContentRegistration(new()
        {
            ["Manage"] = new DataWindowModeFactory { ViewFactory = () => new MistApp.Equipment.EquipmentWorkspace(gameDb, router, appDb) },
            [MistApp.Equipment.EquipmentModule.ArmourMode] = new DataWindowModeFactory { ViewFactory = () => new MistApp.Equipment.ArmourAssetManagerMode() },
            [MistApp.Equipment.EquipmentModule.WeaponMode] = new DataWindowModeFactory { ViewFactory = () => new MistApp.Equipment.WeaponAssetManagerMode() }
        }));
        var ahBotPrices = new MistModules.Items.Services.AhBotService(BootPaths.AhBotData);
        var itemService = new MistModules.Items.Services.ItemService(gameDb);
        var itemIcons = new MistCore.Data.Imaging.IconLoader(BootPaths.GameAssetsDir,
            Path.Combine(BootPaths.ExeDir, "Mist_game_data"));
        var iconService = new MistModules.Icons.Services.IconService(gameDb, itemIcons);
        System.Windows.Media.Imaging.BitmapSource? LoadIcon(string? filename) => iconService.LoadForDisplay(filename);
        contentRegistry.Register("icons", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory { ViewFactory = () => new MistModules.Icons.Layout.IconsView(iconService) }
        }));
        var information = new EntityInspectorHost(gameDb, itemIcons, (module, id) => router.Send(new OpenEntityEditorRequest(module, id)));
        contentRegistry.Register(MistModules.Localisation.LocalisationModule.Id, new DataWindowContentRegistration(new()
        {
            [MistModules.Localisation.LocalisationModule.EditMode] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistApp.Localisation.TranslationEditor(
                    new MistModules.Localisation.TranslationService(gameDb), gameDb.Localisation.PreferredColumn)
            }
        }));
        contentRegistry.Register("items", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Items.Layout.ItemsView(itemService, itemIcons)
            },
            ["AH bot"] = new DataWindowModeFactory { ViewFactory = () => new MistModules.Items.Layout.AhBotView(ahBotPrices, itemService, itemIcons) },
            ["Asset lookup"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Items.Layout.ItemsView(itemService, itemIcons, assetLookup: true)
            }
        }));
        var lootService = new MistModules.Loot.Services.LootService(gameDb, itemService);
        var craftService = new MistModules.Crafts.Services.CraftService(gameDb, itemService) { AhBotPrices = ahBotPrices, LootPacks = lootService };
        var skillsService = new MistModules.Skills.Services.SkillsService(gameDb);
        var doodadsService = new MistModules.Doodads.Services.DoodadsService(gameDb);
        contentRegistry.Register("crafts", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Crafts.Layout.CraftsView(craftService,
                    new MistModules.Items.Layout.ItemsView(itemService, itemIcons,
                        listColumns: ["Icon", "Id", "Name"]),
                    iconFactory: LoadIcon)
            },
            ["Folio"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Crafts.Layout.FolioView(craftService,
                    LoadIcon)
            },
            ["Equipment crafting"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Crafts.Layout.EquipmentCraftingView(craftService,
                    new MistModules.Items.Layout.ItemsView(itemService, itemIcons, listColumns: ["Icon", "Id", "Name"], detailsVisible: false, selectionOnly: true),
                    LoadIcon,
                    new MistModules.Crafts.Services.EquipmentCraftSetStore(BootPaths.AppDatabase))
            },
            ["Crafting skills"] = new DataWindowModeFactory
            {
                ViewFactory = () => new CraftingSkillsView(
                    new MistModules.Crafts.Services.CraftingSkillsService(gameDb, skillsService.Profile), craftService)
            },
            ["Workbenches"] = new DataWindowModeFactory
            {
                ViewFactory = () => new WorkbenchesView(
                    new MistModules.Crafts.Services.WorkbenchService(gameDb, doodadsService.Profile),
                    new MistModules.Crafts.Services.CraftPackService(gameDb))
            }
        }));

        contentRegistry.Register("loot", new DataWindowContentRegistration(new()
        {
            ["Loot packs"] = new DataWindowModeFactory { ViewFactory = () => CreateLootView(false) },
            ["Select items"] = new DataWindowModeFactory { ViewFactory = () => CreateLootView(true) },
            ["Loot Sheets"] = new DataWindowModeFactory { ViewFactory = () => new MistModules.Loot.Layout.LootSheetsView(
                new MistModules.Loot.Services.LootSheetStore(BootPaths.AppDatabase), lootService,
                (MistModules.Loot.Layout.LootView)CreateLootView(false)) }
        }));
        System.Windows.FrameworkElement CreateLootView(bool selectItems) => new MistModules.Loot.Layout.LootView(
            lootService, new MistModules.Items.Layout.ItemsView(itemService, itemIcons,
                listColumns: ["Icon", "Id", "Name"], detailsVisible: false), selectItems,
            LoadIcon);

        contentRegistry.Register("quests", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory { ViewFactory = () => new QuestsView(new MistModules.Quests.Services.QuestsService(gameDb)) },
            ["Quest Info"] = new DataWindowModeFactory { ViewFactory = () => new QuestsView(new MistModules.Quests.Services.QuestsService(gameDb), itemIcons, questInfo: true, inspector: information) },
            ["Editor"] = new DataWindowModeFactory { ViewFactory = () => new QuestEditorView(new MistModules.Quests.Services.QuestsService(gameDb), itemIcons) }
        }));
        contentRegistry.Register("skills", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory { ViewFactory = () => new SkillsView(new MistModules.Skills.Services.SkillsService(gameDb), itemIcons) }
        }));
        contentRegistry.Register("buffs", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory { ViewFactory = () => new BuffsView(new MistModules.Buffs.Services.BuffsService(gameDb), itemIcons) }
        }));
        contentRegistry.Register("simulator", new DataWindowContentRegistration(new()
        {
            ["Skills"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Simulator.Layout.SkillSimulatorView(skillsService, itemIcons)
            },
            ["Attribute Weights"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Simulator.Layout.AttributeWeightsView(gameDb)
            }
        }));
        contentRegistry.Register("doodads", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory { ViewFactory = () => new EntityEditorView(doodadsService) }
        }));

        var npcsService = new MistModules.Npcs.Services.NpcsService(gameDb);
        information.Register("npcs", () => npcsService, "npcs");
        information.Register("doodad_almighties", () => doodadsService, "doodads");
        information.Register("skills", () => skillsService, "skills");
        information.Register("buffs", () => new MistModules.Buffs.Services.BuffsService(gameDb), "buffs");
        information.Register("quest_contexts", () => new MistModules.Quests.Services.QuestsService(gameDb), "quests");
        var vendorsService = new MistModules.Vendors.Services.VendorsService(gameDb);
        contentRegistry.Register("npcs", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory { ViewFactory = () => new EntityEditorView(npcsService) },
            ["Summons"] = new DataWindowModeFactory { ViewFactory = () => new SummonsView(new(gameDb), appDb, itemIcons) },
            ["NPC Outfit"] = new DataWindowModeFactory { ViewFactory = () => new NpcOutfitView(gameDb, new MistModules.Npcs.Services.NpcSpawnersService(gameDb, BootPaths.MainWorldSourceRoot), itemIcons) },
            ["Weapon Packs"] = new DataWindowModeFactory { ViewFactory = () => new NpcOutfitView(gameDb, new MistModules.Npcs.Services.NpcSpawnersService(gameDb, BootPaths.MainWorldSourceRoot), itemIcons, weapons: true) },
            ["NPC Spawners"] = new DataWindowModeFactory { ViewFactory = () => new NpcSpawnersView(new MistModules.Npcs.Services.NpcSpawnersService(gameDb, BootPaths.MainWorldSourceRoot)) },
            ["NPC Cards"] = new DataWindowModeFactory { ViewFactory = () => new NpcCardsView(System.IO.Path.Combine(BootPaths.ExeDir, "Mist_game_data", "npc_cards")) }
        }));
        contentRegistry.Register("vendors", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Vendors.Layout.VendorsView(vendorsService,
                    new MistModules.Items.Layout.ItemsView(itemService, itemIcons,
                        listColumns: ["Icon", "Id", "Name"], detailsVisible: false),
                    LoadIcon)
            }
        }));

        var tradeService = new MistModules.Trade.Services.TradeService(gameDb);
        var cargoRules = new MistModules.Trade.Services.CargoRulesService(gameDb);
        contentRegistry.Register("trade", new DataWindowContentRegistration(new()
        {
            ["Pack browser"] = new DataWindowModeFactory { ViewFactory = () => TradeView(MistModules.Trade.Services.TradeMode.Packs) },
            ["Turn-in browser"] = new DataWindowModeFactory { ViewFactory = () => TradeView(MistModules.Trade.Services.TradeMode.TurnIns) },
            ["Cargo"] = new DataWindowModeFactory { ViewFactory = () => TradeView(MistModules.Trade.Services.TradeMode.Cargo) },
            ["Pack prices"] = new DataWindowModeFactory { ViewFactory = () => TradeView(MistModules.Trade.Services.TradeMode.Prices) }
        }));
        MistModules.Trade.Layout.TradeView TradeView(MistModules.Trade.Services.TradeMode mode) => new(tradeService, cargoRules, mode,
            LoadIcon,
            (module, id) => router.Send(new OpenEntityEditorRequest(module, id)));

        var mapContentRegistry = new MapWindowContentRegistry();
        mapContentRegistry.Register("quests", new MapWindowContentRegistration(new()
        {
            ["Editor"] = new MapWindowModeFactory { ViewFactory = () => new QuestEditorView(new MistModules.Quests.Services.QuestsService(gameDb), itemIcons) }
        }));
        var mapTextures = new MistModules.Maps.Services.MapTextureCatalog(
            BootPaths.GameAssetsDir, Path.Combine(BootPaths.ExeDir, "Mist_game_data"));
        mapContentRegistry.Register("maps", new MapWindowContentRegistration(new()
        {
            ["Browse"] = new MapWindowModeFactory
            {
                ViewFactory = () => new MistModules.Maps.Layout.MapsMapView(mapTextures)
            },
            ["Main world"] = new MapWindowModeFactory
            {
                ViewFactory = () => new MistModules.Maps.Layout.MainWorldMapView(
                    new MistModules.Maps.Services.MainWorldMapService(
                        Path.Combine(BootPaths.ExeDir, "Mist_game_data", "maps", "main_world_map_metadata.sqlite3"),
                        BootPaths.MainWorldSourceRoot, BootPaths.GameAssetsDir, Path.Combine(BootPaths.ExeDir, "Mist_game_data")))
            }
        }));

        return (contentRegistry, mapContentRegistry);
    }
}
