using System.Text.RegularExpressions;
using MistTests.Helpers;

namespace MistTests.Style;

// Guard rail: all GUI colours must live in MistApp\Themes\DarkTheme.xaml and be
// referenced by name (DynamicResource/StaticResource Theme.*). These tests fail
// the suite if anyone hardcodes a colour literal in any other XAML or code-behind
// file, enforcing the rule at test time instead of relying on code review.
//
// v2 starts clean - no allowlist. Ported from v1 with proven regex patterns.
//
// Author: AAmistAI
public class ThemeGuardTests
{
    // The one file where hex colour definitions are allowed.
    private static readonly string DarkThemeXamlRelative =
        Path.Combine("Themes", "DarkTheme.xaml");

    // ---------------------------------------------------------------
    //  Regex patterns (ported from v1 ThemeGuardTests)
    // ---------------------------------------------------------------

    // Quoted hex colour attribute values: "#RGB", "#ARGB", "#RRGGBB", "#AARRGGBB".
    // Matches 3, 4, 6, or 8 hex digits after the # sign inside quotes.
    private static readonly Regex HexColorLiteral =
        new("\"#[0-9A-Fa-f]{3,8}\"", RegexOptions.Compiled);

    // SystemColors references (e.g. {x:Static SystemColors.WindowBrush}).
    private static readonly Regex SystemColorsRef =
        new(@"SystemColors\.", RegexOptions.Compiled);

    // Named colour in a brush-typed attribute.
    // Matches Background="White", Fill="Red", etc. Transparent is excluded below.
    // \b prevents false positives on non-brush attributes like LastChildFill="True".
    private static readonly Regex NamedColorInBrushAttr = new(
        @"\b(?:Background|Foreground|BorderBrush|Fill|Stroke|CaretBrush|SelectionBrush|OpacityMask)\s*=\s*""([A-Za-z][A-Za-z]+)""",
        RegexOptions.Compiled);

    // Named colour in a Setter Value for a brush property.
    // Matches Property="Background" Value="White" on the same line.
    private static readonly Regex NamedColorInSetter = new(
        @"Property\s*=\s*""(?:Background|Foreground|BorderBrush|Fill|Stroke|CaretBrush|SelectionBrush|OpacityMask)""\s+Value\s*=\s*""([A-Za-z][A-Za-z]+)""",
        RegexOptions.Compiled);

    // Code-behind: Color.FromRgb/FromArgb, Colors.<Name>, new SolidColorBrush.
    private static readonly Regex CodeBehindColorLiteral = new(
        @"Color\.From(?:Rgb|Argb)\s*\(|Colors\.\w+|new\s+SolidColorBrush\s*\(",
        RegexOptions.Compiled);

    // ---------------------------------------------------------------
    //  Test 1: No hex colours in XAML outside DarkTheme.xaml
    // ---------------------------------------------------------------

    [Fact]
    public void MistAppXaml_ContainsNoHardcodedHexColors()
    {
        var appDir = ProjectTestHelper.MistAppDir;
        var offenders = new List<string>();

        foreach (var file in ProjectTestHelper.EnumerateMistAppXamlFiles())
        {
            var relative = Path.GetRelativePath(appDir, file);

            // DarkTheme.xaml is the ONE place hex colours are defined.
            if (string.Equals(relative, DarkThemeXamlRelative, StringComparison.OrdinalIgnoreCase))
                continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (Match m in HexColorLiteral.Matches(lines[i]))
                {
                    offenders.Add($"{relative}:{i + 1}: {m.Value}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Hardcoded hex colours found. Move them into MistApp\\Themes\\DarkTheme.xaml " +
            "as a named Theme.* key and reference it with DynamicResource (StaticResource " +
            "inside triggers). Offenders:\n" + string.Join("\n", offenders));
    }

    // ---------------------------------------------------------------
    //  Test 2: No SystemColors or named colours in XAML outside Themes\
    // ---------------------------------------------------------------

    [Fact]
    public void MistAppXaml_ContainsNoSystemColorsOrNamedColors()
    {
        var appDir = ProjectTestHelper.MistAppDir;
        var offenders = new List<string>();

        foreach (var file in ProjectTestHelper.EnumerateMistAppXamlFiles())
        {
            var relative = Path.GetRelativePath(appDir, file);

            // The entire Themes\ directory is the palette - skip it.
            if (relative.StartsWith("Themes" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];

                // SystemColors references
                foreach (Match m in SystemColorsRef.Matches(line))
                {
                    offenders.Add($"{relative}:{i + 1}: SystemColors reference: ...{m.Value}...");
                }

                // Named colour in direct brush attribute
                foreach (Match m in NamedColorInBrushAttr.Matches(line))
                {
                    var colorName = m.Groups[1].Value;
                    if (!string.Equals(colorName, "Transparent", StringComparison.OrdinalIgnoreCase))
                        offenders.Add($"{relative}:{i + 1}: named colour \"{colorName}\" in {m.Value}");
                }

                // Named colour in Setter Value for a brush property
                foreach (Match m in NamedColorInSetter.Matches(line))
                {
                    var colorName = m.Groups[1].Value;
                    if (!string.Equals(colorName, "Transparent", StringComparison.OrdinalIgnoreCase))
                        offenders.Add($"{relative}:{i + 1}: named colour in setter: {m.Value}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "SystemColors references or named colour literals found outside Themes\\. " +
            "Use {DynamicResource Theme.X} instead (define new keys in DarkTheme.xaml " +
            "if needed). Offenders:\n" + string.Join("\n", offenders));
    }

    // ---------------------------------------------------------------
    //  Test 3: No hardcoded colours in code-behind (*.xaml.cs)
    // ---------------------------------------------------------------

    [Fact]
    public void MistAppCodeBehind_ContainsNoHardcodedColorLiterals()
    {
        var appDir = ProjectTestHelper.MistAppDir;
        var offenders = new List<string>();

        foreach (var file in ProjectTestHelper.EnumerateMistAppCodeBehindFiles())
        {
            var relative = Path.GetRelativePath(appDir, file);

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (Match m in CodeBehindColorLiteral.Matches(lines[i]))
                {
                    offenders.Add($"{relative}:{i + 1}: {m.Value}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Hardcoded Color.FromRgb/FromArgb/Colors.<Name>/SolidColorBrush found in code-behind. " +
            "Use TryFindResource(\"Theme.X\") instead. Define new keys in DarkTheme.xaml if needed. " +
            "Offenders:\n" + string.Join("\n", offenders));
    }
}
