// Author: AAmistAI
namespace MistModules.Contracts;

public sealed record LootPackEntry(long ItemId, string Name, string? IconFilename,
    string Amount, string Chance, string Group, string Notes);
public sealed record LootPackContents(string Name, IReadOnlyList<LootPackEntry> Entries);

public interface ILootPackLookup
{
    LootPackContents? FindContents(long packId);
}
