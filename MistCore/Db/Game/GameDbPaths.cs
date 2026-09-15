// Author: AAmistAI
namespace MistCore.Db.Game;

/// <summary>
/// Immutable set of paths the game db pipeline needs.
/// Constructed once at boot from MistApp.BootPaths and threaded into tools -
/// tools never read BootPaths directly.
/// </summary>
/// <param name="SourceClientDb">
/// Raw client database extracted from pak (game\db\compact.sqlite3, one level
/// up from the exe). The app never edits this file. Dump reads it to produce
/// sql_base.
/// </param>
/// <param name="SqlBaseDir">
/// Directory of per-table .sql files dumped from the client db
/// (MistBin\Mist_game_data\db\sql_base\). This is the editable source of
/// truth for mods.
/// </param>
/// <param name="SqlUpdateDir">
/// Optional directory of patch .sql files applied on top of sql_base during
/// build (MistBin\Mist_game_data\db\sql_update\). May be empty or missing.
/// </param>
/// <param name="MistCompactDb">
/// The app's own game database built from sql_base + sql_update
/// (MistBin\Mist_game_data\db\mist_compact.sqlite3). This is the db the app
/// opens and edits directly.
/// </param>
public sealed record GameDbPaths(
    string SourceClientDb,
    string SqlBaseDir,
    string SqlUpdateDir,
    string MistCompactDb);
