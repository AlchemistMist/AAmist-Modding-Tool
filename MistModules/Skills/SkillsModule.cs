// Author: AAmistAI
using MistModules.Contracts;
namespace MistModules.Skills;

public sealed class SkillsModule : IModule
{
    public string ModuleId => "skills";
    public string DisplayName => "Skills";
    public DataWindowDescriptor DataWindow { get; } = new("Skills", false, [new("Browse", true, true)], "editors", 3);
    public void Initialize() { }
    public void Shutdown() { }
}
