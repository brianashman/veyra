using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace Veyra.Tests.TestInfrastructure;

/// <summary>
/// Configuration controlling snapshot acceptance and diff bounds.
/// </summary>
public sealed record SnapshotOptions(
    bool AcceptSnapshots,
    bool IsCi,
    int MaxDiffLines = SnapshotVerifier.DefaultMaxDiffLines,
    int MaxDiffChars = SnapshotVerifier.DefaultMaxDiffChars)
{
    /// <summary>
    /// Gets a value indicating whether missing or mismatched baselines may be accepted.
    /// Acceptance is allowed only when VEYRA_ACCEPT_SNAPSHOTS=1 and CI is not true.
    /// </summary>
    public bool CanAccept => AcceptSnapshots && !IsCi;

    /// <summary>
    /// Reads snapshot options from the current process environment.
    /// </summary>
    public static SnapshotOptions FromEnvironment()
    {
        string? acceptRaw = Environment.GetEnvironmentVariable(SnapshotVerifier.AcceptSnapshotsEnvVar);
        string? ciRaw = Environment.GetEnvironmentVariable(SnapshotVerifier.CiEnvVar);

        bool accept = string.Equals(acceptRaw, "1", StringComparison.Ordinal);
        bool isCi = string.Equals(ciRaw, "true", StringComparison.OrdinalIgnoreCase);

        return new SnapshotOptions(accept, isCi);
    }
}

/// <summary>
/// Thrown when a snapshot baseline is missing or does not match the received output.
/// </summary>
public sealed class SnapshotMismatchException : Exception
{
    public SnapshotMismatchException()
    {
    }

    public SnapshotMismatchException(string message)
        : base(message)
    {
    }

    public SnapshotMismatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public SnapshotMismatchException(
        string message,
        string verifiedPath,
        string receivedPath,
        string? diff)
        : base(message)
    {
        VerifiedPath = verifiedPath;
        ReceivedPath = receivedPath;
        Diff = diff;
    }

    public string? VerifiedPath { get; }

    public string? ReceivedPath { get; }

    public string? Diff { get; }
}

/// <summary>
/// In-house byte-exact snapshot verifier (OD-DEP-1 default; zero third-party packages).
/// Baselines are stored next to test files as &lt;TestName&gt;.verified.&lt;ext&gt; (LF) or
/// &lt;TestName&gt;.verified.crlf.&lt;ext&gt; (exact CRLF).
/// </summary>
public static class SnapshotVerifier
{
    public const string AcceptSnapshotsEnvVar = "VEYRA_ACCEPT_SNAPSHOTS";
    public const string CiEnvVar = "CI";
    public const int DefaultMaxDiffLines = 40;
    public const int DefaultMaxDiffChars = 4096;

    private const int ContextLines = 2;
    private const int MaxLcsCells = 2_000_000;
    private const int HexDumpWindowBytes = 32;

    private static readonly UTF8Encoding _utf8NoBomStrict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly char[] _pathSeparators = ['/', '\\'];

