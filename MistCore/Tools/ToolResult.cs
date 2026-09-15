// ToolResult.cs - Author: AAmistAI
namespace MistCore.Tools;

/// <summary>
/// Returned by <see cref="ITool.OnButtonAsync"/> to indicate outcome.
/// </summary>
public sealed record ToolResult(bool Success, string Message)
{
    /// <summary>Create a successful result.</summary>
    public static ToolResult Ok(string message) => new(true, message);

    /// <summary>Create a failure result.</summary>
    public static ToolResult Fail(string message) => new(false, message);
}
