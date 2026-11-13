// Author: AAmistAI
using MistModules.Contracts;

namespace MistModules.Maps;

/// <summary>The base-map browser is a map-only module. Other modules opt in independently.</summary>
public sealed class MapsModule : IModule
{
    public string ModuleId => "maps";
    public string DisplayName => "Maps";
    public bool UsesMap => true;
    public MapWindowDescriptor MapWindow { get; } = new("Maps", false,
        [new("Browse", true, false), new("Main world", true, false)], "maps", 0);
    public void Initialize() { }
    public void Shutdown() { }
}
