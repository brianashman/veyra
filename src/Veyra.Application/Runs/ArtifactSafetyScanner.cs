using System;
using System.Collections.Generic;
using Veyra.Content.Safety;
using Veyra.Core.Validation;

namespace Veyra.Application.Runs;

/// <summary>
/// Runs the safety lint (VY15xx, artifact stage) over the values of generated records. Values that cannot carry an address, name or secret
/// (identifiers made only of hex digits and punctuation) are skipped, and each distinct value is scanned once, so the cost follows the variety of
/// the data, not its volume.
/// </summary>
internal sealed class ArtifactSafetyScanner
{
    private const int MaxRemembered = 100_000;
    private const int MaxReported = 20;

    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly List<Diagnostic> _diagnostics = [];

    public long Violations { get; private set; }

    public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    public void Observe(string? value, global::Veyra.Core.Primitives.RecordId recordId)
    {
        if (string.IsNullOrEmpty(value) || value.Length < 4 || IsStructural(value) || !Remember(value))
        {
            return;
        }

        foreach (Diagnostic diagnostic in SafetyLint.Scan(value, LintStage.Artifact, new DiagnosticLocation(File: recordId.ToString()), brandRules: false))
        {
            Violations++;
            if (_diagnostics.Count < MaxReported)
            {
                _diagnostics.Add(diagnostic);
            }
        }
    }

    private bool Remember(string value)
    {
        if (_seen.Count >= MaxRemembered)
        {
            _seen.Clear();
        }

        return _seen.Add(value);
    }

    private static bool IsStructural(string value)
    {
        foreach (char c in value)
        {
            if (!(char.IsAsciiHexDigit(c) || c is '-' or '{' or '}' or 'x' or 'X' or ':'))
            {
                return false;
            }
        }

        // Hex numbers, GUIDs, ids. A value with ':' only is still scanned when it looks like an IPv6 address (it has '::' or eight groups).
        return !(value.Contains("::", StringComparison.Ordinal) || value.Split(':').Length == 8);
    }
}
