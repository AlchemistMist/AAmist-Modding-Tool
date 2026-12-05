// Author: AAmistAI
namespace MistModules.Contracts;

public sealed record IconRecord(long Id, string Filename);

public interface IIconLookup
{
    IconRecord? FindIcon(long iconId);
}
