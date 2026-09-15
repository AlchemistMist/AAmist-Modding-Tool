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
    public static string LogsDir { get; } = Path.Combine(ExeDir, "logs");
}
