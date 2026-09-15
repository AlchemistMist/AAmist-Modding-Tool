// Author: AAmistAI

using System.Diagnostics;
using MistModules.Contracts;

namespace MistModules.Sample;

/// <summary>
/// Throwaway proof-of-concept module. Exists only to prove the module
/// wiring end to end (project reference, registry, lifecycle). Delete
/// this project when the first real module ships (PRD decision 7).
/// </summary>
public class SampleModule : IModule
{
    public string ModuleId => "sample";

    public string DisplayName => "Sample Module";

    public DataWindowDescriptor DataWindow { get; } = new(
        DisplayName: "Sample",
        SingleInstance: true,
        Modes: new[] { new ModeDefinition("View", IsViewable: true, IsEditable: false) },
        Group: "editors",
        SortOrder: 99);

    public void Initialize()
    {
        Trace.TraceInformation("SampleModule initialized.");
    }

    public void Shutdown()
    {
        // No-op. Nothing to release.
    }
}
