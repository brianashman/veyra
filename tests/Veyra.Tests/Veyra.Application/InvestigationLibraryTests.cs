using System;
using System.Collections.Immutable;
using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Investigations;
using Veyra.Core.Definitions;
using Veyra.Core.Scenarios;
using Xunit;

namespace Veyra.Tests.Application;

public sealed class InvestigationLibraryTests
{
    [Fact]
    [Trait("Category", "Application")]
    [Trait("Speed", "Fast")]
    public void ListScenarios_ReturnsThreeBuiltInScenarios()
    {
        ImmutableArray<ScenarioListing> scenarios = InvestigationLibrary.ListScenarios();

        scenarios.Should().HaveCount(3);
        scenarios.Select(s => s.Id).Should().Equal(ScenarioIds.All);
    }

    [Theory]
    [InlineData(ScenarioIds.RdpPasswordSpray)]
    [InlineData(ScenarioIds.StaleMobileLockouts)]
    [InlineData(ScenarioIds.AdminDiscovery)]
    [Trait("Category", "Application")]
    [Trait("Speed", "Medium")]
    public void Generate_ProducesOrderedDeterministicInvestigationWithValidEvidence(string scenarioId)
    {
        var request = new InvestigationRequest(scenarioId, Seed: 42, Days: 5, Employees: 10);

        Investigation first = InvestigationLibrary.Generate(request, TestContext.Current.CancellationToken);
        Investigation second = InvestigationLibrary.Generate(request, TestContext.Current.CancellationToken);

        first.Records.Should().NotBeEmpty();
        first.Questions.Should().NotBeEmpty();

        for (int i = 1; i < first.Records.Length; i++)
        {
            int timeCompare = string.Compare(first.Records[i - 1].Time, first.Records[i].Time, StringComparison.Ordinal);
            timeCompare.Should().BeLessThanOrEqualTo(0);
            if (timeCompare == 0)
            {
                string.Compare(first.Records[i - 1].Id, first.Records[i].Id, StringComparison.Ordinal).Should().BeLessThanOrEqualTo(0);
            }
        }

        var recordIds = first.Records.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (InvestigationQuestion question in first.Questions)
        {
            question.Answer.Should().NotBeNullOrEmpty();
            foreach (string evidenceId in question.EvidenceRecordIds)
            {
                recordIds.Should().Contain(evidenceId);
            }
        }

        second.Records.Should().HaveCount(first.Records.Length);
        for (int i = 0; i < first.Records.Length; i++)
        {
            second.Records[i].Id.Should().Be(first.Records[i].Id);
            second.Records[i].Time.Should().Be(first.Records[i].Time);
            second.Records[i].Source.Should().Be(first.Records[i].Source);
            second.Records[i].Host.Should().Be(first.Records[i].Host);
            second.Records[i].EventId.Should().Be(first.Records[i].EventId);
            second.Records[i].Fields.Should().Equal(first.Records[i].Fields);
        }
    }

    [Fact]
    [Trait("Category", "Application")]
    [Trait("Speed", "Medium")]
    public void Generate_PopulatesMaliciousRecordIdsAndSteps()
    {
        var sprayRequest = new InvestigationRequest(ScenarioIds.RdpPasswordSpray, Seed: 42, Days: 5, Employees: 10);
        Investigation spray = InvestigationLibrary.Generate(sprayRequest, TestContext.Current.CancellationToken);

        spray.MaliciousRecordIds.Should().NotBeEmpty();
        spray.Steps.Length.Should().BeGreaterThanOrEqualTo(3);

        var sprayRecordIds = spray.Records.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (string maliciousId in spray.MaliciousRecordIds)
        {
            sprayRecordIds.Should().Contain(maliciousId);
        }

        var adminRequest = new InvestigationRequest(ScenarioIds.AdminDiscovery, Seed: 42, Days: 5, Employees: 10);
        Investigation admin = InvestigationLibrary.Generate(adminRequest, TestContext.Current.CancellationToken);

        admin.MaliciousRecordIds.Should().BeEmpty();
    }
}
