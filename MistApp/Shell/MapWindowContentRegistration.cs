// Author: AAmistAI
using System.Windows;

namespace MistApp.Shell;

public sealed class MapWindowModeFactory
{
    public required Func<FrameworkElement> ViewFactory { get; init; }
}

/// <summary>Creates independent map content for each instance and mode.</summary>
public sealed class MapWindowContentRegistration
{
    private readonly Dictionary<string, MapWindowModeFactory> _modes;
    public MapWindowContentRegistration(Dictionary<string, MapWindowModeFactory> modes)
    {
        ArgumentNullException.ThrowIfNull(modes);
        _modes = new(modes, StringComparer.OrdinalIgnoreCase);
    }
    public MapWindowModeFactory? GetMode(string name) => _modes.GetValueOrDefault(name);
}

public sealed class MapWindowContentRegistry
{
    private readonly Dictionary<string, MapWindowContentRegistration> _registrations = new(StringComparer.Ordinal);
    public void Register(string moduleId, MapWindowContentRegistration registration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(registration);
        _registrations[moduleId] = registration;
    }
    public MapWindowContentRegistration? Get(string moduleId) => _registrations.GetValueOrDefault(moduleId);
}
