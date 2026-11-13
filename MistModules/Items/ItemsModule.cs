// Author: AAmistAI
using MistModules.Contracts;

namespace MistModules.Items;

public sealed class ItemsModule : IModule
{
    public string ModuleId => "items";
    public string DisplayName => "Items";
    public DataWindowDescriptor DataWindow { get; } = new(
        "Items", false, [new ModeDefinition("Browse", true, true), new ModeDefinition("Asset lookup", true, true), new ModeDefinition("AH bot", true, true)], "editors", 0);
    public void Initialize() { }
    public void Shutdown() { }
}
