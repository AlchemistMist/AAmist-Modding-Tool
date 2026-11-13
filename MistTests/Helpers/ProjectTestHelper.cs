// ProjectTestHelper.cs - Author: AAmistAI
// Shared helpers for tests that need to locate the repo root and source files.
namespace MistTests.Helpers;

/// <summary>
/// Locates the repo root at test time by walking up from the test assembly's
/// base directory until it finds MistModdingTool.slnx. Exposes paths to each
/// project folder and enumerates source files for scanning tests.
/// </summary>
public static class ProjectTestHelper
{
    private static readonly Lazy<string> CachedRepoRoot = new(FindRepoRoot);

    /// <summary>Absolute path to the repo root (directory containing MistModdingTool.slnx).</summary>
    public static string RepoRoot => CachedRepoRoot.Value;

    /// <summary>Absolute path to the MistApp project folder.</summary>
    public static string MistAppDir => Path.Combine(RepoRoot, "MistApp");

    /// <summary>Absolute path to the MistCore project folder.</summary>
    public static string MistCoreDir => Path.Combine(RepoRoot, "MistCore");

    /// <summary>Absolute path to the MistModules folder.</summary>
    public static string MistModulesDir => Path.Combine(RepoRoot, "MistModules");

    /// <summary>Absolute path to the MistTests project folder.</summary>
    public static string MistTestsDir => Path.Combine(RepoRoot, "MistTests");

    // Paths to individual csproj files.

    public static string MistAppCsproj => Path.Combine(MistAppDir, "MistApp.csproj");
    public static string MistCoreCsproj => Path.Combine(MistCoreDir, "MistCore.csproj");
    public static string ContractsCsproj => Path.Combine(MistModulesDir, "Contracts", "MistModules.Contracts.csproj");

    /// <summary>
    /// Enumerates all .xaml files under MistApp, excluding obj\ and bin\ directories.
    /// </summary>
    public static IEnumerable<string> EnumerateMistAppXamlFiles()
    {
        return EnumerateSourceFiles(MistAppDir, "*.xaml");
    }

    /// <summary>
    /// Enumerates all .xaml.cs files under MistApp, excluding obj\ and bin\ directories.
    /// </summary>
    public static IEnumerable<string> EnumerateMistAppCodeBehindFiles()
    {
        return EnumerateSourceFiles(MistAppDir, "*.xaml.cs");
    }

    public static IEnumerable<string> EnumerateUiXamlFiles()
        => EnumerateMistAppXamlFiles().Concat(EnumerateSourceFiles(MistModulesDir, "*.xaml"))
            .Concat(EnumerateSourceFiles(Path.Combine(RepoRoot, "MistUi"), "*.xaml"))
            .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                && !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    public static IEnumerable<string> EnumerateUiCodeBehindFiles()
        => EnumerateMistAppCodeBehindFiles().Concat(EnumerateSourceFiles(MistModulesDir, "*.xaml.cs"))
            .Concat(EnumerateSourceFiles(Path.Combine(RepoRoot, "MistUi"), "*.cs"))
            .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                && !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    /// <summary>
    /// Discovers all MistModules\*\*.csproj files dynamically.
    /// Excludes obj\ and bin\ subdirectories.
    /// </summary>
    public static IEnumerable<string> EnumerateModuleCsprojs()
    {
        if (!Directory.Exists(MistModulesDir))
            yield break;

        foreach (var dir in Directory.EnumerateDirectories(MistModulesDir))
        {
            foreach (var csproj in Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly))
            {
                yield return csproj;
            }
        }
    }

    /// <summary>
    /// Enumerates files matching a search pattern under the given root,
    /// skipping obj\ and bin\ directories.
    /// </summary>
    private static IEnumerable<string> EnumerateSourceFiles(string rootDir, string searchPattern)
    {
        foreach (var file in Directory.EnumerateFiles(rootDir, searchPattern, SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(rootDir, file);

            if (relative.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                relative.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;

            yield return file;
        }
    }

    /// <summary>
    /// Walk up from AppContext.BaseDirectory until we find a directory
    /// containing MistModdingTool.slnx.
    /// </summary>
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MistModdingTool.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException(
            "Could not locate the repo root (directory containing MistModdingTool.slnx) " +
            $"by walking up from {AppContext.BaseDirectory}. " +
            "Is the test assembly running from inside the repo tree?");
    }
}
