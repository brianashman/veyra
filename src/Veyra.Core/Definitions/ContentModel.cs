using System.Collections.Immutable;
using Veyra.Core.Text;

namespace Veyra.Core.Definitions;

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
}
