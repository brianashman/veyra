using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace Veyra.Tests.Architecture;

public sealed class ProjectPolicyTests
{
    private static readonly string[] _forbiddenPropertyNames =
    [
        "NoWarn",
        "TreatWarningsAsErrors",
        "MSBuildTreatWarningsAsErrors",
        "CodeAnalysisTreatWarningsAsErrors",
        "AnalysisLevel",
    ];

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void ProjectFiles_DoNotOverride_QualityPolicyProperties()
    {
        string repoRoot = ArchitectureTestHelpers.FindRepositoryRoot();
        List<string> projectFiles = [];
        projectFiles.AddRange(Directory.GetFiles(Path.Combine(repoRoot, "src"), "*.csproj", SearchOption.AllDirectories));
        projectFiles.AddRange(Directory.GetFiles(Path.Combine(repoRoot, "tests"), "*.csproj", SearchOption.AllDirectories));
        projectFiles.AddRange(Directory.GetFiles(Path.Combine(repoRoot, "benchmarks"), "*.csproj", SearchOption.AllDirectories));

        List<string> violations = [];
        foreach (string projectFile in projectFiles)
        {
            XDocument xml = ArchitectureTestHelpers.LoadProjectXml(projectFile);
            string projectName = Path.GetFileNameWithoutExtension(projectFile);

            foreach (string propertyName in _forbiddenPropertyNames)
            {
                foreach (XElement _ in xml.Descendants(propertyName))
                {
                    violations.Add($"{projectName}.csproj must not override <{propertyName}> (policy lives in Directory.Build.props).");
                }
            }
        }

        violations.Should().BeEmpty();
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void VeyraCore_HasNoRuntimePackageReferences()
    {
        string repoRoot = ArchitectureTestHelpers.FindRepositoryRoot();
        string coreCsproj = Path.Combine(repoRoot, "src", "Veyra.Core", "Veyra.Core.csproj");
        XDocument xml = ArchitectureTestHelpers.LoadProjectXml(coreCsproj);
        IReadOnlyList<(string Name, string? PrivateAssets)> packages =
            ArchitectureTestHelpers.GetPackageReferences(xml);

        List<string> violations = [];
        foreach ((string name, string? privateAssets) in packages)
        {
            if (!string.Equals(privateAssets, "all", StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"Veyra.Core references package '{name}' without PrivateAssets=\"all\".");
            }
        }

        violations.Should().BeEmpty("Veyra.Core may have no runtime NuGet packages");
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void PackageReferences_DoNotSpecifyInlineVersions()
    {
        string repoRoot = ArchitectureTestHelpers.FindRepositoryRoot();
        List<string> projectFiles = [];
        projectFiles.AddRange(Directory.GetFiles(Path.Combine(repoRoot, "src"), "*.csproj", SearchOption.AllDirectories));
        projectFiles.AddRange(Directory.GetFiles(Path.Combine(repoRoot, "tests"), "*.csproj", SearchOption.AllDirectories));
        projectFiles.AddRange(Directory.GetFiles(Path.Combine(repoRoot, "benchmarks"), "*.csproj", SearchOption.AllDirectories));

        List<string> violations = [];
        foreach (string projectFile in projectFiles)
        {
            XDocument xml = ArchitectureTestHelpers.LoadProjectXml(projectFile);
            string projectName = Path.GetFileNameWithoutExtension(projectFile);

            foreach (XElement packageRef in xml.Descendants("PackageReference"))
            {
                if (packageRef.Attribute("Version") is not null || packageRef.Element("Version") is not null)
                {
                    string name = packageRef.Attribute("Include")?.Value ?? "<unknown>";
                    violations.Add($"{projectName}.csproj must not pin inline Version for '{name}' (use Directory.Packages.props).");
                }
            }
        }

        violations.Should().BeEmpty();
    }
}
