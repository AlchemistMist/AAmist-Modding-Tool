// Author: AAmistAI
using MistModules.Maps.Services;

namespace MistTests.MapWindow;

public sealed class MapLayerGenerationTests
{
    [Fact]
    public void Publish_ReplacesSelectedFoldersAndRemovesStaleCellsKeepingOtherLayers()
    {
        var root = Path.Combine(Path.GetTempPath(), "MistGenerator_" + Guid.NewGuid());
        try
        {
            var stage = Path.Combine(root, ".generation-test");
            Write(root, "ctc_cells/old.dds", "old terrain");
            Write(root, "heightmap/old.dds", "keep height");
            Write(root, "generation_manifest.json", "old manifest");
            Write(stage, "ctc_cells/new.dds", "new terrain");
            Write(stage, "world.xml", "new ownership");
            Write(stage, "generation_manifest.json", "new manifest");
            new MainWorldLayerGenerator(root, root).PublishStaged(stage, ["ctc_cells"]);
            Assert.False(File.Exists(Path.Combine(root, "ctc_cells/old.dds")));
            Assert.Equal("new terrain", File.ReadAllText(Path.Combine(root, "ctc_cells/new.dds")));
            Assert.Equal("keep height", File.ReadAllText(Path.Combine(root, "heightmap/old.dds")));
            Assert.Equal("new ownership", File.ReadAllText(Path.Combine(root, "world.xml")));
            Assert.Equal("new manifest", File.ReadAllText(Path.Combine(root, "generation_manifest.json")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Publish_WhenLaterLayerFails_RestoresEveryPreviousLayerAndMetadata()
    {
        var root = Path.Combine(Path.GetTempPath(), "MistGenerator_" + Guid.NewGuid());
        try
        {
            var stage = Path.Combine(root, ".generation-test");
            Write(root, "ctc_cells/old.dds", "old terrain");
            Write(root, "heightmap/old.dds", "old height");
            Write(root, "world.xml", "old ownership");
            Write(stage, "ctc_cells/new.dds", "new terrain");
            // Deliberately omit the second staged layer, after the first was replaced.
            Assert.ThrowsAny<IOException>(() => new MainWorldLayerGenerator(root, root)
                .PublishStaged(stage, ["ctc_cells", "heightmap"]));
            Assert.Equal("old terrain", File.ReadAllText(Path.Combine(root, "ctc_cells/old.dds")));
            Assert.Equal("old height", File.ReadAllText(Path.Combine(root, "heightmap/old.dds")));
            Assert.Equal("old ownership", File.ReadAllText(Path.Combine(root, "world.xml")));
            Assert.False(File.Exists(Path.Combine(root, "ctc_cells/new.dds")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Publish_RejectsStagingOutsideOutputDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "MistGenerator_" + Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => new MainWorldLayerGenerator(root, root)
            .PublishStaged(Path.Combine(Path.GetTempPath(), "elsewhere"), ["ctc_cells"]));
    }

    private static void Write(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
