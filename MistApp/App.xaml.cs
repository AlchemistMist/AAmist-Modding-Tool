// Author: AAmistAI

using System.Diagnostics;
using System.IO;
using System.Windows;
using MistApp.Shell;
using MistCore;
using MistCore.Db;
using MistCore.Db.App;
using MistCore.Db.Game;
using MistCore.Tools;
using MistCore.Tools.GameDb;
using MistModules.Contracts;

namespace MistApp;

public partial class App : Application
{
    private DatabaseRegistry? _dbRegistry;
    private ModuleRegistry? _modules;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // THEME-02: make the implicit Window style (Background/Foreground)
        // apply to every Window subclass, not just plain Window instances.
        // Must run before any window is created.
        FrameworkElement.StyleProperty.OverrideMetadata(
            typeof(Window),
            new FrameworkPropertyMetadata { DefaultValue = FindResource(typeof(Window)) });

        // Dispatcher crash guard. Binding-time and render-time exceptions
        // bypass local try/catch and kill the process. Log them, tell the
        // user, keep running.
        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                Directory.CreateDirectory(BootPaths.LogsDir);
                File.AppendAllText(
                    Path.Combine(BootPaths.LogsDir, "crash.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {args.Exception}\r\n\r\n");
            }
            catch { /* logging must not throw from the crash handler */ }

