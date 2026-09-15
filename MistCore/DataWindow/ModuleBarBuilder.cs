// Author: AAmistAI
using MistModules.Contracts;

namespace MistCore.DataWindow;

/// <summary>
/// Builds a grouped, sorted list of module bar entries from modules that
/// have a non-null <see cref="DataWindowDescriptor"/>. Inserts null entries
/// as separator markers between groups. Pure logic, no WPF dependency.
/// </summary>
public static class ModuleBarBuilder
{
    /// <summary>
    /// Canonical group ordering. Groups not listed here sort after
    /// known groups in alphabetical order.
    /// </summary>
    private static readonly Dictionary<string, int> GroupOrder = new(StringComparer.Ordinal)
    {
        ["editors"] = 0,
        ["tools"] = 1,
        ["debug"] = 2,
    };

    /// <summary>
    /// Builds a flat list of entries with null separators between groups.
    /// Empty input produces an empty list.
    /// </summary>
    public static IReadOnlyList<ModuleBarEntry?> Build(IEnumerable<IModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        var withDescriptor = modules
            .Where(m => m.DataWindow != null)
            .Select(m => new ModuleBarEntry(
                m.ModuleId,
                m.DataWindow!.DisplayName,
                m.DataWindow.Group,
                m.DataWindow.SortOrder,
                m.DataWindow.SingleInstance))
            .OrderBy(e => GetGroupOrder(e.Group))
            .ThenBy(e => e.SortOrder)
            .ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return InsertSeparators(withDescriptor);
    }

    /// <summary>
    /// Same as <see cref="Build(IEnumerable{IModule})"/> but takes
    /// raw (moduleId, descriptor) pairs for testability without IModule.
    /// </summary>
    public static IReadOnlyList<ModuleBarEntry?> Build(
        IEnumerable<(string ModuleId, DataWindowDescriptor Descriptor)> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);

        var entries = descriptors
            .Select(d => new ModuleBarEntry(
                d.ModuleId,
                d.Descriptor.DisplayName,
                d.Descriptor.Group,
                d.Descriptor.SortOrder,
                d.Descriptor.SingleInstance))
            .OrderBy(e => GetGroupOrder(e.Group))
            .ThenBy(e => e.SortOrder)
            .ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return InsertSeparators(entries);
    }

    /// <summary>
    /// Returns a stable sort key for group ordering. Known groups get
    /// their fixed position (0/1/2). Unknown groups all get 100, so
    /// they cluster after known groups; tiebreak within unknowns is
    /// by group name alphabetically (handled by the ThenBy in Build).
    /// </summary>
    private static int GetGroupOrder(string group)
    {
        return GroupOrder.TryGetValue(group, out var order) ? order : 100;
    }

    /// <summary>
    /// Takes a sorted list of entries and inserts null markers between
    /// consecutive groups.
    /// </summary>
    private static IReadOnlyList<ModuleBarEntry?> InsertSeparators(List<ModuleBarEntry> sorted)
    {
        if (sorted.Count == 0)
            return Array.Empty<ModuleBarEntry?>();

        var result = new List<ModuleBarEntry?>();
        string? lastGroup = null;

        foreach (var entry in sorted)
        {
            if (lastGroup != null
                && !string.Equals(entry.Group, lastGroup, StringComparison.Ordinal))
            {
                result.Add(null); // separator
            }
            result.Add(entry);
            lastGroup = entry.Group;
        }

        return result;
    }
}
