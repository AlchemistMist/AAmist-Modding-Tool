// Author: AAmistAI

using MistCore.Localisation;
namespace MistModules.Crafts.Services;

public sealed record EquipmentCraftRow(long CraftId, long ProductRowId, long ItemId, string Name, string Slot, int Level, double SlotCost, int Grade, long OutputAmount, long? ArmorType, string? IconFilename, bool IsEquipment = true)
{
    public string SearchSummary => UiText.Format("Crafts.EquipmentRecipeSummary", CraftDisplayText.EquipmentSlot(Slot), Level, Grade, ItemId, CraftId);
}
public sealed record EquipmentSlotFilter(long? Id, string Name);
public enum CraftPriceBasis { Floor, Midpoint, Ceiling }

public static class EquipmentCraftBudget
{
    public static double Calculate(int level, double slotCost, int grade)
    {
        if (level < 0 || slotCost <= 0 || !double.IsFinite(slotCost) || grade is < 0 or > 12) throw new ArgumentOutOfRangeException(nameof(level), UiText.Get("Crafts.EquipmentBudgetRequiresLevelSlotAndGrade"));
        // alchemist notes that this doesn't cover complex budgets, like discounts or equipment that uses a different budget formula
        var basic = ((10 * Math.Pow(2.11, (level + 25) / 5.0) * 5 * (slotCost / 10)) + 1) * 2;
        return basic * Math.Pow(2.11, grade);
    }
    public static long Scale(long amount, double sourceBudget, double targetBudget)
    {
        if (amount <= 0 || sourceBudget <= 0 || targetBudget <= 0 || !double.IsFinite(sourceBudget) || !double.IsFinite(targetBudget)) throw new ArgumentOutOfRangeException(nameof(amount));
        return checked((long)Math.Ceiling(amount * targetBudget / sourceBudget));
    }
    public static decimal Select(MistModules.Contracts.AhBotPrice price, CraftPriceBasis basis) => basis switch
    { CraftPriceBasis.Floor => price.FloorGold, CraftPriceBasis.Ceiling => price.CeilingGold, _ => (price.FloorGold + price.CeilingGold) / 2 };
}
