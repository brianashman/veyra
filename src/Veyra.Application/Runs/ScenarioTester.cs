using System;
using System.Collections.Immutable;
using System.Threading;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;

namespace Veyra.Application.Runs;

/// <summary>The outcome of one test case of a scenario's matrix.</summary>
/// <param name="Case">The case.</param>
/// <param name="Passed">Whether every expectation was met or reported as not observable, and every detection hit as declared.</param>
/// <param name="Failures">What failed, in plain words.</param>
/// <param name="NotObservable">Expectations the posture cannot observe (informational).</param>
/// <param name="Rejected">Set when the posture was rejected for the scenario (VY3104) or the scenario does not fit the window.</param>
public sealed record ScenarioTestResult(ScenarioTestCase Case, bool Passed, ImmutableArray<string> Failures, ImmutableArray<string> NotObservable, string? Rejected);

/// <summary>Runs a scenario's test matrix (<c>veyra scenario test</c>, SD-AT-03).</summary>
public static class ScenarioTester
{
    /// <summary>Runs every case of the scenario's matrix.</summary>
    /// <param name="scenarioId">The scenario's short name.</param>
    /// <param name="progress">Called after each case.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The results in matrix order.</returns>
    public static ImmutableArray<ScenarioTestResult> Run(string scenarioId, Action<ScenarioTestResult>? progress = null, CancellationToken cancellation = default)
    {
        ImmutableArray<ScenarioTestCase> cases = ScenarioTestMatrix.Cases(BuiltInContent.Model, scenarioId);
        ImmutableArray<ScenarioTestResult>.Builder results = ImmutableArray.CreateBuilder<ScenarioTestResult>();
        foreach (ScenarioTestCase testCase in cases)
        {
            ScenarioTestResult result = RunCase(scenarioId, testCase, cancellation);
            results.Add(result);
            progress?.Invoke(result);
        }

        return results.ToImmutable();
    }

    /// <summary>Runs one case.</summary>
    /// <param name="scenarioId">The scenario's short name.</param>
    /// <param name="testCase">The case.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The result.</returns>
    public static ScenarioTestResult RunCase(string scenarioId, ScenarioTestCase testCase, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        SimInstant start = RunGenerator.HeadquartersTimeZone(BuiltInContent.Model).ToUtc(new DateOnly(2026, 3, 2), TimeOnly.MinValue);
        var spec = new RunSpecification(testCase.Seed, scenarioId, start, testCase.WindowDays, ScenarioTestMatrix.DefaultEmployees(BuiltInContent.Model), 1, testCase.Posture);
        try
        {
            RunSummary summary = RunGenerator.Generate(spec, BuiltInContent.Model, new NullOutput(), cancellation);
            ImmutableArray<string>.Builder failures = ImmutableArray.CreateBuilder<string>();
            ImmutableArray<string>.Builder notObservable = ImmutableArray.CreateBuilder<string>();
            foreach (ExpectationResult e in summary.Scenario.Expectations)
            {
                if (e.Status == ExpectationStatus.NotMet)
                {
                    failures.Add($"expectation {e.Id}: found {e.Count} {e.Source} records, expected {e.Constraint}");
                }
                else if (e.Status == ExpectationStatus.NotObservable)
                {
                    notObservable.Add(e.Id);
                }
            }

            foreach (DetectionResult d in summary.Scenario.Detections)
            {
                if (!d.Passed)
                {
                    failures.Add($"detection {d.Id}: {d.Hits} hits, expected {d.Constraint}");
                }
            }

            return new ScenarioTestResult(testCase, failures.Count == 0, failures.ToImmutable(), notObservable.ToImmutable(), null);
        }
        catch (ScenarioPlanningException ex)
        {
            return new ScenarioTestResult(testCase, false, [], [], ex.Message);
        }
    }

    private sealed class NullOutput : ISimulationOutput
    {
        public void DeclareSink(SinkInfo sink)
        {
        }

        public void Write(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance)
        {
        }

        public void Complete()
        {
        }
    }
}
