using System.Collections.Immutable;
using System.IO;
using Veyra.Core.Primitives;
using Veyra.Core.Time;

namespace Veyra.Exporters;

/// <summary>Port for creating output files. Implemented in Infrastructure.</summary>
public interface IOutputStore
{
    /// <summary>Creates a new file at a path relative to the output root. Fails if it exists.</summary>
    /// <param name="relativePath">Forward-slash separated path relative to the root.</param>
    /// <returns>A writable stream. Disposing it completes the file.</returns>
    Stream Create(string relativePath);
}

/// <summary>Identifiers of export profiles.</summary>
public static class ExportProfiles
{
    /// <summary>Native formats per source without Veyra fields.</summary>
    public const string Native = "native";

    /// <summary>Native formats plus <c>veyra.record_id</c> and <c>veyra.sink</c> for referencing answer keys.</summary>
    public const string Enriched = "enriched";

    /// <summary>Native formats for instructors; the run additionally keeps provenance and labels.</summary>
    public const string Instructor = "instructor";

    /// <summary>Gets all profile identifiers.</summary>
    public static ImmutableArray<string> All { get; } = [Native, Enriched, Instructor];
}

/// <summary>Identifiers of Phase 1 export formats.</summary>
public static class ExportFormatIds
{
    /// <summary>Windows event XML, one file per host and channel.</summary>
    public const string EvtxXml = "evtx-xml";

    /// <summary>ECS-aligned Windows event JSON lines.</summary>
    public const string WinlogJsonl = "winlog-jsonl";

    /// <summary>Flat CSV written with Sep.</summary>
    public const string CsvFlat = "csv-flat";

    /// <summary>RFC 3164 syslog files (pfSense filterlog).</summary>
    public const string SyslogFile = "syslog-file";

    /// <summary>Zeek tab-separated logs.</summary>
    public const string ZeekTsv = "zeek-tsv";

    /// <summary>Zeek JSON logs.</summary>
    public const string ZeekJson = "zeek-json";

    /// <summary>Canonical dataset copy (instructor).</summary>
    public const string VcdJsonl = "vcd-jsonl";

    /// <summary>Gets all format identifiers.</summary>
    public static ImmutableArray<string> All { get; } = [EvtxXml, WinlogJsonl, CsvFlat, SyslogFile, ZeekTsv, ZeekJson, VcdJsonl];

    /// <summary>Gets the formats written when none is requested.</summary>
    public static ImmutableArray<string> Default { get; } = [EvtxXml, ZeekTsv, SyslogFile];
}

/// <summary>What <see cref="RunOutputWriter"/> writes.</summary>
/// <param name="Profile">One of <see cref="ExportProfiles"/>.</param>
/// <param name="Formats">Format identifiers to write under <c>exports/&lt;profile&gt;/</c>.</param>
/// <param name="TimeZone">The organization's time zone (for devices that log local time).</param>
/// <param name="WindowStart">Start of the window.</param>
/// <param name="WindowEnd">End of the window.</param>
/// <param name="WriteProvenance">Whether to write the instructor-only provenance file.</param>
/// <param name="WriteCanonical">Whether to write the canonical dataset and manifest (false when exporting from an existing one).</param>
public sealed record ExportOptions(string Profile, ImmutableArray<string> Formats, TimeZoneRules TimeZone, SimInstant WindowStart, SimInstant WindowEnd, bool WriteProvenance, bool WriteCanonical = true);

/// <summary>Summary of one canonical sink file.</summary>
/// <param name="SinkId">Numeric sink identifier.</param>
/// <param name="Name">Sink name.</param>
/// <param name="Source">Source identifier.</param>
/// <param name="Host">Writing host.</param>
/// <param name="Channel">Channel or log.</param>
/// <param name="File">Path relative to the run directory.</param>
/// <param name="Records">Records written.</param>
/// <param name="FirstTimestamp">Timestamp of the first record, ISO 8601, or empty.</param>
/// <param name="LastTimestamp">Timestamp of the last record, ISO 8601, or empty.</param>
/// <param name="Sha256">Lowercase hex SHA-256 of the uncompressed file.</param>
/// <param name="InitialSequence">Sequence offset of the sink (records counted before the window).</param>
public sealed record CanonicalSinkSummary(uint SinkId, string Name, string Source, string Host, string Channel, string File, long Records, string FirstTimestamp, string LastTimestamp, string Sha256, long InitialSequence);

/// <summary>The canonical dataset manifest.</summary>
/// <param name="Sinks">Sinks in sink-id order.</param>
/// <param name="CanonicalDigest">SHA-256 over the ordered (file name, digest) list.</param>
/// <param name="TotalRecords">Total records.</param>
public sealed record CanonicalManifest(ImmutableArray<CanonicalSinkSummary> Sinks, string CanonicalDigest, long TotalRecords);
