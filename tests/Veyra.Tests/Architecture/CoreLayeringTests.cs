using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Xunit;

namespace Veyra.Tests.Architecture;

public sealed class CoreLayeringTests
{
    private static readonly Dictionary<string, int> _levelMap =
        new(StringComparer.Ordinal)
        {
            ["Veyra.Core.Primitives"] = 0,
            ["Veyra.Core.Time"] = 0,
            ["Veyra.Core.Randomness"] = 0,
            ["Veyra.Core.Text"] = 0,
            ["Veyra.Core.Validation"] = 0,
            ["Veyra.Core.World"] = 1,
            ["Veyra.Core.Definitions"] = 1,
            ["Veyra.Core.Environment"] = 2,
            ["Veyra.Core.Observations"] = 2,
            ["Veyra.Core.Correlation"] = 2,
            ["Veyra.Core.Simulation"] = 3,
            ["Veyra.Core.Platforms.Network"] = 4,
            ["Veyra.Core.Platforms.Windows"] = 5,
            ["Veyra.Core.Platforms.Linux"] = 5,
            ["Veyra.Core.Platforms.Cloud"] = 5,
            ["Veyra.Core.Platforms.Mail"] = 5,
            ["Veyra.Core.Platforms.Web"] = 5,
            ["Veyra.Core.Telemetry"] = 5,
            ["Veyra.Core.Evidence"] = 5,
            ["Veyra.Core.Behaviors"] = 6,
            ["Veyra.Core.Scenarios"] = 7,
        };

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void VeyraCore_Namespaces_Follow_LayeringRules()
    {
        string path = ArchitectureTestHelpers.GetAssemblyPath("Veyra.Core");
        IReadOnlyList<ArchitectureTestHelpers.NamespaceDependency> dependencies =
            ArchitectureTestHelpers.ReadInternalNamespaceDependencies(path, "Veyra.Core.");

        List<string> violations = [];

        foreach (ArchitectureTestHelpers.NamespaceDependency dependency in dependencies)
        {
            int? sourceLevel = GetLevel(dependency.SourceNamespace);
            int? targetLevel = GetLevel(dependency.TargetNamespace);

            if (sourceLevel is null)
            {
                violations.Add($"Unclassified source namespace '{dependency.SourceNamespace}' ({dependency.SourceType}).");
                continue;
            }

            if (targetLevel is null)
            {
                violations.Add($"Unclassified target namespace '{dependency.TargetNamespace}' ({dependency.TargetType}).");
                continue;
            }

            if (targetLevel.Value > sourceLevel.Value)
            {
                violations.Add(
                    $"{dependency.SourceType} (level {sourceLevel.Value}) must not depend on {dependency.TargetType} (level {targetLevel.Value}).");
            }

            if (sourceLevel.Value == 5 &&
                targetLevel.Value == 5 &&
                IsConcretePlatform(dependency.SourceNamespace) &&
                IsConcretePlatform(dependency.TargetNamespace) &&
                !string.Equals(dependency.SourceNamespace, dependency.TargetNamespace, StringComparison.Ordinal))
            {
                violations.Add(
                    $"Sibling platform violation: {dependency.SourceType} must not depend on {dependency.TargetType}.");
            }

            if (IsSensorNamespace(dependency.SourceNamespace) &&
                dependency.TargetNamespace.StartsWith("Veyra.Core.Platforms.", StringComparison.Ordinal))
            {
                violations.Add(
                    $"Sensor violation: {dependency.SourceType} must not depend on platform type {dependency.TargetType}.");
            }

            if (sourceLevel.Value < 7 &&
                IsScenariosNamespace(dependency.TargetNamespace))
            {
                violations.Add(
                    $"Scenarios isolation violation: {dependency.SourceType} must not depend on {dependency.TargetType}.");
            }
        }

        violations.Should().BeEmpty("Veyra.Core namespaces must obey docs/architecture/02-solution-dependencies.md §6");
    }

    private static int? GetLevel(string ns)
    {
        if (_levelMap.TryGetValue(ns, out int exactLevel))
        {
            return exactLevel;
        }

        if (ns.StartsWith("Veyra.Core.Telemetry.", StringComparison.Ordinal) ||
            ns.StartsWith("Veyra.Core.Evidence.", StringComparison.Ordinal))
        {
            return 6;
        }

        if (ns.StartsWith("Veyra.Core.Scenarios.", StringComparison.Ordinal))
        {
            return 7;
        }

        foreach (KeyValuePair<string, int> entry in _levelMap)
        {
            if (ns.StartsWith(entry.Key + ".", StringComparison.Ordinal))
            {
                return entry.Value;
            }
        }

        return null;
    }

    private static bool IsConcretePlatform(string ns)
    {
        return ns.StartsWith("Veyra.Core.Platforms.", StringComparison.Ordinal) &&
            !ns.StartsWith("Veyra.Core.Platforms.Network", StringComparison.Ordinal);
    }

    private static bool IsSensorNamespace(string ns)
    {
        return ns.StartsWith("Veyra.Core.Telemetry.", StringComparison.Ordinal);
    }

    private static bool IsScenariosNamespace(string ns)
    {
        return string.Equals(ns, "Veyra.Core.Scenarios", StringComparison.Ordinal) ||
            ns.StartsWith("Veyra.Core.Scenarios.", StringComparison.Ordinal);
    }
}
