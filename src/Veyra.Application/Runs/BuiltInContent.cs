using System;
using System.Collections.Immutable;
using System.Linq;
using Veyra.Content.Catalog;
using Veyra.Core.Environment;
using Veyra.Core.Randomness;
using Veyra.Core.Validation;

namespace Veyra.Application.Runs;

/// <summary>The built-in <c>veyra.core</c> pack, loaded and validated once, and the Core tables compiled from it.</summary>
public static class BuiltInContent
{
    private static readonly Lazy<ContentCatalog> _catalog = new(Load);
    private static readonly Lazy<WorldDatasets> _datasets = new(() => Compile(_catalog.Value));

    /// <summary>Gets the validated catalog. Throws when the embedded pack is invalid, which is a build defect.</summary>
    public static ContentCatalog Catalog => _catalog.Value;

    /// <summary>Gets the tables Core draws from.</summary>
    public static WorldDatasets Datasets => _datasets.Value;

    /// <summary>Loads the embedded pack and returns every diagnostic (for <c>content validate</c>).</summary>
    /// <returns>The load result.</returns>
    public static ContentLoadResult Validate() => ContentLoader.Load(new EmbeddedContentSource(), "builtin");

    /// <summary>Compiles a catalog into the tables Core uses.</summary>
    /// <param name="catalog">A validated catalog that contains the Phase 1 datasets.</param>
    /// <returns>The tables.</returns>
    public static WorldDatasets Compile(ContentCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        WeightedTable Table(string name)
        {
            ContentDataset dataset = Get(catalog, name);
            return new WeightedTable(dataset.Values, dataset.Weights);
        }

        return new WorldDatasets(
            Table("given-names.en-US"),
            Table("surnames.en-US"),
            Table("organization-prefixes"),
            Table("organization-suffixes"),
            Table("departments.small-business"),
            Table("job-titles.small-business"),
            Get(catalog, "internet-destinations").Values,
            Get(catalog, "platform-endpoints").Values,
            Get(catalog, "spray-account-names").Values);
    }

    private static ContentDataset Get(ContentCatalog catalog, string name)
        => catalog.Datasets.TryGetValue(catalog.PackId + "/" + name, out ContentDataset? dataset)
            ? dataset
            : throw new InvalidOperationException("The pack has no dataset " + name);

    private static ContentCatalog Load()
    {
        ContentLoadResult result = Validate();
        if (result.Catalog is null)
        {
            ImmutableArray<string> errors = [.. result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString())];
            throw new InvalidOperationException("The built-in content pack is invalid: " + string.Join("; ", errors));
        }

        return result.Catalog;
    }
}
