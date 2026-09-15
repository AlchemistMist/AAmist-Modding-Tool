// Author: AAmistAI
namespace MistModules.Contracts;

/// <summary>
/// Declares one mode in the mode bar. A mode with both flags true gets
/// an enabled view/edit toggle; one flag locks the toggle to that side.
/// </summary>
public sealed record ModeDefinition(string Name, bool IsViewable, bool IsEditable);
