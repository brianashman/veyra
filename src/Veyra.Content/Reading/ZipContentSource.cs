using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Veyra.Core.Validation;

namespace Veyra.Content.Reading;

/// <summary>
/// Reads content pack files from a <c>.veyrapack</c> ZIP archive stream while enforcing entry
/// count, uncompressed size, compression ratio, path safety, symlink, and device-name rules.
/// Operates strictly on <see cref="Stream"/> with zero file-system access.
/// </summary>
public sealed class ZipContentSource : IContentSource, IDisposable
{
    private const uint PosixFileTypeMask = 0xF000;
    private const uint PosixSymlinkType = 0xA000;

    private readonly ZipArchive _archive;
    private readonly ContentLimits _limits;
    private readonly Dictionary<string, ZipArchiveEntry> _entries;
    private readonly IReadOnlyList<ContentFileInfo> _files;
    private bool _disposed;

    private ZipContentSource(
        string displayName,
        ZipArchive archive,
        ContentLimits limits,
        Dictionary<string, ZipArchiveEntry> entries,
        IReadOnlyList<ContentFileInfo> files)
    {
        DisplayName = displayName;
        _archive = archive;
        _limits = limits;
        _entries = entries;
        _files = files;
    }

    /// <inheritdoc />
    public string DisplayName { get; }

