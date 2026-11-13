// Author: AAmistAI

using System.IO;

namespace MistApp;

/// <summary>
/// Single source for every runtime path the app uses.
/// All paths resolve relative to <see cref="ExeDir"/> so a rename
/// is a one-line edit here and nowhere else.
/// </summary>
public static class BootPaths
{
    /// <summary>
    /// Directory containing the running executable.
    /// </summary>
    public static string ExeDir { get; } = AppContext.BaseDirectory;

    /// <summary>
    /// Window state and UI preferences. Next to exe.
    /// </summary>
    public static string SettingsJson { get; } = Path.Combine(ExeDir, "settings.json");

    /// <summary>
    /// App state database (app_meta, edit_log, pinboard).
    /// Always created on first boot. Lives in data\ next to the exe,
    /// deliberately outside Mist_game_data (app state vs game data).
    /// </summary>
    public static string AppDatabase { get; } = Path.Combine(ExeDir, "data", "app.sqlite3");

    /// <summary>
    /// The app's own copy of the game database, built from sql_base.
    /// This is the db the app opens and edits. May not exist on disk
    /// until the user runs the build pipeline (PRD-002).
    /// The untouchable raw client db is game\db\compact.sqlite3 one
    /// level up from the exe.
    /// </summary>
    public static string GameDatabase { get; } =
        Path.Combine(ExeDir, "Mist_game_data", "db", "mist_compact.sqlite3");

    /// <summary>
    /// Log directory. Tools write timestamped log files here per team convention.
    /// </summary>
    public static string AhBotData { get; } = Path.Combine(ExeDir, "Mist_game_data", "ahbot");

    public static string LogsDir { get; } = Path.Combine(ExeDir, "logs");
    public static string GameAssetsDir { get; } = Path.GetFullPath(Path.Combine(ExeDir, "..", "game"));
    public static string MainWorldSourceRoot { get; } =
        MistModules.Maps.Services.MainWorldLayerGenerator.ReadSavedSource(
            Path.Combine(ExeDir, "Mist_game_data", "world_map_layers", "main_world"))
        ?? (Directory.Exists(@"E:\_Mist_Editor\game\worlds\main_world") ? @"E:\_Mist_Editor\game" : GameAssetsDir);

    /// <summary>
    /// Raw client database shipped with the game. Lives one level above the
    /// exe directory in game\db\. This file is never written to by the app -
    /// the pipeline dumps it into sql_base and the app works from its own
    /// built copy (<see cref="GameDatabase"/>).
    /// </summary>
    public static string SourceClientDb { get; } =
        Path.GetFullPath(Path.Combine(ExeDir, "..", "game", "db", "compact.sqlite3"));

    /// <summary>
    /// Directory holding per-table .sql files dumped from the client db.
    /// The build pipeline reads these to produce <see cref="GameDatabase"/>.
    /// </summary>
    public static string SqlBaseDir { get; } =
        Path.Combine(ExeDir, "Mist_game_data", "db", "sql_base");

    /// <summary>
    /// Directory holding incremental .sql patch files applied after sql_base
    /// during the build step. May be empty or absent - the pipeline treats
    /// missing patches as a no-op.
    /// </summary>
    public static string SqlUpdateDir { get; } =
        Path.Combine(ExeDir, "Mist_game_data", "db", "sql_update");
}
