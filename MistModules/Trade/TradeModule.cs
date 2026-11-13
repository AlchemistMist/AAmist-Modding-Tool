// Author: AAmistAI
using MistModules.Contracts;
namespace MistModules.Trade;

public sealed class TradeModule : IModule
{
    public string ModuleId => "trade";
    public string DisplayName => "Trade";
    public DataWindowDescriptor DataWindow { get; } = new("Trade", false,
        [new("Pack browser", true, false), new("Turn-in browser", true, false),
         new("Cargo", true, false), new("Pack prices", true, false)], "editors", 8);
    public void Initialize() { }
    public void Shutdown() { }
}
