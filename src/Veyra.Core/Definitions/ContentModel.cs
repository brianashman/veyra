using System.Collections.Immutable;
using Veyra.Core.Scenarios;
using Veyra.Core.Text;

namespace Veyra.Core.Definitions;

/// <summary>Summary metadata for a scenario available in a content pack.</summary>
/// <param name="Id">Scenario identifier without the <c>veyra.core/</c> prefix.</param>
/// <param name="Title">Scenario title.</param>
/// <param name="Difficulty">Base scenario difficulty.</param>
public sealed record ScenarioListing(string Id, string Title, int Difficulty);

/// <summary>The compiled parts of a content pack. Produced by the content compiler; consumed by the generator.</summary>
internal sealed record ContentModelParts
{
    public ImmutableDictionary<string, TimeZoneEntry> TimeZones { get; init; } = ImmutableDictionary<string, TimeZoneEntry>.Empty;

    public ImmutableDictionary<string, HolidayCalendar> Holidays { get; init; } = ImmutableDictionary<string, HolidayCalendar>.Empty;

    public ImmutableDictionary<string, OsBuildCatalog> OsCatalogs { get; init; } = ImmutableDictionary<string, OsBuildCatalog>.Empty;

    public ImmutableDictionary<string, AttackCatalog> AttackCatalogs { get; init; } = ImmutableDictionary<string, AttackCatalog>.Empty;

    public ImmutableDictionary<string, ActivityProfile> ActivityProfiles { get; init; } = ImmutableDictionary<string, ActivityProfile>.Empty;

    public ImmutableDictionary<string, Grammar> Grammars { get; init; } = ImmutableDictionary<string, Grammar>.Empty;

    public ImmutableDictionary<string, TemplateSet> TemplateSets { get; init; } = ImmutableDictionary<string, TemplateSet>.Empty;

    public ImmutableDictionary<string, SensorProfile> SensorProfiles { get; init; } = ImmutableDictionary<string, SensorProfile>.Empty;

    public ImmutableDictionary<string, SensorPosture> SensorPostures { get; init; } = ImmutableDictionary<string, SensorPosture>.Empty;

    public ImmutableDictionary<string, PlatformProfile> PlatformProfiles { get; init; } = ImmutableDictionary<string, PlatformProfile>.Empty;

    public ImmutableDictionary<string, BehaviorProfile> BehaviorProfiles { get; init; } = ImmutableDictionary<string, BehaviorProfile>.Empty;

    public ImmutableDictionary<string, EnvironmentBlueprint> Blueprints { get; init; } = ImmutableDictionary<string, EnvironmentBlueprint>.Empty;

    public ImmutableDictionary<string, ScenarioDefinition> Scenarios { get; init; } = ImmutableDictionary<string, ScenarioDefinition>.Empty;

    public DatasetTables Datasets { get; init; } = new(ImmutableDictionary<string, Randomness.WeightedTable>.Empty, ImmutableDictionary<string, ImmutableArray<string>>.Empty);
}

/// <summary>The compiled, immutable content a run draws from: blueprints, behaviors, platform and sensor profiles, catalogs, datasets, templates.</summary>
public sealed class ContentModel
{
    internal ContentModel(string packId, string packVersion, string packDigest, ContentModelParts parts)
    {
        PackId = packId;
        PackVersion = packVersion;
        PackDigest = packDigest;
        Parts = parts;
    }

    /// <summary>Gets the identifier of the pack the model was compiled from.</summary>
    public string PackId { get; }

    /// <summary>Gets the pack version.</summary>
    public string PackVersion { get; }

    /// <summary>Gets the pack digest.</summary>
    public string PackDigest { get; }

    internal ContentModelParts Parts { get; }

    /// <summary>Returns whether the platform's lineage rules permit a process of one image to start a process of another (COR-023).</summary>
    /// <param name="platformId">The platform profile identifier, for example <c>veyra.core/windows</c>.</param>
    /// <param name="parentImagePath">Full path of the parent image.</param>
    /// <param name="childImagePath">Full path of the child image.</param>
    /// <returns>True when the pair is allowed; false when either image is unknown to the platform or the pair is not in the rules.</returns>
    public bool AllowsLineage(string platformId, string parentImagePath, string childImagePath)
    {
        if (!Parts.PlatformProfiles.TryGetValue(platformId, out PlatformProfile? platform))
        {
            return false;
        }

        string? parent = null;
        string? child = null;
        foreach (ImageSpec image in platform.Images)
        {
            if (string.Equals(image.Path, parentImagePath, System.StringComparison.OrdinalIgnoreCase))
            {
                parent = image.Key;
            }

            if (string.Equals(image.Path, childImagePath, System.StringComparison.OrdinalIgnoreCase))
            {
                child = image.Key;
            }
        }

        if (parent is null || child is null)
        {
            return false;
        }

        foreach (LineageRule rule in platform.Lineage)
        {
            if (rule.Parent == parent && System.Linq.Enumerable.Contains(rule.Children, child))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Lists the scenarios present in this model: built-ins in <see cref="ScenarioIds.All"/> order, then any other <c>veyra.core/</c> scenarios sorted by id.</summary>
    /// <returns>The available scenario listings.</returns>
    public ImmutableArray<ScenarioListing> ListScenarios()
    {
        const string Prefix = "veyra.core/";
        ImmutableArray<ScenarioListing>.Builder result = ImmutableArray.CreateBuilder<ScenarioListing>();
        var included = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);

        foreach (string id in ScenarioIds.All)
        {
            if (Parts.Scenarios.TryGetValue(Prefix + id, out ScenarioDefinition? scenario))
            {
                result.Add(new ScenarioListing(id, scenario.Title, scenario.DifficultyBase));
                included.Add(id);
            }
        }

        var extraIds = new System.Collections.Generic.List<string>();
        foreach (string key in Parts.Scenarios.Keys)
        {
            if (key.StartsWith(Prefix, System.StringComparison.Ordinal))
            {
                string id = key[Prefix.Length..];
                if (included.Add(id))
                {
                    extraIds.Add(id);
                }
            }
        }

        extraIds.Sort(System.StringComparer.Ordinal);
        foreach (string id in extraIds)
        {
            ScenarioDefinition scenario = Parts.Scenarios[Prefix + id];
            result.Add(new ScenarioListing(id, scenario.Title, scenario.DifficultyBase));
        }

        return result.ToImmutable();
    }

    /// <summary>Renders a template of a template set with a context of strings, numbers, lists and nested maps.</summary>
    /// <param name="templateSetId">The template set identifier, for example <c>veyra.core/run-documents</c>.</param>
    /// <param name="templateId">The template identifier inside the set.</param>
    /// <param name="context">Values by name; lists are <see cref="System.Collections.Generic.IReadOnlyList{T}"/> of maps.</param>
    /// <returns>The rendered text.</returns>
    public string RenderTemplate(string templateSetId, string templateId, System.Collections.Generic.IReadOnlyDictionary<string, object?> context)
    {
        System.ArgumentNullException.ThrowIfNull(context);
        return Parts.TemplateSets.TryGetValue(templateSetId, out TemplateSet? set) ? set.Render(templateId, context) : throw new System.ArgumentException("Unknown template set: " + templateSetId, nameof(templateSetId));
    }
}
