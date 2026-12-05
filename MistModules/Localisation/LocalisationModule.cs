// Author: AAmistAI
using MistModules.Contracts;

namespace MistModules.Localisation;

public sealed class LocalisationModule(string displayName) : IModule
{
    public const string Id = "localisation";
    public const string EditMode = "Edit translations";
    public string ModuleId => Id;
    public string DisplayName { get; } = displayName;
    public DataWindowDescriptor DataWindow { get; } = new(displayName, true, [new(EditMode, false, true)], "editors", 15);
    public void Initialize() { }
    public void Shutdown() { }
}
