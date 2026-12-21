using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Xunit;

namespace Veyra.Tests.Architecture;

public sealed class AssemblyReferencesTests
{
    private static readonly HashSet<string> _contentAllowedNonFramework =
        new(StringComparer.Ordinal) { "Veyra.Core", "YamlDotNet", "Sep" };

    private static readonly HashSet<string> _exportersAllowedNonFramework =
        new(StringComparer.Ordinal) { "Veyra.Core", "Sep" };

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void VeyraCore_References_OnlyFrameworkAssemblies()
    {
        string path = ArchitectureTestHelpers.GetAssemblyPath("Veyra.Core");
        IReadOnlySet<string> references = ArchitectureTestHelpers.ReadAssemblyReferences(path);

        List<string> violations = [];
        foreach (string name in references)
        {
            if (!IsFrameworkAssembly(name))
            {
                violations.Add($"Veyra.Core references non-framework assembly '{name}'.");
            }
        }

        violations.Should().BeEmpty("Veyra.Core must have zero third-party runtime dependencies");
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void VeyraContent_References_OnlyAllowedAssemblies()
    {
        string path = ArchitectureTestHelpers.GetAssemblyPath("Veyra.Content");
        IReadOnlySet<string> references = ArchitectureTestHelpers.ReadAssemblyReferences(path);

        List<string> violations = [];
        foreach (string name in references)
        {
            if (!IsFrameworkAssembly(name) && !_contentAllowedNonFramework.Contains(name))
            {
                violations.Add($"Veyra.Content references disallowed assembly '{name}'.");
            }
        }

        violations.Should().BeEmpty("Veyra.Content may reference only framework assemblies, Veyra.Core, YamlDotNet, and Sep");
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void VeyraExporters_References_OnlyAllowedAssemblies()
    {
        string path = ArchitectureTestHelpers.GetAssemblyPath("Veyra.Exporters");
        IReadOnlySet<string> references = ArchitectureTestHelpers.ReadAssemblyReferences(path);

        List<string> violations = [];
        foreach (string name in references)
        {
            if (!IsFrameworkAssembly(name) && !_exportersAllowedNonFramework.Contains(name))
            {
                violations.Add($"Veyra.Exporters references disallowed assembly '{name}'.");
            }
        }

        violations.Should().BeEmpty("Veyra.Exporters may reference only framework assemblies, Veyra.Core, and Sep");
    }

    private static bool IsFrameworkAssembly(string name)
    {
        return name.StartsWith("System.", StringComparison.Ordinal)
            || string.Equals(name, "System", StringComparison.Ordinal)
            || string.Equals(name, "netstandard", StringComparison.Ordinal)
            || string.Equals(name, "mscorlib", StringComparison.Ordinal);
    }
}
