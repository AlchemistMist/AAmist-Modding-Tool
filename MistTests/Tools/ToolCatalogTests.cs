using MistCore.Tools;

namespace MistTests.Tools;

// Integration tests for ToolCatalog and HelloTool end-to-end.
// These tests exercise the tool pipeline without WPF or game data.
//
// Author: AAmistAI
public class ToolCatalogTests
{
    // ---------------------------------------------------------------
    //  Test 1: Register + enumerate
    // ---------------------------------------------------------------

    [Fact]
    public void Register_HelloTool_ShowsInAll()
    {
        var catalog = new ToolCatalog();
        catalog.Register(new HelloTool());

        var registered = Assert.Single(catalog.All);
        Assert.Equal("Sample/Hello", registered.MenuPath);
    }

    [Fact]
    public void Register_DuplicateMenuPath_Throws()
    {
        var catalog = new ToolCatalog();
        catalog.Register(new HelloTool());

        Assert.Throws<ArgumentException>(() => catalog.Register(new HelloTool()));
    }

    // ---------------------------------------------------------------
    //  Test 2: HelloTool elements are well-formed
    // ---------------------------------------------------------------

    [Fact]
    public void HelloTool_Elements_AreNonEmptyWithButtonAndValidIds()
    {
        var tool = new HelloTool();

        Assert.True(tool.Elements.Count > 0, "HelloTool.Elements must not be empty.");

        // At least one ButtonElement.
        Assert.Contains(tool.Elements, e => e is ButtonElement);

        // Every TextInput and PathInput has a non-empty Id.
        foreach (var el in tool.Elements)
        {
            if (el is TextInput txt)
                Assert.False(string.IsNullOrWhiteSpace(txt.Id),
                    $"TextInput has a null/empty Id (Label: \"{txt.Label}\").");

            if (el is PathInput path)
                Assert.False(string.IsNullOrWhiteSpace(path.Id),
                    $"PathInput has a null/empty Id (Label: \"{path.Label}\").");
        }
    }

    // ---------------------------------------------------------------
    //  Test 3: HelloTool.OnButtonAsync with valid inputs
    // ---------------------------------------------------------------

    [Fact]
    public async Task HelloTool_OnButtonAsync_Run_ReturnsSuccessAndWritesLog()
    {
        var tool = new HelloTool();

        // Unique temp directory so parallel test runs don't collide.
        var tempDir = Path.Combine(Path.GetTempPath(), "MistTests_HelloTool_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);

            var values = new Dictionary<string, string>
            {
                ["name"] = "TestUser",
                ["output_folder"] = tempDir,
            };

            var progressLines = new List<string>();
            // SyncProgress invokes inline - Progress<T> posts async and races the assert.
            var progress = new Helpers.SyncProgress<string>(progressLines.Add);

            var result = await tool.OnButtonAsync("run", values, progress);

            Assert.True(result.Success, $"Expected success but got: {result.Message}");

            // Progress should have received at least one line.
            Assert.True(progressLines.Count > 0, "Expected at least one progress line.");

            // A hello-tool_*.log file should exist in the temp folder.
            var logFiles = Directory.GetFiles(tempDir, "hello-tool_*.log");
            Assert.True(logFiles.Length > 0,
                $"Expected a hello-tool_*.log file in {tempDir} but found none.");
        }
        finally
        {
            // Clean up the temp directory.
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    // ---------------------------------------------------------------
    //  Test 4: Unknown buttonId returns failure
    // ---------------------------------------------------------------

    [Fact]
    public async Task HelloTool_OnButtonAsync_UnknownButton_ReturnsFalse()
    {
        var tool = new HelloTool();

        var values = new Dictionary<string, string>
        {
            ["name"] = "TestUser",
            ["output_folder"] = Path.GetTempPath(),
        };

        var progress = new Progress<string>(_ => { });

        var result = await tool.OnButtonAsync("nonexistent", values, progress);

        Assert.False(result.Success, "Expected failure for unknown buttonId.");
    }
}
