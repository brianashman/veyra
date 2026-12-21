using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Veyra.Application.Runs;
using Veyra.Exporters;

namespace Veyra.Infrastructure.Runs;

/// <summary>Creates files under a directory. Writes are buffered and appended, so the number of open handles stays small.</summary>
public sealed class DirectoryOutputStore : IOutputStore
{
    private readonly string _root;

    /// <summary>Initializes a store.</summary>
    /// <param name="root">An existing directory.</param>
    public DirectoryOutputStore(string root) => _root = root;

    /// <inheritdoc />
    public Stream Create(string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        if (relativePath.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(relativePath))
        {
            throw new ArgumentException("The path must be relative and must not leave the output root.", nameof(relativePath));
        }

        string full = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        using (new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
        }

        return new BufferedAppendStream(full);
    }

    private sealed class BufferedAppendStream : Stream
    {
        private const int Capacity = 32 * 1024;

        private readonly string _path;
        private byte[]? _buffer;
        private int _count;
        private bool _disposed;

        public BufferedAppendStream(string path) => _path = path;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> data)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _buffer ??= new byte[Capacity];
            while (data.Length > 0)
            {
                int room = Capacity - _count;
                int take = Math.Min(room, data.Length);
                data[..take].CopyTo(_buffer.AsSpan(_count));
                _count += take;
                data = data[take..];
                if (_count == Capacity)
                {
                    Drain();
                }
            }
        }

        public override void Flush() => Drain();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                Drain();
                _buffer = null;
                _disposed = true;
            }

            base.Dispose(disposing);
        }

        private void Drain()
        {
            if (_count == 0)
            {
                return;
            }

            using FileStream file = new(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
            file.Write(_buffer!, 0, _count);
            _count = 0;
        }
    }
}

/// <summary>Run folders below a runs directory.</summary>
public sealed class DirectoryRunLocation : IRunLocation
{
    private readonly string _runsRoot;

    /// <summary>Initializes a location.</summary>
    /// <param name="runsRoot">The directory that holds run folders; created if missing.</param>
    public DirectoryRunLocation(string runsRoot) => _runsRoot = runsRoot;

    /// <inheritdoc />
    public IOutputStore Open(string folderName)
    {
        string path = Path.Combine(_runsRoot, folderName);
        if (Directory.Exists(path))
        {
            throw new IOException("The run folder already exists: " + path);
        }

        Directory.CreateDirectory(path);
        return new DirectoryOutputStore(path);
    }
}

/// <summary>A run as listed in the catalog.</summary>
/// <param name="RunId">Run identifier.</param>
/// <param name="Folder">Folder name.</param>
/// <param name="Name">Display name.</param>
/// <param name="Scenario">Scenario identifier.</param>
/// <param name="Seed">Seed.</param>
/// <param name="CreatedAt">Creation time (UTC, ISO 8601).</param>
/// <param name="Days">Window length.</param>
/// <param name="Employees">Employees.</param>
/// <param name="Records">Total canonical records.</param>
/// <param name="CanonicalDigest">Canonical digest.</param>
/// <param name="DeterminismKey">Determinism key.</param>
/// <param name="Errors">Validation errors.</param>
/// <param name="Warnings">Validation warnings.</param>
public sealed record RunEntry(string RunId, string Folder, string Name, string Scenario, long Seed, string CreatedAt, int Days, int Employees, long Records, string CanonicalDigest, string DeterminismKey, int Errors, int Warnings);

/// <summary>Reads run folders and verifies their integrity.</summary>
public static class RunFolder
{
    /// <summary>Reads <c>run.json</c> and <c>spec.json</c> of a run folder.</summary>
    /// <param name="runDirectory">The run folder.</param>
    /// <returns>The entry.</returns>
    public static RunEntry Read(string runDirectory)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(runDirectory, "run.json")));
        using var spec = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(runDirectory, "spec.json")));
        JsonElement run = manifest.RootElement;
        JsonElement statistics = run.GetProperty("statistics");
        JsonElement validation = run.GetProperty("validation");
        return new RunEntry(
            run.GetProperty("runId").GetString()!,
            Path.GetFileName(runDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            run.GetProperty("name").GetString()!,
            run.GetProperty("scenario").GetString()!,
            (long)spec.RootElement.GetProperty("seed").GetUInt64(),
            run.GetProperty("createdAt").GetString()!,
            statistics.GetProperty("simulatedDays").GetInt32(),
            statistics.GetProperty("people").GetInt32(),
            statistics.GetProperty("totalRecords").GetInt64(),
            run.GetProperty("digests").GetProperty("canonical").GetString()!,
            run.GetProperty("determinismKey").GetString()!,
            validation.GetProperty("errors").GetInt32(),
            validation.GetProperty("warnings").GetInt32());
    }

    /// <summary>Recomputes the digest of every canonical sink file and compares it with the manifest.</summary>
    /// <param name="runDirectory">The run folder.</param>
    /// <returns>Problems found; empty when the run is intact.</returns>
    public static ImmutableArray<string> Verify(string runDirectory)
    {
        List<string> problems = [];
        string manifestPath = Path.Combine(runDirectory, "telemetry", "canonical", "manifest.json");
        if (!File.Exists(manifestPath))
        {
            return ["telemetry/canonical/manifest.json is missing"];
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        System.Text.StringBuilder digestInput = new();
        foreach (JsonElement sink in document.RootElement.GetProperty("sinks").EnumerateArray())
        {
            string relative = sink.GetProperty("file").GetString()!;
            string expected = sink.GetProperty("sha256").GetString()!;
            string path = Path.Combine(runDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                problems.Add("missing sink file " + relative);
                continue;
            }

            using FileStream stream = File.OpenRead(path);
            string actual = Convert.ToHexStringLower(SHA256.HashData(stream));
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                problems.Add("digest mismatch for " + relative);
            }

            digestInput.Append(Path.GetFileName(path)).Append('\t').Append(actual).Append('\n');
        }

        string canonical = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(digestInput.ToString())));
        string recorded = document.RootElement.GetProperty("canonicalDigest").GetString()!;
        if (!string.Equals(canonical, recorded, StringComparison.Ordinal))
        {
            problems.Add("canonical digest mismatch");
        }

        string runJson = Path.Combine(runDirectory, "run.json");
        if (File.Exists(runJson))
        {
            using var run = JsonDocument.Parse(File.ReadAllBytes(runJson));
            if (!string.Equals(run.RootElement.GetProperty("digests").GetProperty("canonical").GetString(), recorded, StringComparison.Ordinal))
            {
                problems.Add("run.json canonical digest differs from the manifest");
            }
        }
        else
        {
            problems.Add("run.json is missing");
        }

        return [.. problems];
    }
}
