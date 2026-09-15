// Author: AAmistAI
namespace MistCore.DataWindow;

/// <summary>
/// One entry in the module bar. Built by <see cref="ModuleBarBuilder"/>
/// from registered modules' descriptors. Null entries in the builder
/// output represent group separators.
/// </summary>
public sealed record ModuleBarEntry(
    string ModuleId,
    string DisplayName,
    string Group,
    int SortOrder,
    bool SingleInstance);
