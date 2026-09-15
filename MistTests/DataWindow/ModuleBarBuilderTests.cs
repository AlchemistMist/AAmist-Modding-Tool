// Author: AAmistAI
using MistCore.DataWindow;
using MistModules.Contracts;

namespace MistTests.DataWindow;

public class ModuleBarBuilderTests
{
    // -----------------------------------------------------------------
    // Empty input
    // -----------------------------------------------------------------

    [Fact]
    public void Build_EmptyList_ReturnsEmpty()
    {
        var result = ModuleBarBuilder.Build(
            Array.Empty<(string, DataWindowDescriptor)>());

        Assert.Empty(result);
    }

    // -----------------------------------------------------------------
    // Single group - no separators
    // -----------------------------------------------------------------

    [Fact]
    public void Build_SingleGroup_NoSeparators()
    {
        var descriptors = new[]
        {
            ("items", Desc("Items", "editors", 10)),
            ("npcs", Desc("NPCs", "editors", 20)),
        };

        var result = ModuleBarBuilder.Build(descriptors);

        Assert.Equal(2, result.Count);
        Assert.All(result, entry => Assert.NotNull(entry));
        Assert.Equal("Items", result[0]!.DisplayName);
        Assert.Equal("NPCs", result[1]!.DisplayName);
    }

    // -----------------------------------------------------------------
    // Multiple groups - separators inserted
    // -----------------------------------------------------------------

    [Fact]
    public void Build_TwoGroups_SeparatorBetween()
    {
        var descriptors = new[]
        {
            ("items", Desc("Items", "editors", 10)),
            ("uitest", Desc("UI-Test", "debug", 10)),
        };

        var result = ModuleBarBuilder.Build(descriptors);

        // Items, null separator, UI-Test
        Assert.Equal(3, result.Count);
        Assert.NotNull(result[0]);
        Assert.Null(result[1]); // separator
        Assert.NotNull(result[2]);
        Assert.Equal("Items", result[0]!.DisplayName);
        Assert.Equal("UI-Test", result[2]!.DisplayName);
    }

    [Fact]
    public void Build_ThreeGroups_TwoSeparators()
    {
        var descriptors = new[]
        {
            ("items", Desc("Items", "editors", 10)),
            ("csvtool", Desc("CSV Tool", "tools", 10)),
            ("uitest", Desc("UI-Test", "debug", 10)),
        };

        var result = ModuleBarBuilder.Build(descriptors);

        // Items | CSV Tool | UI-Test = 3 entries + 2 separators = 5
        Assert.Equal(5, result.Count);
        Assert.NotNull(result[0]); // Items
        Assert.Null(result[1]);    // separator
        Assert.NotNull(result[2]); // CSV Tool
        Assert.Null(result[3]);    // separator
        Assert.NotNull(result[4]); // UI-Test
    }

    // -----------------------------------------------------------------
    // Group ordering: editors < tools < debug
    // -----------------------------------------------------------------

    [Fact]
    public void Build_GroupsOrdered_EditorsThenToolsThenDebug()
    {
        // Input in reverse order
        var descriptors = new[]
        {
            ("uitest", Desc("UI-Test", "debug", 10)),
            ("csvtool", Desc("CSV Tool", "tools", 10)),
            ("items", Desc("Items", "editors", 10)),
        };

        var result = ModuleBarBuilder.Build(descriptors);

        var entries = result.Where(e => e != null).ToList();
        Assert.Equal("editors", entries[0]!.Group);
        Assert.Equal("tools", entries[1]!.Group);
        Assert.Equal("debug", entries[2]!.Group);
    }

    // -----------------------------------------------------------------
    // SortOrder within group
    // -----------------------------------------------------------------

    [Fact]
    public void Build_WithinGroup_SortedBySortOrder()
    {
        var descriptors = new[]
        {
            ("npcs", Desc("NPCs", "editors", 20)),
            ("items", Desc("Items", "editors", 10)),
            ("browser", Desc("Table Browser", "editors", 30)),
        };

        var result = ModuleBarBuilder.Build(descriptors);

        var entries = result.Where(e => e != null).ToList();
        Assert.Equal("Items", entries[0]!.DisplayName);
        Assert.Equal("NPCs", entries[1]!.DisplayName);
        Assert.Equal("Table Browser", entries[2]!.DisplayName);
    }

    // -----------------------------------------------------------------
    // Same SortOrder - tiebreak by DisplayName
    // -----------------------------------------------------------------

    [Fact]
    public void Build_SameSortOrder_TiebreakByDisplayName()
    {
        var descriptors = new[]
        {
            ("zmod", Desc("Zebra", "editors", 10)),
            ("amod", Desc("Alpha", "editors", 10)),
        };

        var result = ModuleBarBuilder.Build(descriptors);

        var entries = result.Where(e => e != null).ToList();
        Assert.Equal("Alpha", entries[0]!.DisplayName);
        Assert.Equal("Zebra", entries[1]!.DisplayName);
    }

    // -----------------------------------------------------------------
    // SingleInstance flag preserved
    // -----------------------------------------------------------------

    [Fact]
    public void Build_PreservesSingleInstanceFlag()
    {
        var descriptors = new[]
        {
            ("items", Desc("Items", "editors", 10, singleInstance: true)),
            ("uitest", Desc("UI-Test", "debug", 10, singleInstance: false)),
        };

        var result = ModuleBarBuilder.Build(descriptors);

        var entries = result.Where(e => e != null).ToList();
        Assert.True(entries[0]!.SingleInstance);
        Assert.False(entries[1]!.SingleInstance);
    }

    // -----------------------------------------------------------------
    // ModuleId preserved
    // -----------------------------------------------------------------

    [Fact]
    public void Build_PreservesModuleId()
    {
        var descriptors = new[]
        {
            ("items", Desc("Items", "editors", 10)),
        };

        var result = ModuleBarBuilder.Build(descriptors);

        Assert.Equal("items", result[0]!.ModuleId);
    }

    // -----------------------------------------------------------------
    // Unknown group sorts after known groups
    // -----------------------------------------------------------------

    [Fact]
    public void Build_UnknownGroup_SortsAfterKnown()
    {
        var descriptors = new[]
        {
            ("custom", Desc("Custom", "experimental", 10)),
            ("items", Desc("Items", "editors", 10)),
        };

        var result = ModuleBarBuilder.Build(descriptors);

        var entries = result.Where(e => e != null).ToList();
        Assert.Equal("editors", entries[0]!.Group);
        Assert.Equal("experimental", entries[1]!.Group);
    }

    // -----------------------------------------------------------------
    // Null input throws
    // -----------------------------------------------------------------

    [Fact]
    public void Build_NullInput_Throws()
    {
        Assert.Throws<ArgumentNullException>(
            () => ModuleBarBuilder.Build(
                (IEnumerable<(string, DataWindowDescriptor)>)null!));
    }

    // -----------------------------------------------------------------
    // Helper
    // -----------------------------------------------------------------

    private static DataWindowDescriptor Desc(
        string displayName, string group, int sortOrder,
        bool singleInstance = true)
    {
        return new DataWindowDescriptor(
            displayName,
            singleInstance,
            new[] { new ModeDefinition("Default", true, false) },
            group,
            sortOrder);
    }
}
