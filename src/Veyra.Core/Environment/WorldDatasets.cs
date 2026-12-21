using System.Collections.Immutable;
using Veyra.Core.Randomness;

namespace Veyra.Core.Environment;

/// <summary>The curated tables the small-business generator and scenarios draw from. Loaded from content packs; Core holds no data of its own.</summary>
/// <param name="GivenNames">Given names with frequency weights.</param>
/// <param name="Surnames">Surnames with frequency weights.</param>
/// <param name="OrganizationPrefixes">First words of fictional organization names.</param>
/// <param name="OrganizationSuffixes">Business descriptors that complete an organization name.</param>
/// <param name="Departments">Department names.</param>
/// <param name="JobTitles">Job titles.</param>
/// <param name="InternetDestinations">Fictional public names employees browse (under <c>.example</c>).</param>
/// <param name="PlatformEndpoints">Platform-intrinsic names that Windows contacts on its own (real names, synthetic addresses).</param>
/// <param name="SprayAccountNames">Generic account names an adversary guesses that do not exist in the organization.</param>
public sealed record WorldDatasets(
    WeightedTable GivenNames,
    WeightedTable Surnames,
    WeightedTable OrganizationPrefixes,
    WeightedTable OrganizationSuffixes,
    WeightedTable Departments,
    WeightedTable JobTitles,
    ImmutableArray<string> InternetDestinations,
    ImmutableArray<string> PlatformEndpoints,
    ImmutableArray<string> SprayAccountNames);
