// Author: AAmistAI
using MistCore.DataWindow;

namespace MistTests.DataWindow;

public class PinnedReferenceTextTests
{
    [Fact]
    public void FormatAndParse_RoundTripAcrossModulesAndDeduplicate()
    {
        var references = new[] { new PinnedReference("items", 12), new PinnedReference("npcs", 7) };
        var text = PinnedReferenceText.Format(references);
        Assert.Equal(references, PinnedReferenceText.Parse(text));
        Assert.Equal(2, PinnedReferenceText.Parse("(items, 12), (npcs,7)\n(items,12)").Count);
        Assert.Empty(PinnedReferenceText.Parse("  "));
    }

    [Theory]
    [InlineData("(items, -1)")]
    [InlineData("(items, 0)")]
    [InlineData("(items, 9223372036854775808)")]
    [InlineData("(items, 1) garbage")]
    [InlineData("items, 1")]
    [InlineData("(items, 1); DELETE FROM items;")]
    public void Parse_RejectsMalformedEntries(string text)
        => Assert.Throws<FormatException>(() => PinnedReferenceText.Parse(text));
}
