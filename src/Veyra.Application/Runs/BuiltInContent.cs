using System;
using System.Collections.Immutable;
using System.Linq;
using Veyra.Content.Catalog;
using Veyra.Core.Definitions;
using Veyra.Core.Validation;

namespace Veyra.Application.Runs;

/// <summary>The built-in <c>veyra.core</c> pack, loaded and validated once.</summary>
public static class BuiltInContent
{
    private static readonly Lazy<ContentCatalog> _catalog = new(Load);

    /// <summary>Gets the validated catalog. Throws when the embedded pack is invalid, which is a build defect.</summary>
    public static ContentCatalog Catalog => _catalog.Value;

    /// <summary>Gets the compiled model the generator draws from.</summary>
    public static ContentModel Model => _catalog.Value.Model;

    /// <summary>Loads the embedded pack and returns every diagnostic (for <c>content validate</c>).</summary>
    /// <returns>The load result.</returns>
    public static ContentLoadResult Validate() => ContentLoader.Load(new EmbeddedContentSource(), "builtin");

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
