using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Investigations;
using Xunit;

namespace Veyra.Tests.Application;

public sealed class DomainMisuseScenarioTests
{
    private static Investigation Generate(string scenario, ulong seed)
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Directory.Build.props")))
        {
            root = Path.GetDirectoryName(root);
        }

        var pack = InvestigationPack.Load(Path.Combine(root!, "tests", "fixtures", "domain-scenarios"));
        return pack.Generate(new InvestigationRequest(scenario, seed, Days: 4, Employees: 8), TestContext.Current.CancellationToken);
    }

    private static string Field(InvestigationRecord record, string name) => record.Fields.First(f => f.Name == name).Value;

    [Fact]
    [Trait("Category", "Application")]
    [Trait("Speed", "Medium")]
    public void TicketsToCrack_Seeds1To5_Rc4BurstStandsOutFromAesTraffic()
    {
        for (ulong seed = 1; seed <= 5; seed++)
        {
            Investigation made = Generate("tickets-to-crack", seed);
            InvestigationRecord[] tickets = [.. made.Records.Where(r => r.EventId == 4769)];
            InvestigationRecord[] weak = [.. tickets.Where(r => Field(r, "TicketEncryptionType") == "0x17")];

            weak.Should().HaveCount(6);
            weak.Select(r => Field(r, "ServiceName")).Distinct().Should().HaveCount(6);
            weak.Select(r => Field(r, "TargetUserName")).Distinct().Should().ContainSingle();
            weak.Select(r => Field(r, "IpAddress")).Distinct().Should().ContainSingle();
            weak.Should().OnlyContain(r => made.MaliciousRecordIds.Contains(r.Id));
            tickets.Except(weak).Should().HaveCountGreaterThan(30);
            tickets.Except(weak).Should().OnlyContain(r => Field(r, "TicketEncryptionType") == "0x12" && !made.MaliciousRecordIds.Contains(r.Id));
        }
    }

    [Fact]
    [Trait("Category", "Application")]
    [Trait("Speed", "Medium")]
    public void NewDomainAdmin_Seeds1To5_GroupChangeFollowsTheOutsideSignIn()
    {
        for (ulong seed = 1; seed <= 5; seed++)
        {
            Investigation made = Generate("new-domain-admin", seed);
            InvestigationRecord added = made.Records.Single(r => r.EventId == 4728);
            InvestigationRecord signIn = made.Records.Single(r => r.EventId == 4624 && Field(r, "LogonType") == "10" && made.MaliciousRecordIds.Contains(r.Id));

            made.MaliciousRecordIds.Should().Contain(added.Id);
            Field(added, "TargetSid").Should().EndWith("-512");
            Field(added, "SubjectUserName").Should().Be(Field(signIn, "TargetUserName"));
            string.CompareOrdinal(signIn.Time, added.Time).Should().BeLessThan(0);
            made.Records.Should().Contain(r => r.EventId == 4624 && r.Host == added.Host
                && r.Fields.Any(f => f.Name == "TargetLogonId" && f.Value == Field(added, "SubjectLogonId")));
        }
    }
}
