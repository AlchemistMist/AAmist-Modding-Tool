// Author: AAmistAI
using MistModules.Contracts;
namespace MistModules.Quests;

public sealed class QuestsModule : IModule
{
    public string ModuleId => "quests";
    public string DisplayName => "Quests";
    public DataWindowDescriptor DataWindow { get; } = new("Quests", false, [new("Browse", true, true), new("Quest Info", true, true), new("Editor", true, true)], "editors", 8);
    public bool UsesMap => true;
    public MapWindowDescriptor MapWindow { get; } = new("Quests", false, [new("Editor", true, true)], "editors", 8);
    public void Initialize() { }
    public void Shutdown() { }
}
