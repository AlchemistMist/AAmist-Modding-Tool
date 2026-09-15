// Author: AAmistAI
using MistCore.DataWindow;

namespace MistTests.DataWindow;

public class InstanceTrackerTests
{
    private readonly InstanceTracker _tracker = new();

    // -----------------------------------------------------------------
    // Open - single instance
    // -----------------------------------------------------------------

    [Fact]
    public void Open_SingleInstance_FirstOpen_CreatesNew()
    {
        var (result, info) = _tracker.Open("items", "Items", singleInstance: true);

        Assert.Equal(InstanceTracker.OpenResult.CreateNew, result);
        Assert.Equal("items", info.ModuleId);
        Assert.Equal("Items", info.Title);
        Assert.Equal("dw_items", info.InstanceId);
    }

    [Fact]
    public void Open_SingleInstance_SecondOpen_FocusesExisting()
    {
        var (_, first) = _tracker.Open("items", "Items", singleInstance: true);
        var (result, second) = _tracker.Open("items", "Items", singleInstance: true);

        Assert.Equal(InstanceTracker.OpenResult.FocusExisting, result);
        Assert.Same(first, second);
    }

    [Fact]
    public void Open_SingleInstance_Title_IsDisplayName()
    {
        var (_, info) = _tracker.Open("items", "Items", singleInstance: true);
        Assert.Equal("Items", info.Title);
    }

    // -----------------------------------------------------------------
    // Open - multi instance
    // -----------------------------------------------------------------

    [Fact]
    public void Open_MultiInstance_AlwaysCreatesNew()
    {
        var (r1, i1) = _tracker.Open("uitest", "UI-Test", singleInstance: false);
        var (r2, i2) = _tracker.Open("uitest", "UI-Test", singleInstance: false);

        Assert.Equal(InstanceTracker.OpenResult.CreateNew, r1);
        Assert.Equal(InstanceTracker.OpenResult.CreateNew, r2);
        Assert.NotEqual(i1.InstanceId, i2.InstanceId);
    }

    [Fact]
    public void Open_MultiInstance_NumberedTitles()
    {
        var (_, i1) = _tracker.Open("uitest", "UI-Test", singleInstance: false);
        var (_, i2) = _tracker.Open("uitest", "UI-Test", singleInstance: false);
        var (_, i3) = _tracker.Open("uitest", "UI-Test", singleInstance: false);

        Assert.Equal("UI-Test-1", i1.Title);
        Assert.Equal("UI-Test-2", i2.Title);
        Assert.Equal("UI-Test-3", i3.Title);
    }

    [Fact]
    public void Open_MultiInstance_InstanceIds_Unique()
    {
        var (_, i1) = _tracker.Open("uitest", "UI-Test", singleInstance: false);
        var (_, i2) = _tracker.Open("uitest", "UI-Test", singleInstance: false);

        Assert.Equal("dw_uitest_1", i1.InstanceId);
        Assert.Equal("dw_uitest_2", i2.InstanceId);
    }

    [Fact]
    public void Open_MultiInstance_CounterNeverReuses_AfterClose()
    {
        var (_, i1) = _tracker.Open("uitest", "UI-Test", singleInstance: false);
        _tracker.Close(i1.InstanceId);

        var (_, i2) = _tracker.Open("uitest", "UI-Test", singleInstance: false);

        // Counter should be 2, not reuse 1
        Assert.Equal("UI-Test-2", i2.Title);
        Assert.Equal(2, i2.InstanceNumber);
    }

    // -----------------------------------------------------------------
    // Close
    // -----------------------------------------------------------------

    [Fact]
    public void Close_ExistingInstance_ReturnsTrue()
    {
        var (_, info) = _tracker.Open("items", "Items", singleInstance: true);
        Assert.True(_tracker.Close(info.InstanceId));
    }

    [Fact]
    public void Close_NonExistentId_ReturnsFalse()
    {
        Assert.False(_tracker.Close("nonexistent"));
    }

    [Fact]
    public void Close_SingleInstance_AllowsReopen()
    {
        var (_, first) = _tracker.Open("items", "Items", singleInstance: true);
        _tracker.Close(first.InstanceId);

        var (result, second) = _tracker.Open("items", "Items", singleInstance: true);

        Assert.Equal(InstanceTracker.OpenResult.CreateNew, result);
    }

    // -----------------------------------------------------------------
    // CloseAll
    // -----------------------------------------------------------------

