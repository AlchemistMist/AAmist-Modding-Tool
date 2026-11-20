// Author: AAmistAI
using MistModules.Contracts;
namespace MistModules.Npcs;

public sealed class NpcsModule : IModule
{
    public string ModuleId => "npcs";
    public string DisplayName => "NPCs";
    public DataWindowDescriptor DataWindow { get; } = new("NPCs", false, [new("Browse", true, true), new("Summons", true, false), new("NPC Outfit", true, true), new("Weapon Packs", true, true), new("NPC Spawners", true, false), new("NPC Cards", true, false)], "editors", 6);
    public void Initialize() { }
    public void Shutdown() { }
}
