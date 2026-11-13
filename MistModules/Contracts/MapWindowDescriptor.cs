// Author: AAmistAI
namespace MistModules.Contracts;

/// <summary>Metadata for a module's independent map workspace.</summary>
public sealed record MapWindowDescriptor(
    string DisplayName,
    bool SingleInstance,
    IReadOnlyList<ModeDefinition> Modes,
    string Group,
    int SortOrder);
