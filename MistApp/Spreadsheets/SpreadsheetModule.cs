// Author: AAmistAI
using MistModules.Contracts;
namespace MistApp.Spreadsheets;
public sealed class SpreadsheetModule : IModule
{
    public string ModuleId => "spreadsheets";
    public string DisplayName => "Spreadsheets";
    public DataWindowDescriptor DataWindow { get; } = new("Spreadsheets", true, [new ModeDefinition("Library", true, true)], "editors", 12);
    public void Initialize() { }
    public void Shutdown() { }
}
