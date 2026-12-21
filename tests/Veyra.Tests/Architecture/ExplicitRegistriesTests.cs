using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Xunit;

namespace Veyra.Tests.Architecture;

public sealed class ExplicitRegistriesTests
{
    private static readonly string[] _productLibraries =
    [
        "Veyra.Core",
        "Veyra.Content",
        "Veyra.Exporters",
        "Veyra.Replay",
        "Veyra.Application",
        "Veyra.Infrastructure",
    ];

    private static readonly IReadOnlyList<(string DeclaringType, string MemberName)> _disallowedDiscoveryCalls =
    [
        ("System.Reflection.Assembly", "GetTypes"),
        ("System.Reflection.Assembly", "GetExportedTypes"),
        ("System.Type", "GetType"),
        ("System.Activator", "CreateInstance"),
    ];

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void ProductLibraries_DoNotUse_AssemblyScanningOrRuntimeActivation()
    {
        List<string> violations = [];

        foreach (string assemblyName in _productLibraries)
        {
            string path = ArchitectureTestHelpers.GetAssemblyPath(assemblyName);
            IReadOnlyList<ArchitectureTestHelpers.MemberReferenceInfo> memberRefs =
                ArchitectureTestHelpers.ReadMemberReferences(path);

            foreach (ArchitectureTestHelpers.MemberReferenceInfo memberRef in memberRefs)
            {
                foreach ((string declaringType, string memberName) in _disallowedDiscoveryCalls)
                {
                    if (string.Equals(memberRef.DeclaringType, declaringType, StringComparison.Ordinal) &&
                        string.Equals(memberRef.MemberName, memberName, StringComparison.Ordinal))
                    {
                        violations.Add(
                            $"{assemblyName} calls {declaringType}.{memberName}; registries must be explicit static tables (A-3).");
                    }
                }
            }
        }

        violations.Should().BeEmpty("product libraries must use explicit registries instead of assembly scanning");
    }
}
