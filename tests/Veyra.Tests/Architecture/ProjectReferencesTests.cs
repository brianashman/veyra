using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace Veyra.Tests.Architecture;

public sealed class ProjectReferencesTests
{
    private static readonly Dictionary<string, HashSet<string>> _allowedReferences =
        new(StringComparer.Ordinal)
        {
            ["Veyra.Core"] = new(StringComparer.Ordinal),
            ["Veyra.Content"] = new(StringComparer.Ordinal) { "Veyra.Core" },
            ["Veyra.Exporters"] = new(StringComparer.Ordinal) { "Veyra.Core" },
            ["Veyra.Replay"] = new(StringComparer.Ordinal) { "Veyra.Core", "Veyra.Exporters" },
            ["Veyra.Application"] = new(StringComparer.Ordinal) { "Veyra.Core", "Veyra.Content", "Veyra.Exporters", "Veyra.Replay" },
            ["Veyra.Infrastructure"] = new(StringComparer.Ordinal) { "Veyra.Core", "Veyra.Content", "Veyra.Exporters", "Veyra.Replay", "Veyra.Application" },
            ["Veyra.Cli"] = new(StringComparer.Ordinal) { "Veyra.Application", "Veyra.Infrastructure" },
            ["Veyra.Gui"] = new(StringComparer.Ordinal) { "Veyra.Application", "Veyra.Infrastructure" },
            ["Veyra.Labs"] = new(StringComparer.Ordinal),
        };

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void ProjectReferences_Match_SolutionDependencyMatrix()
    {
        string repoRoot = ArchitectureTestHelpers.FindRepositoryRoot();
        string srcDir = Path.Combine(repoRoot, "src");
        string[] projectFiles = Directory.GetFiles(srcDir, "*.csproj", SearchOption.AllDirectories);

        List<string> violations = [];
        HashSet<string> seenProjects = new(StringComparer.Ordinal);

        foreach (string projectFile in projectFiles)
        {
            string projectName = Path.GetFileNameWithoutExtension(projectFile);
            seenProjects.Add(projectName);

            if (!_allowedReferences.TryGetValue(projectName, out HashSet<string>? allowed))
            {
                violations.Add($"Unexpected project under src/: {projectName}");
                continue;
            }

            XDocument xml = ArchitectureTestHelpers.LoadProjectXml(projectFile);
            HashSet<string> actual = ArchitectureTestHelpers.GetProjectReferences(xml);

            foreach (string reference in actual)
            {
                if (!allowed.Contains(reference))
                {
                    violations.Add($"{projectName} must not reference {reference}.");
                }
            }

            foreach (string expected in allowed)
            {
                if (!actual.Contains(expected))
                {
                    violations.Add($"{projectName} is missing expected ProjectReference to {expected}.");
                }
            }
        }

        foreach (string expectedProject in _allowedReferences.Keys)
        {
            if (!seenProjects.Contains(expectedProject))
            {
                violations.Add($"Missing expected project under src/: {expectedProject}");
            }
        }

        violations.Should().BeEmpty("all src project references must match docs/architecture/02-solution-dependencies.md §2");
    }
}
