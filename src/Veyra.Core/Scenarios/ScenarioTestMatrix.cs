using System;
using System.Collections.Immutable;
using Veyra.Core.Definitions;

namespace Veyra.Core.Scenarios;

/// <summary>One combination of a scenario's test matrix (scenario DSL §4.1 <c>spec.tests</c>).</summary>
/// <param name="Blueprint">Blueprint content identifier.</param>
/// <param name="Seed">Run seed.</param>
/// <param name="WindowDays">Window length in days.</param>
/// <param name="Posture">Sensor posture identifier.</param>
public sealed record ScenarioTestCase(string Blueprint, ulong Seed, int WindowDays, string Posture);

/// <summary>Expands scenario test matrices.</summary>
public static class ScenarioTestMatrix
{
    /// <summary>Lists every seed and posture combination of a scenario's test matrix.</summary>
    /// <param name="model">The compiled content.</param>
    /// <param name="scenarioId">The scenario's short name.</param>
    /// <returns>The cases in declaration order.</returns>
    public static ImmutableArray<ScenarioTestCase> Cases(ContentModel model, string scenarioId)
    {
        ArgumentNullException.ThrowIfNull(model);
        ScenarioDefinition definition = model.Parts.Scenarios.TryGetValue("veyra.core/" + scenarioId, out ScenarioDefinition? found) ? found : throw new ArgumentException("Unknown scenario: " + scenarioId, nameof(scenarioId));
        ImmutableArray<ScenarioTestCase>.Builder cases = ImmutableArray.CreateBuilder<ScenarioTestCase>();
        foreach (TestDef test in definition.Tests)
        {
            foreach (ulong seed in test.Seeds)
            {
                foreach (string posture in test.Postures)
                {
                    cases.Add(new ScenarioTestCase(test.Blueprint, seed, test.WindowDays, posture));
                }
            }
        }

        return cases.ToImmutable();
    }

    /// <summary>Gets the default employee count of the Phase 1 blueprint.</summary>
    /// <param name="model">The compiled content.</param>
    /// <returns>The default size.</returns>
    public static int DefaultEmployees(ContentModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Parts.Blueprints[RunSpecification.BlueprintContentId].EmployeesDefault;
    }
}
