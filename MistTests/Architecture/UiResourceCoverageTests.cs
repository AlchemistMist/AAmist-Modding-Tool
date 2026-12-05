// Author: AAmistAI
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MistCore.Localisation;
using MistTests.Helpers;

namespace MistTests.Architecture;

public sealed partial class UiResourceCoverageTests
{
    [Fact]
    public void ResourceCataloguesHaveAllThreeLanguagesAndKeepMessageArguments()
    {
        var directory = Path.Combine(ProjectTestHelper.MistCoreDir, "Localisation", "Resources");
        var neutral = Directory.GetFiles(directory, "*.resx")
            .Where(file => !Path.GetFileNameWithoutExtension(file).Contains('.')).ToArray();
        Assert.NotEmpty(neutral);
        var errors = new List<string>();
        foreach (var file in neutral)
        {
            var scope = Path.GetFileNameWithoutExtension(file);
            var english = Read(file);
            if (english.Keys.Any(key => !key.StartsWith(scope + ".", StringComparison.Ordinal)))
                errors.Add($"{scope}: All resource keys must use the catalogue's descriptive scope.");
            foreach (var culture in new[] { "de", "fr" })
            {
                var translatedFile = Path.Combine(directory, $"{scope}.{culture}.resx");
                if (!File.Exists(translatedFile)) { errors.Add($"Missing {scope}.{culture}.resx"); continue; }
                var translations = Read(translatedFile);
                foreach (var key in english.Keys.Except(translations.Keys)) errors.Add($"{culture}: Missing {key}");
                foreach (var key in translations.Keys.Except(english.Keys)) errors.Add($"{culture}: Unexpected {key}");
                foreach (var (key, text) in translations)
                {
                    if (!english.TryGetValue(key, out var source)) continue;
                    if (string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(source))
                        errors.Add($"{culture}: Empty translation for {key}");
                    if (!Arguments(source).SetEquals(Arguments(text)))
                        errors.Add($"{culture}: Message arguments differ for {key}");
                }
            }
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Theory]
    [InlineData("en", "Search", "Items")]
    [InlineData("de", "Suchen", "Gegenst\u00e4nde")]
    [InlineData("fr", "Rechercher", "Objets")]
    public void ScopedResourcesAreLoadedFromCompiledAssemblies(string culture, string search, string itemTitle)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            Assert.Equal(search, UiText.Get("Common.Search"));
            Assert.Equal(itemTitle, UiText.Get("Shell.ItemsModuleTitle"));
            Assert.Equal("Custom field", UiText.GetOrDefault("Items.CustomFieldNotInResources", "Custom field"));
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    private static Dictionary<string, string> Read(string path) => XDocument.Load(path).Root!.Elements("data")
        .ToDictionary(node => (string)node.Attribute("name")!, node => (string?)node.Element("value") ?? "", StringComparer.Ordinal);

    private static HashSet<string> Arguments(string value) =>
        CompositeArgument().Matches(value).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"(?<!\{)\{(\d+)(?:[:},])", RegexOptions.CultureInvariant)]
    private static partial Regex CompositeArgument();
}
