// Author: AAmistAI
using MistModules.Contracts;

namespace MistModules.Simulator;

public sealed class SimulatorModule : IModule
{
    public string ModuleId => "simulator";
    public string DisplayName => "Simulator";
    public DataWindowDescriptor DataWindow { get; } = new("Simulator", false, [new("Skills", true, true), new("Attribute Weights", true, true)], "tools", 0);
    public void Initialize() { }
    public void Shutdown() { }
}
