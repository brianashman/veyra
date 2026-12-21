using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Xunit;

namespace Veyra.Tests.Architecture;

public sealed class BannedMembersTests
{
    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void VeyraCore_DoesNotReference_BannedMembers()
    {
        IReadOnlyList<string> banned = ArchitectureTestHelpers.LoadBannedSymbolIds(
            "BannedSymbols.Deterministic.txt",
            "BannedSymbols.CoreIsolation.txt");

        List<string> violations = FindViolations("Veyra.Core", banned);
        violations.Should().BeEmpty("Veyra.Core IL must not reference banned determinism or isolation symbols");
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void VeyraContent_DoesNotReference_BannedMembers()
    {
        IReadOnlyList<string> banned = ArchitectureTestHelpers.LoadBannedSymbolIds(
            "BannedSymbols.Deterministic.txt",
            "BannedSymbols.Content.txt");

        List<string> violations = FindViolations("Veyra.Content", banned);
        violations.Should().BeEmpty("Veyra.Content IL must not reference banned determinism or YamlDotNet serializer symbols");
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Speed", "Fast")]
    public void VeyraExporters_DoesNotReference_BannedMembers()
    {
        IReadOnlyList<string> banned = ArchitectureTestHelpers.LoadBannedSymbolIds(
            "BannedSymbols.Deterministic.txt");

        List<string> violations = FindViolations("Veyra.Exporters", banned);
        violations.Should().BeEmpty("Veyra.Exporters IL must not reference banned determinism symbols");
    }

    private static List<string> FindViolations(string assemblyName, IReadOnlyList<string> bannedSymbols)
    {
        string path = ArchitectureTestHelpers.GetAssemblyPath(assemblyName);
        IReadOnlyList<ArchitectureTestHelpers.MemberReferenceInfo> memberRefs =
            ArchitectureTestHelpers.ReadMemberReferences(path);

        HashSet<string> bannedTypes = new(StringComparer.Ordinal);
        Dictionary<string, HashSet<string>> bannedMembers = new(StringComparer.Ordinal);

        foreach (string symbolId in bannedSymbols)
        {
            if (symbolId.StartsWith("T:", StringComparison.Ordinal))
            {
                bannedTypes.Add(symbolId[2..]);
            }
            else if (symbolId.StartsWith("M:", StringComparison.Ordinal) ||
                symbolId.StartsWith("P:", StringComparison.Ordinal) ||
                symbolId.StartsWith("F:", StringComparison.Ordinal))
            {
                string body = symbolId[2..];
                int parenIndex = body.IndexOf('(', StringComparison.Ordinal);
                string withoutParams = parenIndex >= 0 ? body[..parenIndex] : body;
                int lastDot = withoutParams.LastIndexOf('.');
                if (lastDot > 0)
                {
                    string typeName = withoutParams[..lastDot];
                    string memberName = withoutParams[(lastDot + 1)..];
                    if (symbolId.StartsWith("P:", StringComparison.Ordinal))
                    {
                        AddMember(bannedMembers, typeName, "get_" + memberName);
                        AddMember(bannedMembers, typeName, "set_" + memberName);
                    }
                    else
                    {
                        AddMember(bannedMembers, typeName, memberName);
                    }
                }
            }
        }

        List<string> violations = [];
        foreach (ArchitectureTestHelpers.MemberReferenceInfo memberRef in memberRefs)
        {
            if (bannedTypes.Contains(memberRef.DeclaringType))
            {
                violations.Add($"{assemblyName} references banned type {memberRef.DeclaringType} (member {memberRef.MemberName}).");
                continue;
            }

            if (bannedMembers.TryGetValue(memberRef.DeclaringType, out HashSet<string>? members) &&
                members.Contains(memberRef.MemberName))
            {
                violations.Add($"{assemblyName} references banned member {memberRef.DeclaringType}.{memberRef.MemberName}.");
            }
        }

        return violations;
    }

    private static void AddMember(Dictionary<string, HashSet<string>> map, string typeName, string memberName)
    {
        if (!map.TryGetValue(typeName, out HashSet<string>? members))
        {
            members = new HashSet<string>(StringComparer.Ordinal);
            map[typeName] = members;
        }

        members.Add(memberName);
    }
}
