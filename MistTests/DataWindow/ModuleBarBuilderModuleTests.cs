// Author: AAmistAI
using MistCore.DataWindow;
using MistModules.Contracts;

namespace MistTests.DataWindow;

/// <summary>
/// Tests ModuleBarBuilder.Build(IEnumerable&lt;IModule&gt;) overload
/// with stub modules to verify descriptor filtering.
/// </summary>
public class ModuleBarBuilderModuleTests
{
    [Fact]
    public void Build_FiltersModulesWithNullDescriptor()
    {
        var modules = new IModule[]
        {
            new StubModule("items", descriptor: new DataWindowDescriptor(
                "Items", true, new[] { new ModeDefinition("Search", true, false) },
                "editors", 10)),
            new StubModule("doodads", descriptor: null), // no data window
        };

        var result = ModuleBarBuilder.Build(modules);

        Assert.Single(result, e => e != null);
        Assert.Equal("Items", result[0]!.DisplayName);
    }

    [Fact]
    public void Build_AllNullDescriptors_EmptyResult()
    {
        var modules = new IModule[]
        {
            new StubModule("doodads", descriptor: null),
        };

        var result = ModuleBarBuilder.Build(modules);

        Assert.Empty(result);
    }

    [Fact]
    public void Build_EmptyModuleList_EmptyResult()
    {
        var result = ModuleBarBuilder.Build(Array.Empty<IModule>());

        Assert.Empty(result);
    }

    [Fact]
    public void Build_MixedModules_GroupsAndSorts()
    {
        var modules = new IModule[]
        {
            new StubModule("npcs", descriptor: new DataWindowDescriptor(
                "NPCs", true, new[] { new ModeDefinition("Search", true, false) },
                "editors", 20)),
            new StubModule("doodads", descriptor: null),
            new StubModule("uitest", descriptor: new DataWindowDescriptor(
                "UI-Test", false, new[] { new ModeDefinition("Default", true, true) },
                "debug", 10)),
            new StubModule("items", descriptor: new DataWindowDescriptor(
                "Items", true, new[] { new ModeDefinition("Search", true, true) },
                "editors", 10)),
        };

        var result = ModuleBarBuilder.Build(modules);

        var entries = result.Where(e => e != null).ToList();
        Assert.Equal(3, entries.Count);

        // editors first, sorted by SortOrder
        Assert.Equal("Items", entries[0]!.DisplayName);
        Assert.Equal("NPCs", entries[1]!.DisplayName);
        // debug last
        Assert.Equal("UI-Test", entries[2]!.DisplayName);

        // Check separator exists between groups
        Assert.Contains(null, result);
    }

    // -----------------------------------------------------------------
    // Stub
    // -----------------------------------------------------------------

    private sealed class StubModule : IModule
    {
        public string ModuleId { get; }
        public string DisplayName => ModuleId;
        public DataWindowDescriptor? DataWindow { get; }

        public StubModule(string moduleId, DataWindowDescriptor? descriptor)
        {
            ModuleId = moduleId;
            DataWindow = descriptor;
        }

        public void Initialize() { }
        public void Shutdown() { }
    }
}
