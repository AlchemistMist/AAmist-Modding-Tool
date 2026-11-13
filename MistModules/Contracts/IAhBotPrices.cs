// Author: AAmistAI
namespace MistModules.Contracts;

public sealed record AhBotPrice(string Csv, long ItemId, int GradeId, decimal FloorGold, decimal CeilingGold);

/// <summary>Items owns persisted AH bot prices. Consumers receive all matches, never an arbitrary duplicate.</summary>
public interface IAhBotPrices
{
    IReadOnlyList<AhBotPrice> GetPrices(long itemId, int gradeId = 0);
}
