// Author: AAmistAI

using MistModules.Contracts;

namespace MistCore;

/// <summary>
/// Holds <see cref="IModule"/> instances by ModuleId. Owns the lifecycle
/// fan-out for Initialize and Shutdown, collecting per-module failures so
/// one bad module does not prevent the others from running.
/// </summary>
public sealed class ModuleRegistry
{
    private readonly Dictionary<string, IModule> _modules = new(StringComparer.Ordinal);

    /// <summary>
    /// Register a module. Throws if a module with the same
    /// <see cref="IModule.ModuleId"/> is already registered.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="module"/> is null.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A module with the same ModuleId is already registered.
    /// </exception>
    public void Register(IModule module)
    {
        ArgumentNullException.ThrowIfNull(module);

        if (string.IsNullOrWhiteSpace(module.ModuleId))
            throw new ArgumentException("Module must have a non-empty ModuleId.", nameof(module));

        if (!_modules.TryAdd(module.ModuleId, module))
            throw new InvalidOperationException(
                $"A module with id '{module.ModuleId}' is already registered.");
    }

    /// <summary>
    /// Look up a module by its id. Returns null if not found.
    /// </summary>
    public IModule? GetById(string moduleId)
    {
        ArgumentNullException.ThrowIfNull(moduleId);
        return _modules.GetValueOrDefault(moduleId);
    }

    /// <summary>
    /// All registered modules.
    /// </summary>
    public IReadOnlyList<IModule> All => _modules.Values.ToList().AsReadOnly();

    /// <summary>
    /// Call <see cref="IModule.Initialize"/> on every registered module.
    /// Exceptions are caught per-module so all modules get a chance to start.
    /// Returns a list of (ModuleId, Exception) pairs for any that failed.
    /// </summary>
    public IReadOnlyList<(string ModuleId, Exception Error)> InitializeAll()
    {
        var failures = new List<(string, Exception)>();

        foreach (var module in _modules.Values)
        {
            try
            {
                module.Initialize();
            }
            catch (Exception ex)
            {
                failures.Add((module.ModuleId, ex));
            }
        }

        return failures;
    }

    /// <summary>
    /// Call <see cref="IModule.Shutdown"/> on every registered module.
    /// Exceptions are caught per-module so all modules get a chance to stop.
    /// Returns a list of (ModuleId, Exception) pairs for any that failed.
    /// </summary>
    public IReadOnlyList<(string ModuleId, Exception Error)> ShutdownAll()
    {
        var failures = new List<(string, Exception)>();

        foreach (var module in _modules.Values)
        {
            try
            {
                module.Shutdown();
            }
            catch (Exception ex)
            {
                failures.Add((module.ModuleId, ex));
            }
        }

        return failures;
    }
}
