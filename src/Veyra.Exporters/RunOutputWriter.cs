using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Exporters.Formats;

namespace Veyra.Exporters;

/// <summary>
/// Streams a run into the canonical <c>vcd/1</c> dataset (with provenance) and the requested export formats,
/// without holding records in memory.
/// </summary>
public sealed class RunOutputWriter : ISimulationOutput
{
    private readonly IOutputStore _store;
    private readonly ExportOptions _options;
    private readonly bool _enriched;
    private readonly SortedDictionary<uint, SinkState> _sinks = [];
    private JsonLineWriter? _provenance;
    private CanonicalManifest? _manifest;

    /// <summary>Initializes a writer.</summary>
    /// <param name="store">Where files are created (the run directory).</param>
    /// <param name="options">What to write.</param>
    public RunOutputWriter(IOutputStore store, ExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(options);
        _store = store;
        _options = options;
        _enriched = options.Profile == ExportProfiles.Enriched;
    }

    /// <summary>Gets the canonical manifest; available after <see cref="Complete"/>.</summary>
    public CanonicalManifest Manifest => _manifest ?? throw new InvalidOperationException("The run has not completed.");

    /// <inheritdoc />
    public void DeclareSink(SinkInfo sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        string fileName = FileNameOf(sink);
        string relative = "telemetry/canonical/sinks/" + fileName;
        var hashed = new HashingStream(_options.WriteCanonical ? _store.Create(relative) : Stream.Null);
        var state = new SinkState(sink, relative, hashed, new JsonLineWriter(hashed));
        foreach (string format in _options.Formats)
        {
            IFormatWriter? writer = CreateFormatWriter(format, sink);
            if (writer is not null)
            {
                state.Formats.Add(writer);
            }
        }

        _sinks.Add(sink.Id.Value, state);
    }

    /// <inheritdoc />
    public void Write(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(provenance);
        SinkState state = _sinks[sink.Id.Value];
        state.Count++;
        string stamp = Text.Iso7(record.Record.Timestamp);
        state.First ??= stamp;
        state.Last = stamp;
        WriteCanonical(state, record, stamp);
        var context = new FormatRecord(sink, record.Id, record.Record, _enriched);
        foreach (IFormatWriter format in state.Formats)
        {
            format.Write(in context);
        }

        if (_options.WriteProvenance)
        {
            _provenance ??= new JsonLineWriter(_store.Create("telemetry/canonical/provenance/records.jsonl"));
            Utf8JsonWriter j = _provenance.Begin();
            j.WriteStartObject();
            j.WriteString("rid", record.Id.ToString());
            j.WriteNumber("activity", provenance.Activity);
            j.WriteNumber("action", provenance.Action);
            j.WriteNumber("observation", provenance.Observation);
            j.WriteString("kind", provenance.ActionKind);
            j.WriteString("label", provenance.Label.ToString());
            if (provenance.ScenarioId is not null)
            {
                j.WriteString("scenario", provenance.ScenarioId);
                j.WriteString("step", provenance.StepId);
            }

            j.WriteEndObject();
            _provenance.End();
        }
    }

    /// <inheritdoc />
    public void Complete()
    {
        List<CanonicalSinkSummary> summaries = [];
        StringBuilder digestInput = new();
        long total = 0;
        foreach (SinkState state in _sinks.Values)
        {
            foreach (IFormatWriter format in state.Formats)
            {
                format.Complete();
                format.Dispose();
            }

            state.Json.Dispose();
            string sha = state.Stream.Finish();
            string name = Path.GetFileName(state.Path);
            digestInput.Append(name).Append('\t').Append(sha).Append('\n');
            total += state.Count;
            SinkInfo s = state.Sink;
            summaries.Add(new CanonicalSinkSummary(s.Id.Value, s.Name, s.Source, s.Host, s.Channel, state.Path, state.Count, state.First ?? string.Empty, state.Last ?? string.Empty, sha, s.InitialSequence));
        }

        _provenance?.Dispose();
        string digest = Convert.ToHexStringLower(SHA256.HashData(Text.Utf8.GetBytes(digestInput.ToString())));
        _manifest = new CanonicalManifest([.. summaries], digest, total);
        if (_options.WriteCanonical)
        {
            WriteManifest(_manifest);
        }
    }

    private static string FileNameOf(SinkInfo sink)
        => string.Create(CultureInfo.InvariantCulture, $"{Text.SafeName(sink.Host)}_{Text.SafeName(sink.Channel)}.sink-{sink.Id.Value:D5}.vcd.jsonl");

