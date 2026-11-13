// Author: AAmistAI
using MistModules.Contracts;
namespace MistModules.Buffs;

public sealed class BuffsModule : IModule
{
    public string ModuleId => "buffs";
    public string DisplayName => "Buffs";
    public DataWindowDescriptor DataWindow { get; } = new("Buffs", false, [new("Browse", true, true)], "editors", 4);
    public void Initialize() { }
    public void Shutdown() { }
}
