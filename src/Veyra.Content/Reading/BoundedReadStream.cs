using System;
using System.IO;

namespace Veyra.Content.Reading;

/// <summary>
/// Wraps an archive entry stream and enforces actual decompressed byte and compression-ratio
/// limits so forged ZIP headers cannot trigger zip-bomb exhaustion.
/// </summary>
internal sealed class BoundedReadStream : Stream
{
    private readonly Stream _inner;
    private readonly string _entryPath;
    private readonly long _maxUncompressedBytes;
    private readonly long _compressedBytes;
    private readonly int _maxCompressionRatio;
    private long _totalRead;

    public BoundedReadStream(
        Stream inner,
        string entryPath,
        long maxUncompressedBytes,
        long compressedBytes,
        int maxCompressionRatio)
    {
        _inner = inner;
        _entryPath = entryPath;
        _maxUncompressedBytes = maxUncompressedBytes;
        _compressedBytes = compressedBytes;
        _maxCompressionRatio = maxCompressionRatio;
    }

    public override bool CanRead => _inner.CanRead;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _totalRead;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int read = _inner.Read(buffer, offset, count);
        EnforceLimits(read);
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        int read = _inner.Read(buffer);
        EnforceLimits(read);
        return read;
    }

    public override void Flush()
    {
        throw new NotSupportedException();
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }

    private void EnforceLimits(int bytesRead)
    {
        if (bytesRead <= 0)
        {
            return;
        }

        _totalRead += bytesRead;
        if (_totalRead > _maxUncompressedBytes)
        {
            throw new InvalidDataException(
                $"Archive entry '{_entryPath}' exceeded maximum uncompressed size of {_maxUncompressedBytes} bytes.");
        }

        if (_compressedBytes == 0)
        {
            throw new InvalidDataException(
                $"Archive entry '{_entryPath}' has zero compressed length but produced decompressed data.");
        }

        Int128 maxAllowedByRatio = (Int128)_compressedBytes * _maxCompressionRatio;
        if ((Int128)_totalRead > maxAllowedByRatio)
        {
            throw new InvalidDataException(
                $"Archive entry '{_entryPath}' exceeded maximum compression ratio of {_maxCompressionRatio}:1.");
        }
    }
}
