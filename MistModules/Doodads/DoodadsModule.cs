// Author: AAmistAI
using MistModules.Contracts;
namespace MistModules.Doodads;

public sealed class DoodadsModule : IModule
{
    public string ModuleId => "doodads";
    public string DisplayName => "Doodads";
    public DataWindowDescriptor DataWindow { get; } = new("Doodads", false, [new("Browse", true, true)], "editors", 5);
    public void Initialize() { }
    public void Shutdown() { }
}
