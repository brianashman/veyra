using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Veyra.Core.Primitives;

namespace Veyra.Infrastructure.Runs;

/// <summary>Which audience a bundle is for.</summary>
public enum BundleKind
{
    /// <summary>Learner bundle: notice, briefing, questions and exports. No ground truth.</summary>
    Learner,

    /// <summary>Instructor bundle: everything except the rebuildable index and logs.</summary>
    Instructor,
}

/// <summary>Builds deterministic ZIP bundles from run folders and scans learner bundles for leaks.</summary>
public static class BundleBuilder
{
    private static readonly string[] _forbiddenPrefixes = ["instructor/", "world/", "telemetry/", "validation/", "evidence/_internal/"];
    private static readonly string[] _forbiddenNames = ["spec.json", "run.json", "content.lock.json", "bundle.json"];
    private static readonly string[] _forbiddenText = ["\"label\"", "BenignSuspicious", "Malicious", "answer-key", "rdp-spray-tool"];

    /// <summary>Writes a bundle.</summary>
    /// <param name="runDirectory">The run folder.</param>
    /// <param name="zipPath">The ZIP file to create; it must not exist.</param>
    /// <param name="kind">The audience.</param>
    /// <returns>Number of entries written, excluding <c>bundle.json</c>.</returns>
    public static int Build(string runDirectory, string zipPath, BundleKind kind)
    {
        if (File.Exists(zipPath))
        {
            throw new IOException("The bundle already exists: " + zipPath);
        }

        List<string> entries = [];
        string root = Path.GetFullPath(runDirectory);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            if (Included(relative, kind))
            {
                entries.Add(relative);
            }
        }

        entries.Sort(StringComparer.Ordinal);
        DateTimeOffset timestamp = WindowStart(root);
        StringBuilder manifest = new();
        using FileStream output = new(zipPath, FileMode.CreateNew, FileAccess.Write);
        using ZipArchive archive = new(output, ZipArchiveMode.Create);
        using MemoryStream manifestBytes = new();
        using (Utf8JsonWriter j = new(manifestBytes, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            j.WriteStartObject();
            j.WriteString("format", "veyra.bundle/1");
            j.WriteString("kind", kind.ToString().ToLowerInvariant());
            j.WriteStartArray("entries");
            foreach (string relative in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(relative, CompressionLevel.Optimal);
                entry.LastWriteTime = timestamp;
                using Stream target = entry.Open();
                using FileStream source = File.OpenRead(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                byte[] buffer = new byte[81920];
                int read;
                long length = 0;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    hash.AppendData(buffer.AsSpan(0, read));
                    target.Write(buffer, 0, read);
                    length += read;
                }

                j.WriteStartObject();
                j.WriteString("path", relative);
                j.WriteNumber("bytes", length);
                j.WriteString("sha256", Convert.ToHexStringLower(hash.GetHashAndReset()));
                j.WriteEndObject();
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }

        manifest.Append(Encoding.UTF8.GetString(manifestBytes.ToArray())).Append('\n');
        ZipArchiveEntry bundle = archive.CreateEntry("bundle.json", CompressionLevel.Optimal);
        bundle.LastWriteTime = timestamp;
        using (Stream stream = bundle.Open())
        {
            stream.Write(Encoding.UTF8.GetBytes(manifest.ToString()));
        }

        return entries.Count;
    }

    /// <summary>Scans a learner bundle for instructor files, labels and Veyra fields.</summary>
    /// <param name="zipPath">The bundle.</param>
    /// <param name="allowVeyraFields">True when the enriched profile was chosen explicitly.</param>
    /// <returns>Findings; empty when the bundle is clean.</returns>
    public static ImmutableArray<string> ScanLearnerBundle(string zipPath, bool allowVeyraFields)
    {
        List<string> findings = [];
        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            foreach (string prefix in _forbiddenPrefixes)
            {
                if (entry.FullName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    findings.Add("forbidden path: " + entry.FullName);
                }
            }

            if (Array.IndexOf(_forbiddenNames, entry.FullName) >= 0 && entry.FullName != "bundle.json")
            {
                findings.Add("forbidden file: " + entry.FullName);
            }

            if (entry.Length == 0 || entry.FullName == "bundle.json")
            {
                continue;
            }

            using StreamReader reader = new(entry.Open(), Encoding.UTF8);
            string text = reader.ReadToEnd();
            foreach (string needle in _forbiddenText)
            {
                if (text.Contains(needle, StringComparison.Ordinal))
                {
                    findings.Add("forbidden content '" + needle + "' in " + entry.FullName);
                }
            }

            if (!allowVeyraFields && (text.Contains("veyra.record_id", StringComparison.Ordinal) || text.Contains("veyra.sink", StringComparison.Ordinal) || text.Contains("\"veyra\":{", StringComparison.Ordinal)))
            {
                findings.Add("veyra.* field in " + entry.FullName);
            }
        }

        return [.. findings];
    }

    private static bool Included(string relative, BundleKind kind)
    {
        if (relative.StartsWith("index/", StringComparison.Ordinal) || relative.StartsWith("logs/", StringComparison.Ordinal))
        {
            return false;
        }

        if (kind == BundleKind.Instructor)
        {
            return true;
        }

        return relative == "SYNTHETIC-DATA-NOTICE.txt" || relative.StartsWith("learner/", StringComparison.Ordinal) || relative.StartsWith("exports/", StringComparison.Ordinal) || relative.StartsWith("evidence/", StringComparison.Ordinal);
    }

    private static DateTimeOffset WindowStart(string root)
    {
        using var spec = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "spec.json")));
        string text = spec.RootElement.GetProperty("window").GetProperty("start").GetString()!;
        return SimInstant.Parse(text).ToDateTimeOffset();
    }
}
