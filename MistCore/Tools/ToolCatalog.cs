// ToolCatalog.cs - Author: AAmistAI
namespace MistCore.Tools;

/// <summary>
/// Registry of all available tools. Instance class, no static state, so it is testable.
/// </summary>
public class ToolCatalog
{
    private readonly List<ITool> _tools = new();

    /// <summary>
    /// Register a tool. Throws if a tool with the same MenuPath is already registered.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="tool"/> has a
    /// MenuPath that duplicates an already-registered tool.</exception>
    public void Register(ITool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        if (_tools.Any(t => string.Equals(t.MenuPath, tool.MenuPath, StringComparison.Ordinal)))
            throw new ArgumentException($"A tool with MenuPath \"{tool.MenuPath}\" is already registered.");

        _tools.Add(tool);
    }

    /// <summary>All registered tools in registration order.</summary>
    public IReadOnlyList<ITool> All => _tools.AsReadOnly();
}
