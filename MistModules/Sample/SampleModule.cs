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

    public void Initialize()
    {
        Trace.TraceInformation("SampleModule initialized.");
    }

    public void Shutdown()
    {
        // No-op. Nothing to release.
    }
}
