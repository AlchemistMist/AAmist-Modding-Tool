// Author: AAmistAI
namespace MistCore.DataWindow;

/// <summary>
/// Tracks open data window instances, handles single-vs-multi instance
/// logic, and provides monotonically increasing instance numbering.
/// Pure logic, no WPF dependency. Headless-testable.
/// </summary>
public sealed class InstanceTracker
{
    private readonly List<InstanceInfo> _instances = new();
    private readonly Dictionary<string, int> _counters = new(StringComparer.Ordinal);

    /// <summary>
    /// Outcome of an <see cref="InstanceTracker.Open"/> call.
    /// </summary>
    public enum OpenResult
    {
        /// <summary>An existing instance was found - focus it.</summary>
        FocusExisting,

        /// <summary>A new instance was created.</summary>
        CreateNew
    }

    /// <summary>
    /// Opens or focuses a module instance.
    /// Single-instance modules return FocusExisting if already open.
    /// Multi-instance modules always create a new numbered instance.
    /// </summary>
    public (OpenResult Result, InstanceInfo Instance) Open(
        string moduleId, string displayName, bool singleInstance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        if (singleInstance)
        {
            var existing = _instances.Find(i =>
                string.Equals(i.ModuleId, moduleId, StringComparison.Ordinal));
            if (existing != null)
                return (OpenResult.FocusExisting, existing);
        }

        int counter = _counters.GetValueOrDefault(moduleId, 0) + 1;
        _counters[moduleId] = counter;

        var title = singleInstance
            ? displayName
            : $"{displayName}-{counter}";

        var instanceId = singleInstance
            ? $"dw_{moduleId}"
            : $"dw_{moduleId}_{counter}";

        var info = new InstanceInfo(moduleId, title, counter, instanceId);
        _instances.Add(info);
        return (OpenResult.CreateNew, info);
    }

    /// <summary>
    /// Removes a tracked instance by its instance id.
    /// Returns true if an instance was found and removed.
    /// </summary>
    public bool Close(string instanceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        var index = _instances.FindIndex(i =>
            string.Equals(i.InstanceId, instanceId, StringComparison.Ordinal));
        if (index < 0) return false;
        _instances.RemoveAt(index);
        return true;
    }

    /// <summary>Registers a saved instance and advances its module's numbering.</summary>
    public void Restore(InstanceInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (_instances.Any(i => i.InstanceId == info.InstanceId))
            throw new ArgumentException("Duplicate instance id.", nameof(info));
        _instances.Add(info);
        _counters[info.ModuleId] = Math.Max(
            _counters.GetValueOrDefault(info.ModuleId), info.InstanceNumber);
    }

    /// <summary>Removes all tracked instances.</summary>
    public void CloseAll()
    {
        _instances.Clear();
    }

    /// <summary>All currently open instances.</summary>
    public IReadOnlyList<InstanceInfo> OpenInstances => _instances.AsReadOnly();

    /// <summary>Open instances for a specific module.</summary>
    public IReadOnlyList<InstanceInfo> GetInstancesForModule(string moduleId)
    {
        return _instances
            .Where(i => string.Equals(i.ModuleId, moduleId, StringComparison.Ordinal))
            .ToList()
            .AsReadOnly();
    }

    /// <summary>Looks up an instance by its id.</summary>
    public InstanceInfo? FindByInstanceId(string instanceId)
    {
        return _instances.Find(i =>
            string.Equals(i.InstanceId, instanceId, StringComparison.Ordinal));
    }

    /// <summary>Number of currently open instances.</summary>
    public int Count => _instances.Count;
}

/// <summary>
/// Metadata for a single open data window instance.
/// </summary>
public sealed record InstanceInfo(
    string ModuleId,
    string Title,
    int InstanceNumber,
    string InstanceId);
