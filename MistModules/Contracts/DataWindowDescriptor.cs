// Author: AAmistAI
namespace MistModules.Contracts;

/// <summary>
/// Self-describing metadata a module provides to register its data window.
/// Modules with a non-null descriptor on <see cref="IModule.DataWindow"/>
/// get a button in the module bar, grouped and sorted by these fields.
/// </summary>
public sealed record DataWindowDescriptor(
    string DisplayName,
    bool SingleInstance,
    IReadOnlyList<ModeDefinition> Modes,
    string Group,
    int SortOrder);