    /// <summary>
    /// Maps a caller file path to the real source tree. CI builds use deterministic path mapping (<c>/_/</c> is the repository root).
    /// </summary>
    private static string ResolveSourcePath(string sourceFilePath)
    {
        string normalized = sourceFilePath.Replace('\\', '/');
        if (!normalized.StartsWith("/_/", StringComparison.Ordinal))
        {
            return sourceFilePath;
        }

        string? current = AppContext.BaseDirectory;
        while (current is not null && !File.Exists(Path.Combine(current, "Veyra.slnx")))
        {
            current = Path.GetDirectoryName(current);
        }

        return current is null ? sourceFilePath : Path.Combine(current, normalized[3..].Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// Verifies UTF-8 text output byte-for-byte against a baseline file next to the calling test file.
    /// Non-CRLF snapshots must use LF line endings.
    /// </summary>
    public static void Verify(
        string actual,
        string extension = "txt",
        string? variant = null,
        bool exactCrlf = false,
        SnapshotOptions? options = null,
        [CallerFilePath] string sourceFilePath = "",
        [CallerMemberName] string testName = "")
    {
        ArgumentNullException.ThrowIfNull(actual);

        if (string.IsNullOrEmpty(sourceFilePath))
        {
            throw new ArgumentException("Source file path must not be empty.", nameof(sourceFilePath));
        }

        string? directory = Path.GetDirectoryName(ResolveSourcePath(sourceFilePath));
        if (string.IsNullOrEmpty(directory))
        {
            throw new ArgumentException($"Could not determine directory for '{sourceFilePath}'.", nameof(sourceFilePath));
        }

        VerifyAtDirectory(directory, testName, actual, extension, variant, exactCrlf, options);
    }

    /// <summary>
    /// Verifies raw bytes against a baseline file next to the calling test file.
    /// </summary>
    public static void VerifyBytes(
        ReadOnlySpan<byte> actual,
        string extension = "bin",
        string? variant = null,
        bool exactCrlf = false,
        SnapshotOptions? options = null,
        [CallerFilePath] string sourceFilePath = "",
        [CallerMemberName] string testName = "")
    {
        if (string.IsNullOrEmpty(sourceFilePath))
        {
            throw new ArgumentException("Source file path must not be empty.", nameof(sourceFilePath));
        }

        string? directory = Path.GetDirectoryName(ResolveSourcePath(sourceFilePath));
        if (string.IsNullOrEmpty(directory))
        {
            throw new ArgumentException($"Could not determine directory for '{sourceFilePath}'.", nameof(sourceFilePath));
        }

        VerifyBytesAtDirectory(directory, testName, actual, extension, variant, exactCrlf, options);
    }

    /// <summary>
    /// Verifies UTF-8 text output byte-for-byte against a baseline file in the specified directory.
    /// </summary>
    public static void VerifyAtDirectory(
        string directory,
        string testName,
        string actual,
        string extension = "txt",
        string? variant = null,
        bool exactCrlf = false,
        SnapshotOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(actual);

        byte[] actualBytes = _utf8NoBomStrict.GetBytes(actual);
        VerifyCore(directory, testName, actualBytes, isText: true, extension, variant, exactCrlf, options);
    }

    /// <summary>
    /// Verifies raw bytes against a baseline file in the specified directory.
    /// </summary>
    public static void VerifyBytesAtDirectory(
        string directory,
        string testName,
        ReadOnlySpan<byte> actual,
        string extension = "bin",
        string? variant = null,
        bool exactCrlf = false,
        SnapshotOptions? options = null)
    {
        VerifyCore(directory, testName, actual.ToArray(), isText: false, extension, variant, exactCrlf, options);
    }

    /// <summary>
    /// Computes the verified and received file paths for a snapshot.
    /// </summary>
    public static (string VerifiedPath, string ReceivedPath) GetPaths(
        string directory,
        string testName,
        string extension,
        string? variant = null,
        bool exactCrlf = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ValidateNameSegment(testName, nameof(testName));
        ValidateNameSegment(extension, nameof(extension));

        if (variant is not null)
        {
            ValidateNameSegment(variant, nameof(variant));
        }

        string normalizedExtension = extension.TrimStart('.');
        if (normalizedExtension.Length == 0)
        {
            throw new ArgumentException("Snapshot extension must not be empty.", nameof(extension));
        }

        string baseName = string.IsNullOrEmpty(variant)
            ? testName
            : $"{testName}.{variant}";

        string lineEndingSegment = exactCrlf ? "crlf." : string.Empty;
        string verifiedFileName = $"{baseName}.verified.{lineEndingSegment}{normalizedExtension}";
        string receivedFileName = $"{baseName}.received.{lineEndingSegment}{normalizedExtension}";

        return (Path.Combine(directory, verifiedFileName), Path.Combine(directory, receivedFileName));
    }

    private static void VerifyCore(
        string directory,
        string testName,
        byte[] actualBytes,
        bool isText,
        string extension,
        string? variant,
        bool exactCrlf,
        SnapshotOptions? options)
    {
        SnapshotOptions effectiveOptions = options ?? SnapshotOptions.FromEnvironment();
        if (effectiveOptions.MaxDiffLines <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), effectiveOptions.MaxDiffLines, "MaxDiffLines must be positive.");
        }

        if (effectiveOptions.MaxDiffChars <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), effectiveOptions.MaxDiffChars, "MaxDiffChars must be positive.");
        }

        (string verifiedPath, string receivedPath) = GetPaths(directory, testName, extension, variant, exactCrlf);

        if (!File.Exists(verifiedPath))
        {
            if (effectiveOptions.CanAccept)
            {
                EnsureValidForAccept(actualBytes, isText, exactCrlf, verifiedPath);
                WriteFileEnsuringDirectory(verifiedPath, actualBytes);
                DeleteIfExists(receivedPath);
                return;
            }

            WriteFileEnsuringDirectory(receivedPath, actualBytes);
            string acceptHint = BuildAcceptHint(effectiveOptions);
            string missingDiff = BuildMissingBaselinePreview(verifiedPath, receivedPath, actualBytes, isText, effectiveOptions);
            string message = $"Snapshot baseline is missing.\n  Verified: {verifiedPath}\n  Received: {receivedPath}\n  {acceptHint}\n\n{missingDiff}";
            throw new SnapshotMismatchException(message, verifiedPath, receivedPath, missingDiff);
        }

        byte[] expectedBytes = File.ReadAllBytes(verifiedPath);
        if (expectedBytes.AsSpan().SequenceEqual(actualBytes))
        {
            DeleteIfExists(receivedPath);
            return;
        }

        if (effectiveOptions.CanAccept)
        {
            EnsureValidForAccept(actualBytes, isText, exactCrlf, verifiedPath);
            WriteFileEnsuringDirectory(verifiedPath, actualBytes);
            DeleteIfExists(receivedPath);
            return;
        }

        WriteFileEnsuringDirectory(receivedPath, actualBytes);
        string diff = BuildDiff(verifiedPath, receivedPath, expectedBytes, actualBytes, isText, effectiveOptions);
        string mismatchHint = BuildAcceptHint(effectiveOptions);
        string mismatchMessage = $"Snapshot mismatch.\n  Verified: {verifiedPath}\n  Received: {receivedPath}\n  {mismatchHint}\n\n{diff}";
        throw new SnapshotMismatchException(mismatchMessage, verifiedPath, receivedPath, diff);
    }

    private static void EnsureValidForAccept(byte[] actualBytes, bool isText, bool exactCrlf, string verifiedPath)
    {
        if (isText && !exactCrlf && Array.IndexOf(actualBytes, (byte)'\r') >= 0)
        {
            throw new InvalidOperationException(
                $"Cannot accept non-CRLF snapshot '{verifiedPath}' because output contains CR (0x0D). " +
                "Emit LF line endings or pass exactCrlf: true for CRLF formats.");
        }
    }

    private static string BuildAcceptHint(SnapshotOptions options)
    {
        if (options.AcceptSnapshots && options.IsCi)
        {
            return $"Snapshot acceptance is disabled in CI ({CiEnvVar}=true ignores {AcceptSnapshotsEnvVar}=1).";
        }

        return $"Re-run locally with {AcceptSnapshotsEnvVar}=1 to accept this snapshot (disabled when {CiEnvVar}=true).";
    }

    private static void ValidateNameSegment(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);

        if (value.IndexOfAny(_pathSeparators) >= 0 || value.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException($"Value '{value}' must not contain path separators or NUL characters.", paramName);
        }

        if (value.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Value '{value}' must not contain parent-directory segments ('..').", paramName);
        }
    }

    private static void WriteFileEnsuringDirectory(string path, byte[] bytes)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(path, bytes);
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static string BuildMissingBaselinePreview(
        string verifiedPath,
        string receivedPath,
        byte[] actualBytes,
        bool isText,
        SnapshotOptions options)
    {
        if (TryDecodeText(actualBytes, isText, out string actualText))
        {
            return BuildUnifiedDiff(
                Path.GetFileName(verifiedPath),
                Path.GetFileName(receivedPath),
                string.Empty,
                actualText,
                receivedPath,
                options.MaxDiffLines,
                options.MaxDiffChars);
        }

        return BuildBinarySummary(actualBytes, receivedPath);
    }

    private static string BuildDiff(
        string verifiedPath,
        string receivedPath,
        byte[] expectedBytes,
        byte[] actualBytes,
        bool isText,
        SnapshotOptions options)
    {
        if (TryDecodeText(expectedBytes, isText, out string expectedText) &&
            TryDecodeText(actualBytes, isText, out string actualText))
        {
            return BuildUnifiedDiff(
                Path.GetFileName(verifiedPath),
                Path.GetFileName(receivedPath),
                expectedText,
                actualText,
                receivedPath,
                options.MaxDiffLines,
                options.MaxDiffChars);
        }

        return BuildBinaryDiff(expectedBytes, actualBytes, receivedPath);
    }

    private static bool TryDecodeText(byte[] bytes, bool isText, out string text)
    {
        if (!isText && Array.IndexOf(bytes, (byte)0) >= 0)
        {
            text = string.Empty;
            return false;
        }

        try
        {
            text = _utf8NoBomStrict.GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            return false;
        }
    }

    private static string BuildBinarySummary(byte[] actualBytes, string receivedPath)
    {
        StringBuilder sb = new();
        sb.Append(CultureInfo.InvariantCulture, $"Binary snapshot ({actualBytes.Length} bytes). Full output written to {receivedPath}.");
        if (actualBytes.Length > 0)
        {
            int previewLen = Math.Min(actualBytes.Length, HexDumpWindowBytes);
            sb.AppendLine();
            sb.Append("First bytes: ");
            AppendHex(sb, actualBytes.AsSpan(0, previewLen));
        }

        return sb.ToString();
    }

    private static string BuildBinaryDiff(byte[] expectedBytes, byte[] actualBytes, string receivedPath)
    {
        int minLen = Math.Min(expectedBytes.Length, actualBytes.Length);
        int firstDiff = minLen;
        for (int i = 0; i < minLen; i++)
        {
            if (expectedBytes[i] != actualBytes[i])
            {
                firstDiff = i;
                break;
            }
        }

        int windowStart = Math.Max(0, firstDiff - 8);
        int expectedWindowLen = Math.Min(HexDumpWindowBytes, Math.Max(0, expectedBytes.Length - windowStart));
        int actualWindowLen = Math.Min(HexDumpWindowBytes, Math.Max(0, actualBytes.Length - windowStart));

        StringBuilder sb = new();
        sb.Append(CultureInfo.InvariantCulture, $"Binary mismatch: expected {expectedBytes.Length} bytes, received {actualBytes.Length} bytes. First difference at offset 0x{firstDiff:X} ({firstDiff}).");
        sb.AppendLine();
        sb.Append(CultureInfo.InvariantCulture, $"  - verified[{windowStart}..{windowStart + expectedWindowLen}]: ");
        AppendHex(sb, expectedBytes.AsSpan(windowStart, expectedWindowLen));
        sb.AppendLine();
        sb.Append(CultureInfo.InvariantCulture, $"  + received[{windowStart}..{windowStart + actualWindowLen}]: ");
        AppendHex(sb, actualBytes.AsSpan(windowStart, actualWindowLen));
        sb.AppendLine();
        sb.Append(CultureInfo.InvariantCulture, $"Full output written to {receivedPath}.");
        return sb.ToString();
    }

    private static void AppendHex(StringBuilder sb, ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(CultureInfo.InvariantCulture, $"{bytes[i]:X2}");
        }
    }

    private static string BuildUnifiedDiff(
        string verifiedName,
        string receivedName,
        string expectedText,
        string actualText,
        string receivedPath,
        int maxDiffLines,
        int maxDiffChars)
    {
        (string[] expectedLines, bool expectedTrailingNewline) = SplitLines(expectedText);
        (string[] actualLines, bool actualTrailingNewline) = SplitLines(actualText);

        List<DiffLine> ops = ComputeDiffOps(expectedLines, actualLines, expectedTrailingNewline, actualTrailingNewline);
        List<string> rendered = RenderHunks(verifiedName, receivedName, ops);

        StringBuilder sb = new();
        bool truncated = false;
        int emitted = 0;

        foreach (string line in rendered)
        {
            if (emitted >= maxDiffLines || (sb.Length + line.Length + 1 > maxDiffChars && emitted > 0))
            {
                truncated = true;
                break;
            }

            if (emitted > 0)
            {
                sb.Append('\n');
            }

            sb.Append(line);
            emitted++;
        }

        if (truncated)
        {
            sb.Append('\n');
            sb.Append(CultureInfo.InvariantCulture, $"... (diff truncated; see full output in {receivedPath})");
        }

        return sb.ToString();
    }

    private static (string[] Lines, bool EndsWithNewline) SplitLines(string text)
    {
        if (text.Length == 0)
        {
            return (Array.Empty<string>(), false);
        }

        bool endsWithNewline = text[^1] == '\n';
        string[] raw = text.Split('\n');
        if (endsWithNewline)
        {
            Array.Resize(ref raw, raw.Length - 1);
        }

        return (raw, endsWithNewline);
    }

    private static List<DiffLine> ComputeDiffOps(
        string[] expected,
        string[] actual,
        bool expectedTrailingNewline,
        bool actualTrailingNewline)
    {
        int prefix = 0;
        int maxPrefix = Math.Min(expected.Length, actual.Length);
        while (prefix < maxPrefix && string.Equals(expected[prefix], actual[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        int suffix = 0;
        int maxSuffix = Math.Min(expected.Length - prefix, actual.Length - prefix);
        while (suffix < maxSuffix &&
               string.Equals(expected[expected.Length - 1 - suffix], actual[actual.Length - 1 - suffix], StringComparison.Ordinal))
        {
            suffix++;
        }

        List<DiffLine> ops = [];

        for (int i = 0; i < prefix; i++)
        {
            ops.Add(new DiffLine(DiffKind.Context, expected[i], i + 1, i + 1));
        }

        int midExpectedLen = expected.Length - prefix - suffix;
        int midActualLen = actual.Length - prefix - suffix;

        if ((long)midExpectedLen * midActualLen <= MaxLcsCells)
        {
            ComputeLcsOps(expected, actual, prefix, midExpectedLen, midActualLen, ops);
        }
        else
        {
            for (int i = 0; i < midExpectedLen; i++)
            {
                ops.Add(new DiffLine(DiffKind.Remove, expected[prefix + i], prefix + i + 1, -1));
            }

            for (int j = 0; j < midActualLen; j++)
            {
                ops.Add(new DiffLine(DiffKind.Add, actual[prefix + j], -1, prefix + j + 1));
            }
        }

        int expectedSuffixStart = expected.Length - suffix;
        int actualSuffixStart = actual.Length - suffix;
        for (int i = 0; i < suffix; i++)
        {
            ops.Add(new DiffLine(DiffKind.Context, expected[expectedSuffixStart + i], expectedSuffixStart + i + 1, actualSuffixStart + i + 1));
        }

        if (expectedTrailingNewline != actualTrailingNewline && (expected.Length > 0 || actual.Length > 0))
        {
            if (expectedTrailingNewline && !actualTrailingNewline)
            {
                ops.Add(new DiffLine(DiffKind.Remove, "(trailing LF missing in received)", expected.Length, -1));
            }
            else
            {
                ops.Add(new DiffLine(DiffKind.Add, "(trailing LF added in received)", -1, actual.Length));
            }
        }

        return ops;
    }

    private static void ComputeLcsOps(
        string[] expected,
        string[] actual,
        int offset,
        int m,
        int n,
        List<DiffLine> ops)
    {
        int[,] dp = new int[m + 1, n + 1];
        for (int i = m - 1; i >= 0; i--)
        {
            for (int j = n - 1; j >= 0; j--)
            {
                if (string.Equals(expected[offset + i], actual[offset + j], StringComparison.Ordinal))
                {
                    dp[i, j] = dp[i + 1, j + 1] + 1;
                }
                else
                {
                    dp[i, j] = Math.Max(dp[i + 1, j], dp[i, j + 1]);
                }
            }
        }

        int ei = 0;
        int ai = 0;
        while (ei < m && ai < n)
        {
            if (string.Equals(expected[offset + ei], actual[offset + ai], StringComparison.Ordinal))
            {
                ops.Add(new DiffLine(DiffKind.Context, expected[offset + ei], offset + ei + 1, offset + ai + 1));
                ei++;
                ai++;
            }
            else if (dp[ei + 1, ai] >= dp[ei, ai + 1])
            {
                ops.Add(new DiffLine(DiffKind.Remove, expected[offset + ei], offset + ei + 1, -1));
                ei++;
            }
            else
            {
                ops.Add(new DiffLine(DiffKind.Add, actual[offset + ai], -1, offset + ai + 1));
                ai++;
            }
        }

        while (ei < m)
        {
            ops.Add(new DiffLine(DiffKind.Remove, expected[offset + ei], offset + ei + 1, -1));
            ei++;
        }

        while (ai < n)
        {
            ops.Add(new DiffLine(DiffKind.Add, actual[offset + ai], -1, offset + ai + 1));
            ai++;
        }
    }

    private static List<string> RenderHunks(string verifiedName, string receivedName, List<DiffLine> ops)
    {
        List<string> lines =
        [
            $"--- {verifiedName}",
            $"+++ {receivedName}"
        ];

        List<int> changeIndices = [];
        for (int i = 0; i < ops.Count; i++)
        {
            if (ops[i].Kind != DiffKind.Context)
            {
                changeIndices.Add(i);
            }
        }

        if (changeIndices.Count == 0)
        {
            return lines;
        }

        int rangeIdx = 0;
        while (rangeIdx < changeIndices.Count)
        {
            int hunkStart = Math.Max(0, changeIndices[rangeIdx] - ContextLines);
            int hunkEnd = Math.Min(ops.Count - 1, changeIndices[rangeIdx] + ContextLines);

            while (rangeIdx + 1 < changeIndices.Count && changeIndices[rangeIdx + 1] - ContextLines <= hunkEnd + 1)
            {
                rangeIdx++;
                hunkEnd = Math.Min(ops.Count - 1, changeIndices[rangeIdx] + ContextLines);
            }

            int oldStart = 0;
            int oldCount = 0;
            int newStart = 0;
            int newCount = 0;

            for (int i = hunkStart; i <= hunkEnd; i++)
            {
                DiffLine op = ops[i];
                if (op.Kind != DiffKind.Add)
                {
                    if (oldStart == 0 && op.OldLine > 0)
                    {
                        oldStart = op.OldLine;
                    }

                    oldCount++;
                }

                if (op.Kind != DiffKind.Remove)
                {
                    if (newStart == 0 && op.NewLine > 0)
                    {
                        newStart = op.NewLine;
                    }

                    newCount++;
                }
            }

            lines.Add(string.Create(CultureInfo.InvariantCulture, $"@@ -{oldStart},{oldCount} +{newStart},{newCount} @@"));

            for (int i = hunkStart; i <= hunkEnd; i++)
            {
                DiffLine op = ops[i];
                char prefix = op.Kind switch
                {
                    DiffKind.Add => '+',
                    DiffKind.Remove => '-',
                    _ => ' '
                };

                lines.Add($"{prefix}{VisualizeControlChars(op.Text)}");
            }

            rangeIdx++;
        }

        return lines;
    }

    private static string VisualizeControlChars(string text)
    {
        if (!text.Contains('\r', StringComparison.Ordinal))
        {
            return text;
        }

        return text.Replace("\r", "<CR>", StringComparison.Ordinal);
    }

    private enum DiffKind
    {
        Context,
        Add,
        Remove
    }

    private readonly record struct DiffLine(DiffKind Kind, string Text, int OldLine, int NewLine);
}