    private IFormatWriter? CreateFormatWriter(string format, SinkInfo sink)
    {
        string root = "exports/" + _options.Profile + "/" + format + "/";
        string host = Text.SafeName(sink.Host);
        bool windows = sink.Source.StartsWith("windows.", StringComparison.Ordinal);
        switch (format)
        {
            case ExportFormatIds.EvtxXml when windows:
                return new EvtxXmlWriter(_store.Create(root + host + "/" + Text.SafeName(sink.Channel.Replace('/', '%')) + ".xml"));
            case ExportFormatIds.WinlogJsonl when windows:
                return new WinlogJsonlWriter(_store.Create(root + host + "/" + Text.SafeName(sink.Channel) + ".jsonl"));
            case ExportFormatIds.CsvFlat:
                return new CsvFlatWriter(_store.Create(root + sink.Source + "/" + host + "_" + Text.SafeName(sink.Channel) + ".csv"));
            case ExportFormatIds.SyslogFile when sink.Source == SourceIds.FirewallPfSense:
                return new PfSenseSyslogWriter(_store.Create(root + host + "/filter.log"), _options.TimeZone);
            case ExportFormatIds.ZeekTsv when sink.Source == SourceIds.DnsZeek:
                return new ZeekTsvWriter(_store.Create(root + host + "/dns.log"), _options.WindowStart, _options.WindowEnd);
            case ExportFormatIds.ZeekJson when sink.Source == SourceIds.DnsZeek:
                return new ZeekJsonWriter(_store.Create(root + host + "/dns.log"));
            default:
                return null;
        }
    }

    private static void WriteCanonical(SinkState state, SequencedRecord<TelemetryRecord> record, string stamp)
    {
        Utf8JsonWriter j = state.Json.Begin();
        j.WriteStartObject();
        j.WriteString("rid", record.Id.ToString());
        j.WriteNumber("seq", record.Id.Sequence - state.Sink.InitialSequence);
        j.WriteString("src", record.Record.Source);
        j.WriteString("t", stamp);
        j.WriteStartObject("rec");
        switch (record.Record)
        {
            case WindowsEventRecord e:
                j.WriteStartObject("provider");
                j.WriteString("name", e.Provider.Name);
                j.WriteString("guid", Text.Braced(e.Provider.ProviderGuid));
                j.WriteEndObject();
                j.WriteNumber("eventId", e.EventId);
                j.WriteNumber("version", e.Version);
                j.WriteNumber("level", e.Level);
                j.WriteNumber("task", e.Task);
                j.WriteNumber("opcode", e.Opcode);
                j.WriteString("keywords", Text.Hex(e.Keywords));
                j.WriteString("activityId", e.ActivityId);
                j.WriteNumber("eventRecordId", record.Id.Sequence + 1);
                j.WriteStartObject("execution");
                j.WriteNumber("processId", e.ExecutionProcessId);
                j.WriteNumber("threadId", e.ExecutionThreadId);
                j.WriteEndObject();
                j.WriteString("channel", e.Channel);
                j.WriteString("computer", e.Computer);
                j.WriteString("userId", e.UserId);
                j.WriteString("payload", e.PayloadKind.ToString());
                if (e.PayloadKind == EventPayloadKind.UserData)
                {
                    j.WriteString("userDataElement", e.UserDataElement);
                    j.WriteString("userDataNamespace", e.UserDataNamespace);
                }

                j.WriteStartArray("data");
                foreach (KeyValuePair<string, string> pair in e.Data)
                {
                    j.WriteStartArray();
                    j.WriteStringValue(pair.Key);
                    j.WriteStringValue(pair.Value);
                    j.WriteEndArray();
                }

                j.WriteEndArray();
                break;
            case ZeekDnsRecord z:
                j.WriteString("ts", Text.EpochMicros(z.Timestamp));
                j.WriteString("uid", z.Uid);
                j.WriteString("id.orig_h", z.OrigHost);
                j.WriteNumber("id.orig_p", z.OrigPort);
                j.WriteString("id.resp_h", z.RespHost);
                j.WriteNumber("id.resp_p", z.RespPort);
                j.WriteString("proto", z.Proto);
                j.WriteNumber("trans_id", z.TransId);
                j.WriteString("rtt", z.Rtt is { } rtt ? Text.Seconds6(rtt) : null);
                j.WriteString("query", z.Query);
                j.WriteNumber("qtype", z.QType);
                j.WriteString("qtype_name", z.QTypeName);
                if (z.RCode is { } rc)
                {
                    j.WriteNumber("rcode", rc);
                }

                j.WriteString("rcode_name", z.RCodeName);
                j.WriteBoolean("RD", z.RecursionDesired);
                if (z.RecursionAvailable is { } recursionAvailable)
                {
                    j.WriteBoolean("RA", recursionAvailable);
                }

                j.WriteStartArray("answers");
                foreach (string answer in z.Answers)
                {
                    j.WriteStringValue(answer);
                }

                j.WriteEndArray();
                j.WriteStartArray("TTLs");
                foreach (TimeSpan ttl in z.Ttls)
                {
                    j.WriteStringValue(Text.Seconds6(ttl));
                }

                j.WriteEndArray();
                j.WriteBoolean("rejected", z.Rejected);
                break;
            case FirewallLogRecord f:
                j.WriteString("host", f.Host);
                j.WriteNumber("pid", f.ProcessId);
                j.WriteNumber("rule", f.RuleNumber);
                j.WriteNumber("tracker", f.Tracker);
                j.WriteString("interface", f.Interface);
                j.WriteString("reason", f.Reason);
                j.WriteString("action", f.Action);
                j.WriteString("direction", f.Direction);
                j.WriteNumber("ttl", f.Ttl);
                j.WriteNumber("ipId", f.IpId);
                j.WriteString("protocol", f.ProtocolName);
                j.WriteNumber("length", f.Length);
                j.WriteString("src", f.SourceIp);
                j.WriteString("dst", f.DestinationIp);
                j.WriteNumber("srcPort", f.SourcePort);
                j.WriteNumber("dstPort", f.DestinationPort);
                j.WriteNumber("dataLength", f.DataLength);
                j.WriteString("tcpFlags", f.TcpFlags);
                if (f.TcpSequence is { } seq)
                {
                    j.WriteNumber("tcpSeq", seq);
                }

                if (f.TcpWindow is { } window)
                {
                    j.WriteNumber("tcpWindow", window);
                }

                j.WriteString("tcpOptions", f.TcpOptions);
                break;
        }

        j.WriteEndObject();
        j.WriteEndObject();
        state.Json.End();
    }

