// Author: AAmistAI
using MistModules.Contracts;

namespace MistModules.Crafts;

public sealed class CraftsModule : IModule
{
    public string ModuleId => "crafts";
    public string DisplayName => "Crafts";
    public DataWindowDescriptor DataWindow { get; } = new(
        "Crafts", false, [new ModeDefinition("Browse", true, true), new ModeDefinition("Crafting skills", true, true),
            new ModeDefinition("Folio", true, true), new ModeDefinition("Workbenches", true, true), new ModeDefinition("Equipment crafting", true, true)], "editors", 1);
    public void Initialize() { }
    public void Shutdown() { }
}
