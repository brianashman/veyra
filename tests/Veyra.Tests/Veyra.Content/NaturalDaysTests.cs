using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

/// <summary>Natural days are opt-in: they add habits without breaking any scenario, and stay repeatable.</summary>
public sealed class NaturalDaysTests
{
    private static (RunSummary Summary, RecordingOutput Output) Run(string scenario, ulong seed, bool natural)
    {
        var output = new RecordingOutput();
        var spec = new RunSpecification(seed, scenario, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 7, 15, 1) { NaturalDays = natural };
        return (RunGenerator.Generate(spec, BuiltInContent.Model, output, TestContext.Current.CancellationToken), output);
    }

    [Theory]
    [InlineData(ScenarioIds.RdpPasswordSpray)]
    [InlineData(ScenarioIds.StaleMobileLockouts)]
    [InlineData(ScenarioIds.AdminDiscovery)]
    public void Every_Question_Still_Has_An_Answer(string scenario)
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            ScenarioReport report = Run(scenario, seed, natural: true).Summary.Scenario;
            foreach (QuestionReport question in report.Questions)
            {
                report.Answers.Should().Contain(a => a.Ref == question.Ref && !string.IsNullOrWhiteSpace(a.Value), question.Id);
            }
        }
    }

    [Fact]
    public void They_Change_The_Records_Repeatably_And_Only_When_Asked()
    {
        static string[] Ids(bool natural) => [.. Run(ScenarioIds.RdpPasswordSpray, 7, natural).Output.All.Select(r => $"{r.Record.Id}")];

        string[] plain = Ids(false);
        string[] first = Ids(true);
        first.Should().Equal(Ids(true));
        first.Should().NotEqual(plain);
    }
}
