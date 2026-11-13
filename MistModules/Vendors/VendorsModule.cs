// Author: AAmistAI
using MistModules.Contracts;
namespace MistModules.Vendors;

public sealed class VendorsModule : IModule
{
    public string ModuleId => "vendors";
    public string DisplayName => "Vendors";
    public DataWindowDescriptor DataWindow { get; } = new("Vendors", false, [new("Browse", true, true)], "editors", 7);
    public void Initialize() { }
    public void Shutdown() { }
}
