using System;
using System.Collections.Generic;
using Veyra.Core.Validation;

namespace Veyra.Content.Reading;

/// <summary>
/// Validates relative content pack paths against traversal, absolute paths, Windows device names,
/// and allowed character rules.
/// </summary>
public static class ContentPathValidator
{
    /// <summary>
    /// Exact directory prefix permitted in uppercase per content-packs.md §2 layout diagram.
    /// </summary>
    /// <remarks>
    /// Note on specification contradiction (tracked for owner resolution):
    /// content-packs.md §2 line 45 states "lower-case ASCII with '-', '.', and '/' only",
    /// while §2 line 42 uses <c>LICENSES/</c>, §6.1 line 206 uses <c>given-names.en-US.tsv</c>,
    /// and §9 line 346 uses <c>01.mustache</c>.
    /// Phase 0 permits <c>[a-z0-9./-]</c>, the exact <c>LICENSES/</c> root directory prefix,
    /// and BCP-47 <c>ll-RR</c> subtags (two lowercase letters, hyphen, two uppercase letters).
    /// </remarks>
    private const string LicensesDirectoryName = "LICENSES";

    private static readonly string[] _reservedDeviceNames =
    [
        "CON",
        "PRN",
        "AUX",
        "NUL",
        "COM1",
        "COM2",
        "COM3",
        "COM4",
        "COM5",
        "COM6",
        "COM7",
        "COM8",
        "COM9",
        "LPT1",
        "LPT2",
        "LPT3",
        "LPT4",
        "LPT5",
        "LPT6",
        "LPT7",
        "LPT8",
        "LPT9",
    ];