    private void WriteManifest(CanonicalManifest manifest)
    {
        using Stream stream = _store.Create("telemetry/canonical/manifest.json");
        using Utf8JsonWriter j = new(stream, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        j.WriteStartObject();
        j.WriteString("format", "vcd/1");
        j.WriteString("canonicalDigest", "sha256:" + manifest.CanonicalDigest);
        j.WriteNumber("totalRecords", manifest.TotalRecords);
        j.WriteStartArray("sinks");
        foreach (CanonicalSinkSummary s in manifest.Sinks)
        {
            j.WriteStartObject();
            j.WriteNumber("id", s.SinkId);
            j.WriteString("name", s.Name);
            j.WriteString("source", s.Source);
            j.WriteString("host", s.Host);
            j.WriteString("channel", s.Channel);
            j.WriteNumber("initialSequence", s.InitialSequence);
            j.WriteString("file", s.File);
            j.WriteNumber("records", s.Records);
            j.WriteString("first", s.FirstTimestamp);
            j.WriteString("last", s.LastTimestamp);
            j.WriteString("sha256", s.Sha256);
            j.WriteEndObject();
        }

        j.WriteEndArray();
        j.WriteEndObject();
    }

    private sealed class SinkState
    {
        public SinkState(SinkInfo sink, string path, HashingStream stream, JsonLineWriter json)
        {
            Sink = sink;
            Path = path;
            Stream = stream;
            Json = json;
        }

        public SinkInfo Sink { get; }

        public string Path { get; }

        public HashingStream Stream { get; }

        public JsonLineWriter Json { get; }

        public List<IFormatWriter> Formats { get; } = [];

        public long Count { get; set; }

        public string? First { get; set; }

        public string? Last { get; set; }
    }

    /// <summary>Passes bytes through and computes their SHA-256.</summary>
    private sealed class HashingStream : Stream
    {
        private readonly Stream _inner;
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private string? _digest;

        public HashingStream(Stream inner) => _inner = inner;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public string Finish() => _digest ?? throw new InvalidOperationException("The stream is still open.");

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _hash.AppendData(buffer);
            _inner.Write(buffer);
        }

        public override void Flush() => _inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && _digest is null)
            {
                _digest = Convert.ToHexStringLower(_hash.GetHashAndReset());
                _hash.Dispose();
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
