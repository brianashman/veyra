using System;
using System.Collections.Immutable;
using Veyra.Content.Catalog;
using Veyra.Core.Scenarios;

namespace Veyra.Application.Runs;

/// <summary>One learner question with its instructor answer and the scenario steps that hold the evidence.</summary>
/// <param name="Id">Question identifier.</param>
/// <param name="Text">Question text shown to learners.</param>
/// <param name="Answer">The expected answer.</param>
/// <param name="EvidenceSteps">Scenario steps whose records support the answer.</param>
public sealed record QuestionItem(string Id, string Text, string Answer, ImmutableArray<string> EvidenceSteps);

/// <summary>Descriptive content of the Phase 1 scenarios: titles, briefings, questions and misconfigurations.</summary>
public static class ScenarioContent
{
    /// <summary>Gets the display title of a scenario.</summary>
    /// <param name="scenarioId">Scenario identifier.</param>
    /// <returns>The title.</returns>
    public static string Title(string scenarioId) => Find(scenarioId)?.Title ?? scenarioId;

    /// <summary>Gets a one-paragraph summary for listings.</summary>
    /// <param name="scenarioId">Scenario identifier.</param>
    /// <returns>The summary.</returns>
    public static string Summary(string scenarioId) => Find(scenarioId)?.Summary ?? string.Empty;

    /// <summary>Gets the learner briefing.</summary>
    /// <param name="summary">The run summary.</param>
    /// <param name="timeZoneName">The organization's local time zone name.</param>
    /// <returns>Markdown text.</returns>
    public static string Briefing(RunSummary summary, string timeZoneName)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return $"""
            # Briefing

            You are a security analyst at **{summary.Organization}**, a small business with about {summary.Specification.Employees} employees
            and the Active Directory domain `{summary.DnsDomain}`. The company runs a domain controller, a remote desktop server that
            employees can reach from home, an edge firewall, and workstations. A network sensor records DNS.

            The telemetry covers {summary.Specification.Days} day(s) starting {summary.Specification.WindowStart} (UTC).
            Business hours are local time in {timeZoneName}. Host clocks are not perfectly synchronized.

            ## Sources

            - `windows.security`, `windows.sysmon`, `windows.terminalservices`, `windows.system` (per host)
            - `dns.zeek` (network sensor)
            - `firewall.pfsense` (edge firewall)

            ## Your task

            Review the logs and answer the questions in `questions.json`. Cite the evidence behind each answer. Some activity in the
            data is unusual but harmless. Decide what is and what is not a problem, and say why.

            All data is synthetic. Addresses are private or reserved documentation ranges, and the organization does not exist.
            """.ReplaceLineEndings("\n");
    }

    /// <summary>Builds the question set from the pack's templates and the scenario's ground-truth facts.</summary>
    /// <param name="summary">The run summary.</param>
    /// <returns>The questions with answers.</returns>
    public static ImmutableArray<QuestionItem> Questions(RunSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ScenarioDescription scenario = Find(summary.Specification.ScenarioId) ?? throw new InvalidOperationException("Unknown scenario: " + summary.Specification.ScenarioId);
        ImmutableArray<QuestionItem>.Builder items = ImmutableArray.CreateBuilder<QuestionItem>();
        foreach (QuestionTemplate template in scenario.Questions)
        {
            string answer = template.Answer;
            foreach (ScenarioFact fact in summary.Facts)
            {
                answer = answer.Replace("{" + fact.Key + "}", fact.Value, StringComparison.Ordinal);
            }

            items.Add(new QuestionItem(template.Id, template.Text, answer, template.EvidenceSteps));
        }

        return items.ToImmutable();
    }

    /// <summary>Gets the misconfigurations the scenario depends on, for the instructor.</summary>
    /// <param name="scenarioId">Scenario identifier.</param>
    /// <returns>Pairs of identifier and description.</returns>
    public static ImmutableArray<(string Id, string Description)> Misconfigurations(string scenarioId)
    {
        ScenarioDescription? scenario = Find(scenarioId);
        ImmutableArray<(string, string)>.Builder items = ImmutableArray.CreateBuilder<(string, string)>();
        if (scenario is not null)
        {
            foreach (string id in scenario.MisconfigurationIds)
            {
                foreach (MisconfigurationKind kind in BuiltInContent.Catalog.Misconfigurations)
                {
                    if (kind.Id == id)
                    {
                        items.Add((kind.Id, kind.Description));
                    }
                }
            }
        }

        return items.ToImmutable();
    }

    private static ScenarioDescription? Find(string scenarioId)
    {
        foreach (ScenarioDescription scenario in BuiltInContent.Catalog.Scenarios)
        {
            if (scenario.Name == scenarioId)
            {
                return scenario;
            }
        }

        return null;
    }
}
