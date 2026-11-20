using System.Xml;
using System.Xml.Linq;
using MistTests.Helpers;

namespace MistTests.Shell;

public class LayoutContentIdGuardTests
{
    private static readonly XNamespace Layout = "clr-namespace:AvalonDock.Layout;assembly=AvalonDock";

    [Fact]
    public void MainWindowXaml_LayoutPanesHaveContentIds()
    {
        var path = Path.Combine(ProjectTestHelper.MistAppDir, "MainWindow.xaml");
        var xaml = XDocument.Load(path, LoadOptions.SetLineInfo);
        var documents = xaml.Descendants(Layout + "LayoutDocument").ToArray();
        var panes = documents.Concat(xaml.Descendants(Layout + "LayoutAnchorable"));
        var offenders = panes.Where(pane => string.IsNullOrWhiteSpace((string?)pane.Attribute("ContentId")))
            .Select(pane => $"Line {((IXmlLineInfo)pane).LineNumber}: {pane.Name.LocalName} without ContentId")
            .ToArray();
        Assert.True(offenders.Length == 0, string.Join(Environment.NewLine, offenders));
        Assert.Contains(documents, doc => (string?)doc.Attribute("ContentId") == "WelcomeDoc");
    }
}
