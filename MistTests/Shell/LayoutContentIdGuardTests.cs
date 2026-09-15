// Guard: every LayoutAnchorable and LayoutDocument in MainWindow.xaml
// must have a ContentId for layout persistence. Without ContentId,
// XmlLayoutSerializer cannot match panes during restore and the pane's
// content is lost.
//
// Ported from v1. LayoutStalePaneGuardTests not ported - depends on
// LayoutValidator which does not exist in v2 yet (no layout persistence
// service). ResetLayout menu check dropped - v2 has no ResetLayout menu.
//
// Author: AAmistAI
using System.Text.RegularExpressions;
using MistTests.Helpers;

namespace MistTests.Shell;

public class LayoutContentIdGuardTests
{
    // All ContentIds that the data-window layout persistence depends on.
    private static readonly string[] RequiredContentIds =
    {
        "WelcomeDoc",
    };

    [Theory]
    [MemberData(nameof(GetRequiredContentIds))]
    public void MainWindowXaml_ContainsRequiredContentId(string contentId)
    {
        var xamlPath = Path.Combine(ProjectTestHelper.MistAppDir, "MainWindow.xaml");
        Assert.True(File.Exists(xamlPath), $"MainWindow.xaml not found at {xamlPath}");
        var content = File.ReadAllText(xamlPath);

        Assert.Contains($"ContentId=\"{contentId}\"", content);
    }

    [Fact]
    public void MainWindowXaml_AllAnchorablesHaveContentId()
    {
        var xamlPath = Path.Combine(ProjectTestHelper.MistAppDir, "MainWindow.xaml");
        Assert.True(File.Exists(xamlPath), $"MainWindow.xaml not found at {xamlPath}");
        var lines = File.ReadAllLines(xamlPath);

        var anchorableOpen = new Regex(
            @"<avalonDockLayout:LayoutAnchorable\b", RegexOptions.Compiled);
        var hasContentId = new Regex(
            @"\bContentId\s*=\s*""[^""]+""", RegexOptions.Compiled);

        var offenders = new List<string>();

        for (int i = 0; i < lines.Length; i++)
        {
            if (!anchorableOpen.IsMatch(lines[i])) continue;

            // The element may span multiple lines. Collect until we find
            // the closing > of the opening tag.
            var block = lines[i];
            int j = i + 1;
            while (!block.Contains('>') && j < lines.Length)
            {
                block += " " + lines[j];
                j++;
            }

            if (!hasContentId.IsMatch(block))
                offenders.Add($"Line {i + 1}: LayoutAnchorable without ContentId");
        }

        Assert.True(offenders.Count == 0,
            "Every LayoutAnchorable needs a ContentId for layout persistence. " +
            "Offenders:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void MainWindowXaml_AllDocumentsHaveContentId()
    {
        var xamlPath = Path.Combine(ProjectTestHelper.MistAppDir, "MainWindow.xaml");
        Assert.True(File.Exists(xamlPath), $"MainWindow.xaml not found at {xamlPath}");
        var lines = File.ReadAllLines(xamlPath);

        var documentOpen = new Regex(
            @"<avalonDockLayout:LayoutDocument\b", RegexOptions.Compiled);
        var hasContentId = new Regex(
            @"\bContentId\s*=\s*""[^""]+""", RegexOptions.Compiled);

        var offenders = new List<string>();

        for (int i = 0; i < lines.Length; i++)
        {
            if (!documentOpen.IsMatch(lines[i])) continue;

            var block = lines[i];
            int j = i + 1;
            while (!block.Contains('>') && j < lines.Length)
            {
                block += " " + lines[j];
                j++;
            }

            if (!hasContentId.IsMatch(block))
                offenders.Add($"Line {i + 1}: LayoutDocument without ContentId");
        }

        Assert.True(offenders.Count == 0,
            "Every LayoutDocument needs a ContentId for layout persistence. " +
            "Offenders:\n" + string.Join("\n", offenders));
    }

    public static IEnumerable<object[]> GetRequiredContentIds()
        => RequiredContentIds.Select(id => new object[] { id });
}
