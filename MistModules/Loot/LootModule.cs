// Author: AAmistAI
using MistModules.Contracts;

namespace MistModules.Loot;

public sealed class LootModule : IModule
{
    public string ModuleId => "loot";
    public string DisplayName => "Loot";
    public DataWindowDescriptor DataWindow { get; } = new(
        "Loot", false, [new("Loot packs", true, true), new("Select items", true, true), new("Loot Sheets", true, true)], "editors", 2);
    public void Initialize() { }
    public void Shutdown() { }
}
