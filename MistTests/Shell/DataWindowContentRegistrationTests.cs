// Author: AAmistAI
using MistApp.Shell;

namespace MistTests.Shell;

public class DataWindowContentRegistrationTests
{
    // -----------------------------------------------------------------
    // Registry - register and lookup
    // -----------------------------------------------------------------

    [Fact]
    public void Register_And_Get_ReturnsRegistration()
    {
        var registry = new DataWindowContentRegistry();
        var reg = MakeRegistration("Default");

        registry.Register("uitest", reg);

        Assert.Same(reg, registry.Get("uitest"));
    }

    [Fact]
    public void Get_NotRegistered_ReturnsNull()
    {
        var registry = new DataWindowContentRegistry();

        Assert.Null(registry.Get("nonexistent"));
    }

    [Fact]
    public void HasRegistration_True_WhenRegistered()
    {
        var registry = new DataWindowContentRegistry();
        registry.Register("uitest", MakeRegistration("Default"));

        Assert.True(registry.HasRegistration("uitest"));
    }

    [Fact]
    public void HasRegistration_False_WhenNotRegistered()
    {
        var registry = new DataWindowContentRegistry();

        Assert.False(registry.HasRegistration("nonexistent"));
    }

    [Fact]
    public void Count_TracksRegistrations()
    {
        var registry = new DataWindowContentRegistry();
        Assert.Equal(0, registry.Count);

        registry.Register("mod1", MakeRegistration("Default"));
        Assert.Equal(1, registry.Count);

        registry.Register("mod2", MakeRegistration("Default"));
        Assert.Equal(2, registry.Count);
    }

    [Fact]
    public void Register_OverwritesExisting()
    {
        var registry = new DataWindowContentRegistry();
        var first = MakeRegistration("Default");
        var second = MakeRegistration("Default");

        registry.Register("uitest", first);
        registry.Register("uitest", second);

        Assert.Same(second, registry.Get("uitest"));
        Assert.Equal(1, registry.Count);
    }

    // -----------------------------------------------------------------
    // Registry - guard clauses
    // -----------------------------------------------------------------

    [Fact]
    public void Register_NullModuleId_Throws()
    {
        var registry = new DataWindowContentRegistry();
        Assert.Throws<ArgumentNullException>(
            () => registry.Register(null!, MakeRegistration("Default")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Register_EmptyModuleId_Throws(string moduleId)
    {
        var registry = new DataWindowContentRegistry();
        Assert.Throws<ArgumentException>(
            () => registry.Register(moduleId, MakeRegistration("Default")));
    }

    [Fact]
    public void Register_NullRegistration_Throws()
    {
        var registry = new DataWindowContentRegistry();
        Assert.Throws<ArgumentNullException>(
            () => registry.Register("mod", null!));
    }

    // -----------------------------------------------------------------
    // Registration - mode lookup
    // -----------------------------------------------------------------

    [Fact]
    public void GetMode_Found_ReturnsFactory()
    {
        var reg = MakeRegistration("Search", "Recipes");

        Assert.NotNull(reg.GetMode("Search"));
        Assert.NotNull(reg.GetMode("Recipes"));
    }

    [Fact]
    public void GetMode_NotFound_ReturnsNull()
    {
        var reg = MakeRegistration("Search");

        Assert.Null(reg.GetMode("Nonexistent"));
    }

    [Fact]
    public void GetMode_CaseInsensitive()
    {
        var reg = MakeRegistration("Search");

        Assert.NotNull(reg.GetMode("search"));
        Assert.NotNull(reg.GetMode("SEARCH"));
    }

    [Fact]
    public void Modes_ReturnsAllRegisteredModes()
    {
        var reg = MakeRegistration("Search", "Recipes");

        Assert.Equal(2, reg.Modes.Count);
    }

    // -----------------------------------------------------------------
    // Registration - constructor guard
    // -----------------------------------------------------------------

    [Fact]
    public void Registration_NullModes_Throws()
    {
        Assert.Throws<ArgumentNullException>(
            () => new DataWindowContentRegistration(null!));
    }

    // -----------------------------------------------------------------
    // Helper
    // -----------------------------------------------------------------

    private static DataWindowContentRegistration MakeRegistration(
        params string[] modeNames)
    {
        var modes = new Dictionary<string, DataWindowModeFactory>();
        foreach (var name in modeNames)
        {
            modes[name] = new DataWindowModeFactory
            {
                // Factories return null for test purposes - we don't call them
                ViewFactory = () => null!,
            };
        }
        return new DataWindowContentRegistration(modes);
    }
}
