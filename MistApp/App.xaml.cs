// Author: AAmistAI

using SharedText = MistCore.Localisation.UiText;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using MistApp.Localisation;
using System.Windows;
using System.Windows.Threading;
using MistCore;
using MistCore.Db;
using MistCore.Db.App;
using MistCore.Db.Game;
using MistCore.Tools;
using MistCore.Tools.GameDb;
using MistModules.Contracts;
using MistUi.PromptContext;

namespace MistApp;

public partial class App : Application
{
    private DatabaseRegistry? _dbRegistry;
    private ModuleRegistry? _modules;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        PromptMenus.Install();

        // THEME-02: make the implicit Window style (Background/Foreground)
        // apply to every Window subclass, not just plain Window instances.
        // Must run before any window is created.
        FrameworkElement.StyleProperty.OverrideMetadata(
            typeof(Window),
            new FrameworkPropertyMetadata { DefaultValue = FindResource(typeof(Window)) });

        // Dispatcher crash guard. Binding-time and render-time exceptions
        // bypass local try/catch and kill the process. Log them, tell the
        // user, keep running.
        var crashDialogPending = false;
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

            args.Handled = true;
            if (crashDialogPending) return;
            crashDialogPending = true;
            var message = args.Exception.GetBaseException().Message;
            // A modal dialog pumps the dispatcher. Keep logging further errors without opening nested dialogs.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                try
                {
                    MessageBox.Show(SharedText.Format("Shell.UnexpectedErrorLoggedMessage", message),
                        UiText.Get("WindowTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally { crashDialogPending = false; }
            }));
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
            // Recovery can still need the original table schemas and rows.
            if (Equipment.EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir) == null)
                Equipment.EquipmentDatabase.RemoveRetiredSorterTables(appDb.FilePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                SharedText.Format("Shell.AppDatabaseOpenFailedMessage", ex.Message, BootPaths.AppDatabase),
                SharedText.Get("Shell.StartupFailureDialogTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
            return;
        }

        // 3. Open GameDatabase (tolerate absent file, not an error)
        var preferences = LanguagePreferences.Read(appDb);
        MistUi.Blender.BlenderExecutablePicker.PreferredPath = Settings.BlenderPreferences.ReadExecutable(appDb);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(preferences.Interface);
        var gameDb = new GameDatabase(BootPaths.GameDatabase, preferences.Game, preferences.Base, appDb);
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
        modules.Register(new MistModules.Localisation.LocalisationModule(UiText.Get("Localisation")));
        modules.Register(new MistModules.Items.ItemsModule());
        modules.Register(new MistModules.Icons.IconsModule());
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

        // 8. Register module workspaces.
        var (contentRegistry, mapContentRegistry) = WorkspaceContentRegistration.Create(gameDb, appDb, router);

        // 9. Build MainWindow and show
        var mainWindow = new MainWindow(catalog, gameDb, router, modules, contentRegistry,
            mapContentRegistry: mapContentRegistry, appDatabase: appDb);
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
