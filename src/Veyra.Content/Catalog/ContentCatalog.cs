using System.Collections.Generic;
using System.Collections.Immutable;
using Veyra.Core.Definitions;
using Veyra.Core.Validation;

namespace Veyra.Content.Catalog;

/// <summary>A loaded dataset: typed columns, rows in file order, and weights.</summary>
/// <param name="Id">Content identifier, for example <c>veyra.core/given-names.en-US</c>.</param>
/// <param name="Columns">Column names in file order.</param>
/// <param name="Rows">Cell text per row, in file order (never re-sorted).</param>
/// <param name="Weights">Row weights; all ones when the dataset has no weight column.</param>
public sealed record ContentDataset(string Id, ImmutableArray<string> Columns, ImmutableArray<ImmutableArray<string>> Rows, ImmutableArray<double> Weights)
{
    /// <summary>Gets the first column of every row.</summary>
    public ImmutableArray<string> Values
    {
        get
        {
            ImmutableArray<string>.Builder builder = ImmutableArray.CreateBuilder<string>(Rows.Length);
            foreach (ImmutableArray<string> row in Rows)
            {
                builder.Add(row[0]);
            }

            return builder.MoveToImmutable();
        }
    }
}

/// <summary>A misconfiguration kind (<c>MisconfigurationCatalog</c> entry).</summary>
/// <param name="Id">Entry identifier.</param>
/// <param name="Severity">Severity word.</param>
/// <param name="Description">What is misconfigured.</param>
/// <param name="Evidence">Where it shows in telemetry.</param>
/// <param name="Remediation">How to fix it.</param>
public sealed record MisconfigurationKind(string Id, string Severity, string Description, string Evidence, string Remediation);

/// <summary>A tunable of a scenario.</summary>
/// <param name="Name">Parameter name.</param>
/// <param name="Type"><c>integer</c> or <c>boolean</c>.</param>
/// <param name="Default">Default value (1 or 0 for booleans).</param>
/// <param name="Min">Lowest allowed value, or null.</param>
/// <param name="Max">Highest allowed value, or null.</param>
/// <param name="Description">What the parameter changes.</param>
public sealed record ScenarioParameterInfo(string Name, string Type, double Default, double? Min, double? Max, string Description);

/// <summary>A scenario as listed by the catalog.</summary>
/// <param name="Id">Content identifier.</param>
/// <param name="Name">Short name (the identifier without the pack).</param>
/// <param name="Title">Display title.</param>
/// <param name="Summary">Summary.</param>
/// <param name="Family">Scenario family.</param>
/// <param name="Difficulty">Base difficulty, 1 to 5.</param>
/// <param name="Tags">Tags.</param>
/// <param name="Blueprints">Compatible blueprints.</param>
/// <param name="SupportedPostures">Supported sensor postures.</param>
/// <param name="RecommendedPosture">Recommended posture.</param>
/// <param name="Parameters">Tunable parameters.</param>
/// <param name="QuestionCount">Number of questions.</param>
/// <param name="TestCases">Number of seed and posture combinations in the test matrix.</param>
/// <param name="Objectives">Learning objectives.</param>
/// <param name="Briefing">Learner-visible briefing text (as authored; it contains no ground truth).</param>
/// <param name="Background">Instructor-only background text (as authored, with template placeholders).</param>
public sealed record ScenarioDescription(string Id, string Name, string Title, string Summary, string Family, int Difficulty, ImmutableArray<string> Tags, ImmutableArray<string> Blueprints, ImmutableArray<string> SupportedPostures, string RecommendedPosture, ImmutableArray<ScenarioParameterInfo> Parameters, int QuestionCount, int TestCases, ImmutableArray<string> Objectives, string Briefing, string Background);

/// <summary>An immutable, validated, compiled content pack.</summary>
/// <param name="PackId">Pack identifier.</param>
/// <param name="Version">Pack version.</param>
/// <param name="Title">Pack title.</param>
/// <param name="Digest">Pack digest (<c>sha256:</c> and hex).</param>
/// <param name="Source">Where the pack came from (<c>builtin</c>, <c>user</c>, <c>cli</c>).</param>
/// <param name="Datasets">Datasets by content identifier.</param>
/// <param name="Misconfigurations">Misconfiguration catalog.</param>
/// <param name="Scenarios">Scenario descriptions in identifier order.</param>
/// <param name="Model">The compiled model the generator draws from.</param>
public sealed record ContentCatalog(
    string PackId,
    string Version,
    string Title,
    string Digest,
    string Source,
    IReadOnlyDictionary<string, ContentDataset> Datasets,
    ImmutableArray<MisconfigurationKind> Misconfigurations,
    ImmutableArray<ScenarioDescription> Scenarios,
    ContentModel Model);

/// <summary>The outcome of loading a pack: the catalog (null when any error occurred) and all diagnostics.</summary>
/// <param name="Catalog">The catalog, or null.</param>
/// <param name="Diagnostics">All diagnostics.</param>
public sealed record ContentLoadResult(ContentCatalog? Catalog, ImmutableArray<Diagnostic> Diagnostics);
