// ITool.cs - Author: AAmistAI
namespace MistCore.Tools;

/// <summary>
/// Contract for a tool in the Mist Modding Tool catalog.
/// Every action is a button - there is no special Run method.
/// Implementations must not reference WPF types.
/// </summary>
public interface ITool
{
    /// <summary>
    /// Slash-delimited path used to place this tool in the menu tree,
    /// e.g. "Sample/Hello".
    /// </summary>
    string MenuPath { get; }

    /// <summary>
    /// Ordered list of UI elements the shell renders for this tool.
    /// </summary>
    IReadOnlyList<ToolElement> Elements { get; }

    /// <summary>
    /// Called when any button element is clicked.
    /// </summary>
    /// <param name="buttonId">The Id of the clicked <see cref="ButtonElement"/>.</param>
    /// <param name="values">Current input values keyed by the input element's Id.</param>
    /// <param name="log">Progress reporter for streaming status lines to the shell.</param>
    /// <returns>Result indicating success or failure with a message.</returns>
    Task<ToolResult> OnButtonAsync(
        string buttonId,
        IReadOnlyDictionary<string, string> values,
        IProgress<string> log);

    /// <summary>
    /// Called by the shell before dispatching <see cref="OnButtonAsync"/>.
    /// Return null to proceed, or a question string the shell shows as a
    /// Yes/No dialog before dispatch. Answering No cancels the action.
    /// This keeps confirmation logic in the tool (WPF-free) while letting
    /// the shell own the UI.
    /// </summary>
    /// <param name="buttonId">The Id of the button about to fire.</param>
    /// <param name="values">Current input values keyed by the input element's Id.</param>
    /// <returns>Null to proceed, or a confirmation question string.</returns>
    string? ConfirmBeforeRun(string buttonId, IReadOnlyDictionary<string, string> values) => null;
}
