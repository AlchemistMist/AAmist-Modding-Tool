// Author: AAmistAI
namespace MistModules.Contracts;

/// <summary>Module-owned meanings. Keys are explicit table.column pairs, never guessed from an ID suffix.</summary>
public sealed record FieldDefinition(string Description, string? EnumTable = null,
    IReadOnlyDictionary<long, string>? EnumFallback = null, string? ReferenceTable = null);

public sealed record EnumOption(long Id, string Name)
{
    public string Label => $"{Name} (#{Id})";
}
