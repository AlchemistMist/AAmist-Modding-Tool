// Author: AAmistAI
namespace MistModules.Contracts;

public sealed record ItemLookupRow(long Id, string Name, long ImplId, long CategoryId, long Level,
    long? IconId, string? IconFilename, long LootQuestId);

public sealed record EquipmentItemLookup(long Level, int FixedGrade, string? Slot, double EnchantCost,
    long? ArmourType, bool IsEquipment);

public interface IItemLookup
{
    /// <summary>Returns existing items for distinct IDs, in request order.</summary>
    IReadOnlyList<ItemLookupRow> FindItems(IEnumerable<long> itemIds);
    EquipmentItemLookup? FindEquipmentItem(long itemId);
    string? FindArmourSlot(long itemId);
}
