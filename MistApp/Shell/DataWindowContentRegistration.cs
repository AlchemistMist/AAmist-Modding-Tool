// Author: AAmistAI
using System.Windows;

namespace MistApp.Shell;

/// <summary>
/// Content factory for one mode within a data window module.
/// ViewFactory produces the read-only view content.
/// EditFactory produces the editable content (null = mode is view-only).
/// </summary>
public sealed class DataWindowModeFactory
{
    public required Func<FrameworkElement> ViewFactory { get; init; }
    public Func<FrameworkElement>? EditFactory { get; init; }
}

/// <summary>
/// Binds mode names to view/edit content factories for a single module.
/// Created at startup. MistCore stays WPF-free.
/// </summary>
public sealed class DataWindowContentRegistration
{
    private readonly Dictionary<string, DataWindowModeFactory> _modes;

    public DataWindowContentRegistration(
        Dictionary<string, DataWindowModeFactory> modes)
    {
        ArgumentNullException.ThrowIfNull(modes);
        _modes = new Dictionary<string, DataWindowModeFactory>(
            modes, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Mode factories keyed by mode name (case-insensitive).</summary>
    public IReadOnlyDictionary<string, DataWindowModeFactory> Modes => _modes;

    /// <summary>Looks up a mode factory by name. Returns null if not found.</summary>
    public DataWindowModeFactory? GetMode(string modeName)
    {
        return _modes.GetValueOrDefault(modeName);
    }
}

/// <summary>
/// Registry mapping moduleId to its <see cref="DataWindowContentRegistration"/>.
/// Each module adds one Register call at startup.
/// </summary>
public sealed class DataWindowContentRegistry
{
    private readonly Dictionary<string, DataWindowContentRegistration> _registrations
        = new(StringComparer.Ordinal);

    /// <summary>Registers content factories for a module. Overwrites any existing entry.</summary>
    public void Register(string moduleId, DataWindowContentRegistration registration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(registration);
        _registrations[moduleId] = registration;
    }

    /// <summary>Looks up a registration by module id. Returns null if not registered.</summary>
    public DataWindowContentRegistration? Get(string moduleId)
    {
        return _registrations.GetValueOrDefault(moduleId);
    }

    /// <summary>Whether a registration exists for this module id.</summary>
    public bool HasRegistration(string moduleId)
    {
        return _registrations.ContainsKey(moduleId);
    }

    /// <summary>Number of registered modules.</summary>
    public int Count => _registrations.Count;
}
