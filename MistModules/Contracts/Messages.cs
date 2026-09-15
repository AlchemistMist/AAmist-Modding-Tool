// Author: AAmistAI
namespace MistModules.Contracts;

/// <summary>
/// Fire-and-forget router message sent after the game db is rebuilt or
/// reopened. The shell subscribes to refresh status (e.g. status bar text).
/// Payload-free by design - the handler checks GameDatabase.IsOpen itself.
/// </summary>
public sealed record GameDbChanged();

/// <summary>
/// Fire-and-forget router message requesting that the shell open (or
/// focus) the data window for the given module. MainWindow registers
/// the handler during boot.
/// </summary>
public sealed record OpenDataWindowRequest(string ModuleId);
