using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Veyra.Core.Validation;

namespace Veyra.Content.Reading;

/// <summary>
/// Validates raw content file bytes for bounded size, UTF-8 encoding without BOM,
/// and LF-only line endings (rejecting CR bytes with VY1405).
/// </summary>
public static class ContentTextValidator
{
    private const int MaxReportedCrDiagnostics = 20;

    private static readonly byte[] _utf8Bom = [0xEF, 0xBB, 0xBF];

    private static readonly UTF8Encoding _strictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    /// <summary>
    /// Reads at most <paramref name="maxBytes"/> bytes from <paramref name="stream"/>.
    /// Returns <see langword="false"/> and emits <see cref="ContentDiagnosticCodes.FileSizeLimitExceeded"/>
    /// if the stream exceeds the limit.
    /// </summary>
    /// <param name="stream">The readable input stream.</param>
    /// <param name="maxBytes">Maximum number of bytes allowed.</param>
    /// <param name="location">Location metadata for diagnostics.</param>
    /// <param name="bytes">The read bytes when within limit.</param>
    /// <param name="diagnostics">Collection receiving any error diagnostics.</param>
    /// <returns><see langword="true"/> if reading succeeded within the size limit.</returns>
    public static bool TryReadBoundedBytes(
        Stream stream,
        long maxBytes,
        DiagnosticLocation location,
        out byte[] bytes,
        ICollection<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        int capacity = (int)Math.Min(maxBytes, 64 * 1024);
        using MemoryStream buffer = new(capacity);
        byte[] chunk = new byte[Math.Min(81920, (int)Math.Min(maxBytes, int.MaxValue))];
        long totalRead = 0;

        while (true)
        {
            long remaining = maxBytes - totalRead;
            int toRead = (int)Math.Min(chunk.Length, remaining + 1);
            int read = stream.Read(chunk, 0, toRead);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                diagnostics.Add(new Diagnostic(
                    ContentDiagnosticCodes.FileSizeLimitExceeded,
                    DiagnosticSeverity.Error,
                    $"File exceeds the maximum allowed size of {maxBytes} bytes.",
                    location,
                    "Reduce the file size or split content across smaller files."));
                bytes = [];
                return false;
            }

            buffer.Write(chunk, 0, read);
        }

        bytes = buffer.ToArray();
        return true;
    }

    /// <summary>
    /// Validates and decodes raw bytes as strict UTF-8 without BOM and with LF-only line endings.
    /// </summary>
    /// <param name="rawBytes">The raw file bytes.</param>
    /// <param name="location">Base diagnostic location (pack and file).</param>
    /// <param name="diagnostics">Collection receiving any validation diagnostics.</param>
    /// <param name="text">The decoded text when UTF-8 decoding succeeds; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if no encoding or line-ending errors were emitted.</returns>
    public static bool TryDecodeStrictUtf8Lf(
        ReadOnlySpan<byte> rawBytes,
        DiagnosticLocation location,
        ICollection<Diagnostic> diagnostics,
        out string? text)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        bool hasError = false;
        ReadOnlySpan<byte> content = rawBytes;

        if (content.Length >= _utf8Bom.Length && content[.._utf8Bom.Length].SequenceEqual(_utf8Bom))
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.EncodingBomForbidden,
                DiagnosticSeverity.Error,
                "UTF-8 byte order mark (BOM) is forbidden in content files.",
                location with { Line = 1, Column = 1 },
                "Save the file as UTF-8 without BOM."));
            hasError = true;
            content = content[_utf8Bom.Length..];
        }

        int line = 1;
        int column = 1;
        int crCount = 0;
        for (int i = 0; i < content.Length; i++)
        {
            byte b = content[i];
            if (b == 0x0D)
            {
                if (crCount < MaxReportedCrDiagnostics)
                {
                    diagnostics.Add(new Diagnostic(
                        ContentDiagnosticCodes.LineEndingCrForbidden,
                        DiagnosticSeverity.Error,
                        "Carriage return byte (CR, 0x0D) is forbidden; content files must use LF line endings.",
                        location with { Line = line, Column = column },
                        "Convert line endings from CRLF/CR to LF."));
                }

                crCount++;
                hasError = true;
                column++;
            }
            else if (b == 0x0A)
            {
                line++;
                column = 1;
            }
            else if ((b & 0xC0) != 0x80)
            {
                // Advance column on ASCII or UTF-8 leading byte (not continuation bytes).
                column++;
            }
        }

        try
        {
            text = _strictUtf8.GetString(content);
        }
        catch (DecoderFallbackException ex)
        {
            (int errLine, int errColumn) = ComputeLineColumn(content, ex.Index);
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.EncodingInvalidUtf8,
                DiagnosticSeverity.Error,
                $"File contains invalid UTF-8 bytes at byte offset {ex.Index}.",
                location with { Line = errLine, Column = errColumn },
                "Re-encode the file as valid UTF-8."));
            text = null;
            return false;
        }

        return !hasError;
    }

    private static (int Line, int Column) ComputeLineColumn(ReadOnlySpan<byte> bytes, int offset)
    {
        int clamped = Math.Clamp(offset, 0, bytes.Length);
        int line = 1;
        int column = 1;
        for (int i = 0; i < clamped; i++)
        {
            byte b = bytes[i];
            if (b == 0x0A)
            {
                line++;
                column = 1;
            }
            else if (b == 0x0D)
            {
                column++;
            }
            else if ((b & 0xC0) != 0x80)
            {
                column++;
            }
        }

        return (line, column);
    }
}
