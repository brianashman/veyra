using System.Collections.Generic;
using Veyra.Core.Validation;

namespace Veyra.Content.Yaml;

/// <summary>
/// Result returned by <see cref="RestrictedYamlParser"/>.
/// </summary>
/// <param name="Root">The parsed document root when parsing succeeded without errors; otherwise <see langword="null"/>.</param>
/// <param name="Diagnostics">All diagnostics emitted while reading and parsing.</param>
/// <param name="NodeCount">Total YAML nodes visited during parsing.</param>
/// <param name="MaxDepthObserved">Maximum container nesting depth observed during parsing.</param>
public sealed record YamlParseResult(
    YamlValue? Root,
    IReadOnlyList<Diagnostic> Diagnostics,
    int NodeCount,
    int MaxDepthObserved)
{
    /// <summary>Gets a value indicating whether parsing succeeded with no error diagnostics.</summary>
    public bool IsSuccess => Root is not null && !HasErrors;

    /// <summary>Gets a value indicating whether any error diagnostic was emitted.</summary>
    public bool HasErrors
    {
        get
        {
            for (int i = 0; i < Diagnostics.Count; i++)
            {
                if (Diagnostics[i].Severity == DiagnosticSeverity.Error)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
