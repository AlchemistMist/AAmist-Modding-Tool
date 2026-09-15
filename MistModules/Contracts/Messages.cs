// Author: AAmistAI
namespace MistModules.Contracts;

/// <summary>
/// Fire-and-forget router message sent after the game db is rebuilt or
/// reopened. The shell subscribes to refresh status (e.g. status bar text).
/// Payload-free by design - the handler checks GameDatabase.IsOpen itself.
/// </summary>
public sealed record GameDbChanged();
