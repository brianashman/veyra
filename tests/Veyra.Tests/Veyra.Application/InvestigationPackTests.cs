using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Investigations;
using Veyra.Core.Definitions;
using Veyra.Core.Scenarios;
using Xunit;

namespace Veyra.Tests.Application;

public sealed class InvestigationPackTests
{
    [Fact]
    [Trait("Category", "Application")]
    [Trait("Speed", "Medium")]
    public void Load_EmptyFolder_ListsBuiltInsAndMatchesInvestigationLibrary()
    {
        string tempFolder = CreateTempFolder();
        try
        {
            var pack = InvestigationPack.Load(tempFolder);
            ImmutableArray<ScenarioListing> scenarios = pack.ListScenarios();

            scenarios.Should().HaveCount(3);
            scenarios.Select(s => s.Id).Should().Equal(ScenarioIds.All);

            foreach (string scenarioId in ScenarioIds.All)
            {
                var request = new InvestigationRequest(scenarioId, Seed: 42, Days: 5, Employees: 10);
                Investigation expected = InvestigationLibrary.Generate(request, TestContext.Current.CancellationToken);
                Investigation actual = pack.Generate(request, TestContext.Current.CancellationToken);

                actual.Records.Should().HaveCount(expected.Records.Length);
                for (int i = 0; i < expected.Records.Length; i++)
                {
                    actual.Records[i].Id.Should().Be(expected.Records[i].Id);
                    actual.Records[i].Time.Should().Be(expected.Records[i].Time);
                    actual.Records[i].Source.Should().Be(expected.Records[i].Source);
                    actual.Records[i].Host.Should().Be(expected.Records[i].Host);
                    actual.Records[i].EventId.Should().Be(expected.Records[i].EventId);
                    actual.Records[i].Fields.Should().Equal(expected.Records[i].Fields);
                }
            }
        }
        finally
        {
            Directory.Delete(tempFolder, recursive: true);
        }
    }

    [Fact]
    [Trait("Category", "Application")]
    [Trait("Speed", "Fast")]
    public void Load_MissingFolder_ThrowsDirectoryNotFoundException()
    {
        string missingFolder = Path.Combine(Path.GetTempPath(), "veyra-missing-" + Guid.NewGuid().ToString("N"));

        Action act = () => InvestigationPack.Load(missingFolder);

        act.Should().Throw<DirectoryNotFoundException>();
    }

    [Fact]
    [Trait("Category", "Application")]
    [Trait("Speed", "Fast")]
    public void Load_BrokenScenarioYaml_ThrowsInvalidOperationExceptionNamingFile()
    {
        string tempFolder = CreateTempFolder();
        try
        {
            string scenarioDir = Path.Combine(tempFolder, "broken-scenario");
            Directory.CreateDirectory(scenarioDir);
            File.WriteAllText(Path.Combine(scenarioDir, "scenario.yaml"), "not: [valid: yaml");

            Action act = () => InvestigationPack.Load(tempFolder);

            act.Should().Throw<InvalidOperationException>().WithMessage("*scenario.yaml*");
        }
        finally
        {
            Directory.Delete(tempFolder, recursive: true);
        }
    }

    [Fact]
    [Trait("Category", "Application")]
    [Trait("Speed", "Medium")]
    public void Load_ExamplesScenarios_ListsFourScenariosAndGeneratesAfterHoursMaintenance()
    {
        string repoRoot = FindRepoRoot();
        string examplesFolder = Path.Combine(repoRoot, "examples", "scenarios");

        var pack = InvestigationPack.Load(examplesFolder);
        ImmutableArray<ScenarioListing> scenarios = pack.ListScenarios();

        scenarios.Should().HaveCount(4);
        scenarios.Select(s => s.Id).Should().Contain("after-hours-maintenance");

        var request = new InvestigationRequest("after-hours-maintenance", Seed: 42, Days: 5, Employees: 10);
        Investigation investigation = pack.Generate(request, TestContext.Current.CancellationToken);

        investigation.Records.Should().NotBeEmpty();
        var recordIds = investigation.Records.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (InvestigationQuestion question in investigation.Questions)
        {
            foreach (string evidenceId in question.EvidenceRecordIds)
            {
                recordIds.Should().Contain(evidenceId);
            }
        }
    }

    private static string FindRepoRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory, "Directory.Build.props")))
            {
                return directory;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
    }

    private static string CreateTempFolder()
    {
        string path = Path.Combine(Path.GetTempPath(), "veyra-pack-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
