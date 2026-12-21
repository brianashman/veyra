namespace Veyra.Core.Validation;

/// <summary>Severity level of a diagnostic message.</summary>
public enum DiagnosticSeverity
{
    /// <summary>Informational message; does not indicate failure.</summary>
    Info,

    /// <summary>Non-fatal warning; execution can proceed.</summary>
    Warning,

    /// <summary>Fatal error; the operation or validation failed.</summary>
    Error,
}
