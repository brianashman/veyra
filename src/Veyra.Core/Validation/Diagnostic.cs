using System.Globalization;

namespace Veyra.Core.Validation;

/// <summary>
/// A structured diagnostic reported by parsing, validation, generation, or execution.
/// </summary>
/// <param name="Code">Stable diagnostic code in the form <c>VYxxxx</c>.</param>
/// <param name="Severity">Severity level of the diagnostic.</param>
/// <param name="Message">Human-readable description of the diagnostic.</param>
/// <param name="Location">Optional source location.</param>
/// <param name="Hint">Optional actionable remediation hint.</param>
public sealed record Diagnostic(
    string Code,
    DiagnosticSeverity Severity,
    string Message,
    DiagnosticLocation? Location = null,
    string? Hint = null)
{
    /// <summary>Creates an informational diagnostic.</summary>
    public static Diagnostic Info(string code, string message, DiagnosticLocation? location = null, string? hint = null)
    {
        return new Diagnostic(code, DiagnosticSeverity.Info, message, location, hint);
    }

    /// <summary>Creates a warning diagnostic.</summary>
    public static Diagnostic Warning(string code, string message, DiagnosticLocation? location = null, string? hint = null)
    {
        return new Diagnostic(code, DiagnosticSeverity.Warning, message, location, hint);
    }

    /// <summary>Creates an error diagnostic.</summary>
    public static Diagnostic Error(string code, string message, DiagnosticLocation? location = null, string? hint = null)
    {
        return new Diagnostic(code, DiagnosticSeverity.Error, message, location, hint);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        string severityText = Severity switch
        {
            DiagnosticSeverity.Info => "info",
            DiagnosticSeverity.Warning => "warning",
            DiagnosticSeverity.Error => "error",
            _ => "unknown",
        };

        return Location.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"{severityText} {Code} at {Location.Value}: {Message}")
            : string.Create(CultureInfo.InvariantCulture, $"{severityText} {Code}: {Message}");
    }
}
