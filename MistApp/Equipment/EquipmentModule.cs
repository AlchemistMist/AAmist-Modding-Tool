// Author: AAmistAI
using MistModules.Contracts;
namespace MistApp.Equipment;
public sealed class EquipmentModule : IModule
{
    public string ModuleId => "equipment";
    public string DisplayName => "Equipment Manager";
    public const string ArmourMode = "Armour Asset Manager";
    public const string WeaponMode = "Weapon Asset Manager";
    public DataWindowDescriptor DataWindow { get; } = new("Equipment Manager",true,[new ModeDefinition("Manage",true,true),new ModeDefinition(ArmourMode,true,true),new ModeDefinition(WeaponMode,true,true)],"editors",11);
    public void Initialize() { }
    public void Shutdown() { }
}
