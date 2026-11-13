namespace MistModules.Contracts;

/// <summary>
/// Contract implemented by every module plugged into the Mist Modding Tool.
/// </summary>
public interface IModule
{
    /// <summary>
    /// Unique identifier for this module. Used as the registration key in ModuleRegistry.
    /// </summary>
    string ModuleId { get; }

    /// <summary>
    /// Human-readable name shown in the UI.
    /// </summary>
    string DisplayName { get; }

    /// <summary>
    /// Called once at boot after all databases are open.
    /// Perform module startup work here - register tools, subscribe to router messages, etc.
    /// </summary>
    void Initialize();

    /// <summary>
    /// Called once at app close. Release resources and flush any pending state.
    /// </summary>
    void Shutdown();

    /// <summary>
    /// Data window metadata. Modules with a non-null descriptor get a
    /// button in the module bar. Modules without a data window leave
    /// this null (the default).
    /// </summary>
    DataWindowDescriptor? DataWindow => null;

    /// <summary>Opt in to the shared map window.</summary>
    bool UsesMap => false;

    /// <summary>Map workspace modes and instance policy.</summary>
    MapWindowDescriptor? MapWindow => null;
}
