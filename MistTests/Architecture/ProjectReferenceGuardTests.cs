using System.Xml.Linq;
using MistTests.Helpers;

namespace MistTests.Architecture;

// Guard rail: enforce the project reference rules from PRD-001.
// Parses csproj XML directly - no MSBuild evaluation needed.
//
// Module projects reference Contracts, MistCore, and shared WPF infrastructure in MistUi.
// Feature modules remain isolated from each other and from the application shell.
//
// Author: AAmistAI
public class ProjectReferenceGuardTests
{
    // ---------------------------------------------------------------
    //  Helper: parse a csproj and extract useful pieces
    // ---------------------------------------------------------------

    private static XDocument LoadCsproj(string path)
    {
        Assert.True(File.Exists(path), $"Expected csproj not found: {path}");
        return XDocument.Load(path);
    }

    /// <summary>
    /// Returns the leaf file name (without path or extension) from each
    /// ProjectReference Include attribute in the csproj.
    /// </summary>
    private static List<string> GetProjectReferenceNames(XDocument doc)
    {
        return doc.Descendants()
            .Where(e => e.Name.LocalName == "ProjectReference")
            .Select(e => (string?)e.Attribute("Include"))
            .Where(inc => inc is not null)
            .Select(inc => Path.GetFileNameWithoutExtension(inc!))
            .ToList();
    }

    private static List<string> GetPackageReferenceNames(XDocument doc)
    {
        return doc.Descendants()
            .Where(e => e.Name.LocalName == "PackageReference")
            .Select(e => (string?)e.Attribute("Include"))
            .Where(inc => inc is not null)
            .Select(inc => inc!)
            .ToList();
    }

    // ---------------------------------------------------------------
    //  Test 1: Contracts has zero references
    // ---------------------------------------------------------------

    [Fact]
    public void Contracts_HasZeroProjectAndPackageReferences()
    {
        var doc = LoadCsproj(ProjectTestHelper.ContractsCsproj);

        var projRefs = GetProjectReferenceNames(doc);
        Assert.True(projRefs.Count == 0,
            "MistModules.Contracts.csproj must have zero ProjectReference elements. " +
            $"Found: {string.Join(", ", projRefs)}");

        var pkgRefs = GetPackageReferenceNames(doc);
        Assert.True(pkgRefs.Count == 0,
            "MistModules.Contracts.csproj must have zero PackageReference elements. " +
            $"Found: {string.Join(", ", pkgRefs)}");
    }

    // ---------------------------------------------------------------
    //  Test 2: MistCore has no WPF, targets net10.0 (not -windows)
    // ---------------------------------------------------------------

    [Fact]
    public void MistCore_HasNoWpfDependency()
    {
        var doc = LoadCsproj(ProjectTestHelper.MistCoreCsproj);
        var raw = File.ReadAllText(ProjectTestHelper.MistCoreCsproj);

        // No UseWPF property.
        var useWpfElements = doc.Descendants()
            .Where(e => e.Name.LocalName == "UseWPF")
            .ToList();
        Assert.True(useWpfElements.Count == 0,
            "MistCore.csproj must not contain a UseWPF property.");

        // No reference to WPF assemblies or the WPF SDK pack.
        string[] wpfAssemblies =
        {
            "PresentationFramework",
            "PresentationCore",
            "WindowsBase",
            "Microsoft.WindowsDesktop.App.WPF",
        };

        foreach (var asm in wpfAssemblies)
        {
            Assert.DoesNotContain(asm, raw);
        }

        // TargetFramework is net10.0, not net10.0-windows.
        var targetFw = doc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "TargetFramework")
            ?.Value;
        Assert.NotNull(targetFw);
        Assert.Equal("net10.0", targetFw);
    }

    // ---------------------------------------------------------------
    //  Test 3: Modules reference only contracts, core services and shared UI infrastructure.
    // ---------------------------------------------------------------

    [Fact]
    public void ModuleProjects_OnlyReferenceContractsCoreAndSharedUi()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MistModules.Contracts",
            "MistCore",
            "MistUi",
        };

        var moduleCsprojs = ProjectTestHelper.EnumerateModuleCsprojs()
            .Where(p => !p.EndsWith("MistModules.Contracts.csproj", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.True(moduleCsprojs.Count > 0,
            "Expected at least one non-Contracts module csproj under MistModules\\.");

        var offenders = new List<string>();

        foreach (var csproj in moduleCsprojs)
        {
            var doc = LoadCsproj(csproj);
            var projRefs = GetProjectReferenceNames(doc);
            var name = Path.GetFileName(csproj);

            foreach (var refName in projRefs)
            {
                if (!allowed.Contains(refName))
                {
                    offenders.Add($"{name} references {refName}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Module projects may only reference MistModules.Contracts, MistCore and MistUi. " +
            "Offenders:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void SharedUi_ReferencesOnlyCoreAndContracts()
    {
        var doc = LoadCsproj(Path.Combine(ProjectTestHelper.RepoRoot, "MistUi", "MistUi.csproj"));
        Assert.All(GetProjectReferenceNames(doc), name =>
            Assert.Contains(name, new[] { "MistCore", "MistModules.Contracts" }));
        Assert.Equal("true", doc.Descendants().Single(e => e.Name.LocalName == "UseWPF").Value);
    }

    // ---------------------------------------------------------------
    //  Test 4: No module references MistApp
    // ---------------------------------------------------------------

    [Fact]
    public void ModuleProjects_DoNotReferenceMistApp()
    {
        var moduleCsprojs = ProjectTestHelper.EnumerateModuleCsprojs().ToList();
        var offenders = new List<string>();

        foreach (var csproj in moduleCsprojs)
        {
            var doc = LoadCsproj(csproj);
            var projRefs = GetProjectReferenceNames(doc);
            var name = Path.GetFileName(csproj);

            if (projRefs.Any(r => r.Equals("MistApp", StringComparison.OrdinalIgnoreCase)))
            {
                offenders.Add(name);
            }
        }

        Assert.True(offenders.Count == 0,
            "No module project may reference MistApp. Offenders:\n" +
            string.Join("\n", offenders));
    }

    // ---------------------------------------------------------------
    //  Test 5: No module references another module (Contracts excepted)
    // ---------------------------------------------------------------

    [Fact]
    public void ModuleProjects_DoNotCrossReferenceOtherModules()
    {
        var moduleCsprojs = ProjectTestHelper.EnumerateModuleCsprojs().ToList();

        // Build the set of all module project names for lookup.
        var moduleNames = moduleCsprojs
            .Select(p => Path.GetFileNameWithoutExtension(p))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var offenders = new List<string>();

        foreach (var csproj in moduleCsprojs)
        {
            var doc = LoadCsproj(csproj);
            var projRefs = GetProjectReferenceNames(doc);
            var name = Path.GetFileName(csproj);

            foreach (var refName in projRefs)
            {
                // Referencing Contracts is allowed.
                if (refName.Equals("MistModules.Contracts", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Any other module reference is forbidden.
                if (moduleNames.Contains(refName))
                {
                    offenders.Add($"{name} references module {refName}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "No module project may reference another module project (Contracts excepted). " +
            "Offenders:\n" + string.Join("\n", offenders));
    }
}