            MessageBox.Show(
                $"Unexpected error:\n{args.Exception.Message}\n\nDetails written to logs\\crash.log.",
                "Mist Modding Tool",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        // ---------------------------------------------------------------
        // Boot sequence (PRD-001 order)
        // ---------------------------------------------------------------

        // 1. Create DatabaseRegistry
        var dbRegistry = new DatabaseRegistry();

        // 2. Open AppDatabase (create data\app.sqlite3 if missing).
        //    Failure here is fatal - the app cannot function without app state.
        var appDb = new AppDatabase(BootPaths.AppDatabase);
        dbRegistry.Register(appDb);
        try
        {
            appDb.Open();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Failed to open app database:\n{ex.Message}\n\nPath: {BootPaths.AppDatabase}",
                "Mist Modding Tool - Fatal Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
            return;
        }

        // 3. Open GameDatabase (tolerate absent file, not an error)
        var gameDb = new GameDatabase(BootPaths.GameDatabase);
        dbRegistry.Register(gameDb);
        gameDb.Open();

        // 4. Create Router (no consumers until modules register handlers)
        var router = new Router();

        // 5. Create ToolCatalog, register core tools
        var catalog = new ToolCatalog();
        catalog.Register(new HelloTool());

        var gameDbPaths = new GameDbPaths(
            BootPaths.SourceClientDb,
            BootPaths.SqlBaseDir,
            BootPaths.SqlUpdateDir,
            BootPaths.GameDatabase);
        catalog.Register(new DumpSqlBaseTool(gameDbPaths, BootPaths.LogsDir));
        catalog.Register(new BuildMistCompactTool(gameDbPaths, BootPaths.LogsDir, gameDb, router));

        // 6. Create ModuleRegistry, register modules
        var modules = new ModuleRegistry();
        modules.Register(new MistModules.Maps.MapsModule());
        modules.Register(new MistModules.Items.ItemsModule());
        modules.Register(new MistApp.Equipment.EquipmentModule());
        modules.Register(new MistApp.Spreadsheets.SpreadsheetModule());
        modules.Register(new MistModules.Crafts.CraftsModule());
        modules.Register(new MistModules.Loot.LootModule());
        modules.Register(new MistModules.Skills.SkillsModule());
        modules.Register(new MistModules.Buffs.BuffsModule());
        modules.Register(new MistModules.Quests.QuestsModule());
        modules.Register(new MistModules.Simulator.SimulatorModule());
        modules.Register(new MistModules.Doodads.DoodadsModule());

        modules.Register(new MistModules.Npcs.NpcsModule());
        modules.Register(new MistModules.Vendors.VendorsModule());
        modules.Register(new MistModules.Trade.TradeModule());

        // 7. InitializeAll modules (log failures, do not crash)
        var initFailures = modules.InitializeAll();
        foreach (var (moduleId, error) in initFailures)
        {
            Trace.TraceWarning($"Module '{moduleId}' failed to initialize: {error.Message}");
        }

        // 8. Create DataWindowContentRegistry (modules register content at boot)
        var contentRegistry = new DataWindowContentRegistry();
        contentRegistry.Register("spreadsheets", new DataWindowContentRegistration(new()
        {
            ["Library"] = new DataWindowModeFactory { ViewFactory = () => new MistApp.Spreadsheets.SpreadsheetWorkspace(BootPaths.AppDatabase) }
        }));
        contentRegistry.Register("equipment", new DataWindowContentRegistration(new()
        {
            ["Manage"] = new DataWindowModeFactory { ViewFactory = () => new MistApp.Equipment.EquipmentWorkspace(gameDb, router) },
            [MistApp.Equipment.EquipmentModule.ArmourMode] = new DataWindowModeFactory { ViewFactory = () => new MistApp.Equipment.ArmourAssetManagerMode() }
        }));
        var ahBotPrices = new MistModules.Items.Services.AhBotService(BootPaths.AhBotData);
        var itemService = new MistModules.Items.Services.ItemService(gameDb);
        var itemIcons = new MistCore.Data.Imaging.IconLoader(BootPaths.GameAssetsDir,
            Path.Combine(BootPaths.ExeDir, "Mist_game_data"));
        var information = new EntityInspectorHost(gameDb, itemIcons, (module, id) => router.Send(new OpenEntityEditorRequest(module, id)));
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
        var craftService = new MistModules.Crafts.Services.CraftService(gameDb) { AhBotPrices = ahBotPrices };
        var skillsService = new MistModules.Skills.Services.SkillsService(gameDb);
        var doodadsService = new MistModules.Doodads.Services.DoodadsService(gameDb);
        contentRegistry.Register("crafts", new DataWindowContentRegistration(new()
        {
            ["Browse"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Crafts.Layout.CraftsView(craftService,
                    new MistModules.Items.Layout.ItemsView(itemService, itemIcons,
                        listColumns: ["Icon", "Id", "Name"]),
                    iconFactory: filename => itemIcons.Load(filename) is { } image
                        ? MistModules.Items.Layout.DdsBitmap.Create(image) : null)
            },
            ["Folio"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Crafts.Layout.FolioView(craftService,
                    filename => itemIcons.Load(filename) is { } image ? MistModules.Items.Layout.DdsBitmap.Create(image) : null)
            },
            ["Equipment crafting"] = new DataWindowModeFactory
            {
                ViewFactory = () => new MistModules.Crafts.Layout.EquipmentCraftingView(craftService,
                    new MistModules.Items.Layout.ItemsView(itemService, itemIcons, listColumns: ["Icon", "Id", "Name"], detailsVisible: false, selectionOnly: true),
                    filename => itemIcons.Load(filename) is { } image ? MistModules.Items.Layout.DdsBitmap.Create(image) : null,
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

        var lootService = new MistModules.Loot.Services.LootService(gameDb);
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
            filename => itemIcons.Load(filename) is { } image ? MistModules.Items.Layout.DdsBitmap.Create(image) : null);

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
                    filename => itemIcons.Load(filename) is { } image ? MistModules.Items.Layout.DdsBitmap.Create(image) : null)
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
            filename => itemIcons.Load(filename) is { } image ? MistModules.Items.Layout.DdsBitmap.Create(image) : null,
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

        // 9. Build MainWindow and show
        var mainWindow = new MainWindow(catalog, gameDb, router, modules, contentRegistry,
            mapContentRegistry: mapContentRegistry);
        mainWindow.Show();

        // Stash references for OnExit cleanup
        _dbRegistry = dbRegistry;
        _modules = modules;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Shutdown modules first, then close databases.
        if (_modules is not null)
        {
            var shutdownFailures = _modules.ShutdownAll();
            foreach (var (moduleId, error) in shutdownFailures)
            {
                Trace.TraceWarning($"Module '{moduleId}' failed to shutdown: {error.Message}");
            }
        }

        try
        {
            _dbRegistry?.CloseAll();
        }
        catch (AggregateException ex)
        {
            foreach (var inner in ex.InnerExceptions)
                Trace.TraceWarning($"Database close error: {inner.Message}");
        }

        base.OnExit(e);
    }
}