    /// <summary>
    /// Validates a <c>.veyrapack</c> ZIP archive stream and opens it as a <see cref="ZipContentSource"/>
    /// when validation succeeds without error diagnostics.
    /// </summary>
    /// <param name="archiveStream">A readable, seekable stream containing the ZIP archive.</param>
    /// <param name="displayName">Display name used in diagnostics.</param>
    /// <param name="limits">Optional limits (defaults to <see cref="ContentLimits.Default"/>).</param>
    /// <param name="leaveOpen">Whether to leave <paramref name="archiveStream"/> open when disposing the source.</param>
    /// <returns>The open result containing either the validated source or error diagnostics.</returns>
    public static ZipContentSourceOpenResult Open(
        Stream archiveStream,
        string displayName,
        ContentLimits? limits = null,
        bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        ContentLimits effectiveLimits = limits ?? ContentLimits.Default;
        effectiveLimits.ValidatePositive();

        List<Diagnostic> diagnostics = [];
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or NotSupportedException or ArgumentException)
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.ArchiveInvalid,
                DiagnosticSeverity.Error,
                $"Archive '{displayName}' is not a valid ZIP package: {ex.Message}",
                new DiagnosticLocation(File: displayName),
                "Provide a valid, uncorrupted .veyrapack ZIP archive."));
            return new ZipContentSourceOpenResult(null, diagnostics);
        }

        if (archive.Entries.Count > effectiveLimits.MaxArchiveEntries)
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.ArchiveEntryLimitExceeded,
                DiagnosticSeverity.Error,
                $"Archive '{displayName}' contains {archive.Entries.Count} entries, exceeding the limit of {effectiveLimits.MaxArchiveEntries}.",
                new DiagnosticLocation(File: displayName),
                "Reduce the number of files in the pack archive."));
            archive.Dispose();
            return new ZipContentSourceOpenResult(null, diagnostics);
        }

        Dictionary<string, ZipArchiveEntry> entryMap = new(StringComparer.Ordinal);
        List<ContentFileInfo> fileList = [];
        long totalUncompressed = 0;

        for (int i = 0; i < archive.Entries.Count; i++)
        {
            ZipArchiveEntry entry = archive.Entries[i];
            string rawName = entry.FullName;
            DiagnosticLocation entryLocation = new(File: rawName);

            if (IsSymlink(entry))
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.ArchiveSymlinkForbidden,
                    DiagnosticSeverity.Error,
                    $"Archive entry '{rawName}' is a symbolic link, which is forbidden.",
                    entryLocation,
                    "Replace symbolic links with regular files inside the pack."));
                continue;
            }

            bool isDirectory = rawName.EndsWith('/') && entry.Length == 0;
            if (isDirectory)
            {
                ContentPathValidator.ValidateDirectoryPath(rawName, diagnostics);
                continue;
            }

            if (!ContentPathValidator.ValidateFilePath(rawName, diagnostics))
            {
                continue;
            }

            if (entry.Length < 0 || entry.CompressedLength < 0)
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.ArchiveInvalid,
                    DiagnosticSeverity.Error,
                    $"Archive entry '{rawName}' reports negative size metadata.",
                    entryLocation,
                    "Rebuild the archive with a standard ZIP tool."));
                continue;
            }

            if (entry.Length > effectiveLimits.MaxPackUncompressedBytes ||
                effectiveLimits.MaxPackUncompressedBytes - totalUncompressed < entry.Length)
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.ArchiveSizeLimitExceeded,
                    DiagnosticSeverity.Error,
                    $"Archive '{displayName}' exceeds the maximum uncompressed size of {effectiveLimits.MaxPackUncompressedBytes} bytes at entry '{rawName}'.",
                    entryLocation,
                    "Reduce total pack size to fit within the configured limit."));
                continue;
            }

            totalUncompressed += entry.Length;

            if (ExceedsCompressionRatio(entry.Length, entry.CompressedLength, effectiveLimits.MaxCompressionRatio))
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.ArchiveCompressionRatioExceeded,
                    DiagnosticSeverity.Error,
                    $"Archive entry '{rawName}' exceeds the maximum compression ratio of {effectiveLimits.MaxCompressionRatio}:1.",
                    entryLocation,
                    "Investigate suspicious compression ratio or store the entry uncompressed."));
                continue;
            }

            if (!entryMap.TryAdd(rawName, entry))
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.ArchiveDuplicateEntry,
                    DiagnosticSeverity.Error,
                    $"Archive '{displayName}' contains duplicate entry '{rawName}'.",
                    entryLocation,
                    "Ensure every relative path in the archive is unique."));
                continue;
            }

            fileList.Add(new ContentFileInfo(rawName, entry.Length));
        }

        if (diagnostics.Count > 0)
        {
            archive.Dispose();
            return new ZipContentSourceOpenResult(null, diagnostics);
        }

        fileList.Sort(static (a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
        ZipContentSource source = new(displayName, archive, effectiveLimits, entryMap, fileList);
        return new ZipContentSourceOpenResult(source, diagnostics);
    }

    /// <inheritdoc />
    public IReadOnlyList<ContentFileInfo> ListFiles()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _files;
    }

    /// <inheritdoc />
    public Stream OpenRead(string relativePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(relativePath);

        if (!_entries.TryGetValue(relativePath, out ZipArchiveEntry? entry))
        {
            throw new FileNotFoundException($"Content entry '{relativePath}' was not found in archive '{DisplayName}'.", relativePath);
        }

        Stream rawStream = entry.Open();
        return new BoundedReadStream(
            rawStream,
            relativePath,
            _limits.MaxPackUncompressedBytes,
            entry.CompressedLength,
            _limits.MaxCompressionRatio);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _archive.Dispose();
        }
    }

    private static bool IsSymlink(ZipArchiveEntry entry)
    {
        uint unixMode = (uint)entry.ExternalAttributes >> 16;
        return (unixMode & PosixFileTypeMask) == PosixSymlinkType;
    }

    private static bool ExceedsCompressionRatio(long uncompressedBytes, long compressedBytes, int maxRatio)
    {
        if (uncompressedBytes == 0)
        {
            return false;
        }

        if (compressedBytes == 0)
        {
            return true;
        }

        return (Int128)uncompressedBytes > (Int128)compressedBytes * maxRatio;
    }
}

/// <summary>
/// Result of validating and opening a <see cref="ZipContentSource"/>.
/// </summary>
/// <param name="Source">The opened source when valid; otherwise <see langword="null"/>.</param>
/// <param name="Diagnostics">All validation diagnostics produced while inspecting the archive.</param>
public sealed record ZipContentSourceOpenResult(
    ZipContentSource? Source,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Gets a value indicating whether opening succeeded without errors.</summary>
    public bool IsSuccess => Source is not null && Diagnostics.Count == 0;
}