    /// <summary>
    /// Validates a relative content file path and appends any diagnostics to <paramref name="diagnostics"/>.
    /// </summary>
    /// <param name="relativePath">The candidate relative path to validate.</param>
    /// <param name="diagnostics">The list receiving validation diagnostics.</param>
    /// <param name="packId">Optional pack identifier for diagnostic location context.</param>
    /// <returns><see langword="true"/> when the path is valid; otherwise <see langword="false"/>.</returns>
    public static bool ValidateFilePath(
        string? relativePath,
        ICollection<Diagnostic> diagnostics,
        string? packId = null)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        return ValidateCore(relativePath, isDirectory: false, diagnostics, packId);
    }

    /// <summary>
    /// Validates a relative content directory entry path (as encountered in ZIP archives)
    /// and appends any diagnostics to <paramref name="diagnostics"/>.
    /// </summary>
    /// <param name="relativePath">The candidate directory path (typically ending with <c>/</c>).</param>
    /// <param name="diagnostics">The list receiving validation diagnostics.</param>
    /// <param name="packId">Optional pack identifier for diagnostic location context.</param>
    /// <returns><see langword="true"/> when the directory path is valid; otherwise <see langword="false"/>.</returns>
    public static bool ValidateDirectoryPath(
        string? relativePath,
        ICollection<Diagnostic> diagnostics,
        string? packId = null)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        return ValidateCore(relativePath, isDirectory: true, diagnostics, packId);
    }

    /// <summary>
    /// Checks whether a segment conforms to the Phase 0 character rules.
    /// </summary>
    /// <remarks>
    /// Isolated in one method to reflect the pending owner decision on content-packs.md §2
    /// vs §2 layout (<c>LICENSES/</c>), §6.1 (<c>en-US</c>), and §9 (<c>01.mustache</c>).
    /// </remarks>
    private static bool HasAllowedCharacters(string segment, bool isFirstDirectorySegment)
    {
        if (isFirstDirectorySegment && string.Equals(segment, LicensesDirectoryName, StringComparison.Ordinal))
        {
            return true;
        }

        string[] dotParts = segment.Split('.');
        for (int i = 0; i < dotParts.Length; i++)
        {
            string part = dotParts[i];
            if (part.Length == 0)
            {
                // Leading, consecutive, or trailing dots are rejected.
                return false;
            }

            if (IsBcp47LanguageRegionTag(part))
            {
                continue;
            }

            for (int j = 0; j < part.Length; j++)
            {
                char ch = part[j];
                bool isAllowed = (ch >= 'a' && ch <= 'z') ||
                                 (ch >= '0' && ch <= '9') ||
                                 ch == '-';
                if (!isAllowed)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsBcp47LanguageRegionTag(string part)
    {
        return part.Length == 5 &&
               part[0] >= 'a' && part[0] <= 'z' &&
               part[1] >= 'a' && part[1] <= 'z' &&
               part[2] == '-' &&
               part[3] >= 'A' && part[3] <= 'Z' &&
               part[4] >= 'A' && part[4] <= 'Z';
    }

    private static bool IsReservedWindowsDeviceName(string segment)
    {
        int dotIndex = segment.IndexOf('.', StringComparison.Ordinal);
        ReadOnlySpan<char> baseName = dotIndex >= 0
            ? segment.AsSpan(0, dotIndex)
            : segment.AsSpan();

        for (int i = 0; i < _reservedDeviceNames.Length; i++)
        {
            if (baseName.Equals(_reservedDeviceNames[i].AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasWindowsDrivePrefix(string path)
    {
        return path.Length >= 2 &&
               ((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z')) &&
               path[1] == ':';
    }

    private static bool ValidateCore(
        string? relativePath,
        bool isDirectory,
        ICollection<Diagnostic> diagnostics,
        string? packId)
    {
        DiagnosticLocation location = new(Pack: packId, File: relativePath);

        if (string.IsNullOrEmpty(relativePath))
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.PathInvalid,
                DiagnosticSeverity.Error,
                "Content path must not be empty.",
                location,
                "Provide a relative path using forward slashes."));
            return false;
        }

        if (relativePath.Contains('\0', StringComparison.Ordinal))
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.PathInvalid,
                DiagnosticSeverity.Error,
                "Content path must not contain NUL bytes.",
                location,
                "Remove control characters from the path."));
            return false;
        }

        if (relativePath.Contains('\\', StringComparison.Ordinal))
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.PathInvalid,
                DiagnosticSeverity.Error,
                "Content path must use forward slashes ('/'), not backslashes ('\\').",
                location,
                "Replace '\\' with '/'."));
            return false;
        }

        if (relativePath[0] == '/' || HasWindowsDrivePrefix(relativePath))
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.PathAbsolute,
                DiagnosticSeverity.Error,
                $"Content path '{relativePath}' must be relative, not absolute.",
                location,
                "Use a pack-relative path without a leading slash or drive letter."));
            return false;
        }

        string pathToValidate = relativePath;
        if (isDirectory && pathToValidate.EndsWith('/'))
        {
            pathToValidate = pathToValidate[..^1];
        }
        else if (!isDirectory && pathToValidate.EndsWith('/'))
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.PathInvalid,
                DiagnosticSeverity.Error,
                $"Content file path '{relativePath}' must not end with '/'.",
                location,
                "Remove the trailing slash from the file path."));
            return false;
        }

        if (pathToValidate.Length == 0)
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.PathInvalid,
                DiagnosticSeverity.Error,
                "Content path must contain at least one path segment.",
                location,
                "Provide a non-empty relative path."));
            return false;
        }

        string[] segments = pathToValidate.Split('/');
        bool isValid = true;
        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (segment.Length == 0)
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.PathInvalid,
                    DiagnosticSeverity.Error,
                    $"Content path '{relativePath}' contains an empty segment.",
                    location,
                    "Remove duplicate '/' separators."));
                isValid = false;
                continue;
            }

            if (string.Equals(segment, ".", StringComparison.Ordinal) ||
                string.Equals(segment, "..", StringComparison.Ordinal))
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.PathTraversal,
                    DiagnosticSeverity.Error,
                    $"Content path '{relativePath}' contains forbidden traversal segment '{segment}'.",
                    location,
                    "Use normalized relative paths without '.' or '..' segments."));
                isValid = false;
                continue;
            }

            if (IsReservedWindowsDeviceName(segment))
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.PathDeviceName,
                    DiagnosticSeverity.Error,
                    $"Content path '{relativePath}' contains reserved Windows device name '{segment}'.",
                    location,
                    "Rename the file or directory to avoid Windows reserved device names."));
                isValid = false;
                continue;
            }

            bool isFirstDirectorySegment = i == 0 && (isDirectory || segments.Length > 1);
            if (!HasAllowedCharacters(segment, isFirstDirectorySegment))
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.PathInvalid,
                    DiagnosticSeverity.Error,
                    $"Content path segment '{segment}' in '{relativePath}' contains disallowed characters.",
                    location,
                    "Use lower-case ASCII letters, digits, '-', '.', and '/' (or 'LICENSES/' and BCP-47 region tags such as 'en-US')."));
                isValid = false;
            }
        }

        return isValid;
    }
}