    [Fact]
    public void CloseAll_ClearsAllInstances()
    {
        _tracker.Open("items", "Items", singleInstance: true);
        _tracker.Open("uitest", "UI-Test", singleInstance: false);
        _tracker.Open("uitest", "UI-Test", singleInstance: false);

        _tracker.CloseAll();

        Assert.Equal(0, _tracker.Count);
        Assert.Empty(_tracker.OpenInstances);
    }

    // -----------------------------------------------------------------
    // Queries
    // -----------------------------------------------------------------

    [Fact]
    public void OpenInstances_ReturnsAll()
    {
        _tracker.Open("items", "Items", singleInstance: true);
        _tracker.Open("uitest", "UI-Test", singleInstance: false);

        Assert.Equal(2, _tracker.OpenInstances.Count);
    }

    [Fact]
    public void GetInstancesForModule_FiltersCorrectly()
    {
        _tracker.Open("items", "Items", singleInstance: true);
        _tracker.Open("uitest", "UI-Test", singleInstance: false);
        _tracker.Open("uitest", "UI-Test", singleInstance: false);

        var itemInstances = _tracker.GetInstancesForModule("items");
        var uitestInstances = _tracker.GetInstancesForModule("uitest");

        Assert.Single(itemInstances);
        Assert.Equal(2, uitestInstances.Count);
    }

    [Fact]
    public void FindByInstanceId_Found()
    {
        var (_, info) = _tracker.Open("items", "Items", singleInstance: true);
        var found = _tracker.FindByInstanceId(info.InstanceId);

        Assert.NotNull(found);
        Assert.Same(info, found);
    }

    [Fact]
    public void FindByInstanceId_NotFound_ReturnsNull()
    {
        Assert.Null(_tracker.FindByInstanceId("nonexistent"));
    }

    [Fact]
    public void Count_TracksCorrectly()
    {
        Assert.Equal(0, _tracker.Count);

        _tracker.Open("items", "Items", singleInstance: true);
        Assert.Equal(1, _tracker.Count);

        _tracker.Open("uitest", "UI-Test", singleInstance: false);
        Assert.Equal(2, _tracker.Count);
    }

    // -----------------------------------------------------------------
    // Guard clauses
    // -----------------------------------------------------------------

    [Fact]
    public void Open_NullModuleId_Throws()
    {
        Assert.Throws<ArgumentNullException>(
            () => _tracker.Open(null!, "Display", singleInstance: true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Open_EmptyModuleId_Throws(string moduleId)
    {
        Assert.Throws<ArgumentException>(
            () => _tracker.Open(moduleId, "Display", singleInstance: true));
    }

    [Fact]
    public void Open_NullDisplayName_Throws()
    {
        Assert.Throws<ArgumentNullException>(
            () => _tracker.Open("mod", null!, singleInstance: true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Open_EmptyDisplayName_Throws(string displayName)
    {
        Assert.Throws<ArgumentException>(
            () => _tracker.Open("mod", displayName, singleInstance: true));
    }

    [Fact]
    public void Close_NullInstanceId_Throws()
    {
        Assert.Throws<ArgumentNullException>(
            () => _tracker.Close(null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Close_EmptyInstanceId_Throws(string instanceId)
    {
        Assert.Throws<ArgumentException>(
            () => _tracker.Close(instanceId));
    }

    // -----------------------------------------------------------------
    // Mixed single + multi
    // -----------------------------------------------------------------

    [Fact]
    public void MixedModules_IndependentTracking()
    {
        // Single-instance module
        var (r1, items1) = _tracker.Open("items", "Items", singleInstance: true);
        Assert.Equal(InstanceTracker.OpenResult.CreateNew, r1);

        // Multi-instance module
        var (r2, test1) = _tracker.Open("uitest", "UI-Test", singleInstance: false);
        var (r3, test2) = _tracker.Open("uitest", "UI-Test", singleInstance: false);
        Assert.Equal(InstanceTracker.OpenResult.CreateNew, r2);
        Assert.Equal(InstanceTracker.OpenResult.CreateNew, r3);

        // Single-instance module re-open focuses existing
        var (r4, items2) = _tracker.Open("items", "Items", singleInstance: true);
        Assert.Equal(InstanceTracker.OpenResult.FocusExisting, r4);
        Assert.Same(items1, items2);

        Assert.Equal(3, _tracker.Count);
    }
}
