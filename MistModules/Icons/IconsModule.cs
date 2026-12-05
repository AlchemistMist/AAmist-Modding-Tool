// Author: AAmistAI
using MistModules.Contracts;

namespace MistModules.Icons;

public sealed class IconsModule : IModule
{
    public string ModuleId => "icons";
    public string DisplayName => "Icons";
    public DataWindowDescriptor DataWindow { get; } = new("Icons", false, [new("Browse", true, false)], "editors", 10);
    public void Initialize() { }
    public void Shutdown() { }
}
