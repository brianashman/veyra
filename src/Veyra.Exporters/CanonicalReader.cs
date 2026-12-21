using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;

namespace Veyra.Exporters;

/// <summary>Reads the canonical <c>vcd/1</c> dataset back into records and writes exports from it.</summary>
public static class CanonicalReader
{
    /// <summary>Reads the sinks listed in <c>telemetry/canonical/manifest.json</c>.</summary>
    /// <param name="manifest">The manifest document.</param>
    /// <returns>Sink descriptions with their relative file paths, in manifest order.</returns>
    public static ImmutableArray<(SinkInfo Sink, string File)> ReadSinks(Stream manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        using var document = JsonDocument.Parse(manifest);
        string format = document.RootElement.GetProperty("format").GetString()!;
        if (!format.StartsWith("vcd/", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Unsupported canonical format: " + format);
        }

        List<(SinkInfo, string)> sinks = [];
        foreach (JsonElement s in document.RootElement.GetProperty("sinks").EnumerateArray())
        {
            sinks.Add((
                new SinkInfo(new SinkId(s.GetProperty("id").GetUInt32()), s.GetProperty("name").GetString()!, s.GetProperty("source").GetString()!, s.GetProperty("host").GetString()!, s.GetProperty("channel").GetString()!, s.GetProperty("initialSequence").GetInt64()),
                s.GetProperty("file").GetString()!));
        }

        return [.. sinks];
    }

    /// <summary>Reads the records of one sink file in order.</summary>
    /// <param name="sink">The sink.</param>
    /// <param name="file">The sink file stream (uncompressed UTF-8 JSON lines).</param>
    /// <returns>The records.</returns>
    public static IEnumerable<SequencedRecord<TelemetryRecord>> ReadRecords(SinkInfo sink, Stream file)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(file);
        using var reader = new StreamReader(file, new System.Text.UTF8Encoding(false));
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length == 0)
            {
                continue;
            }

            using var document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            string source = root.GetProperty("src").GetString()!;
            var stamp = SimInstant.Parse(root.GetProperty("t").GetString()!);
            var id = RecordId.Create(sink.Id, sink.InitialSequence + root.GetProperty("seq").GetInt64());
            TelemetryRecord record = Parse(source, stamp, root.GetProperty("rec"));
            yield return new SequencedRecord<TelemetryRecord>(id, stamp, record);
        }
    }

    /// <summary>Exports a canonical dataset through <paramref name="writer"/> (which must not write canonical output itself).</summary>
    /// <param name="openRelative">Opens a file of the run by relative path.</param>
    /// <param name="writer">The export writer.</param>
    public static void ExportTo(Func<string, Stream> openRelative, RunOutputWriter writer)
    {
        ArgumentNullException.ThrowIfNull(openRelative);
        ArgumentNullException.ThrowIfNull(writer);
        ImmutableArray<(SinkInfo Sink, string File)> sinks;
        using (Stream manifest = openRelative("telemetry/canonical/manifest.json"))
        {
            sinks = ReadSinks(manifest);
        }

        foreach ((SinkInfo sink, _) in sinks)
        {
            writer.DeclareSink(sink);
        }

        ProvenanceEntry none = new(default, 0, 0, 0, string.Empty, CausalLabel.Benign, null, null);
        foreach ((SinkInfo sink, string file) in sinks)
        {
            using Stream stream = openRelative(file);
            foreach (SequencedRecord<TelemetryRecord> record in ReadRecords(sink, stream))
            {
                writer.Write(sink, record, none);
            }
        }

        writer.Complete();
    }

    private static TelemetryRecord Parse(string source, SimInstant stamp, JsonElement rec)
    {
        if (source.StartsWith("windows.", StringComparison.Ordinal))
        {
            JsonElement provider = rec.GetProperty("provider");
            bool userData = rec.GetProperty("payload").GetString() == nameof(EventPayloadKind.UserData);
            List<KeyValuePair<string, string>> data = [];
            foreach (JsonElement pair in rec.GetProperty("data").EnumerateArray())
            {
                data.Add(new KeyValuePair<string, string>(pair[0].GetString()!, pair[1].GetString()!));
            }

            return new WindowsEventRecord
            {
                Source = source,
                Timestamp = stamp,
                Provider = new EventProvider(provider.GetProperty("name").GetString()!, provider.GetProperty("guid").GetString()!),
                EventId = rec.GetProperty("eventId").GetUInt16(),
                Version = rec.GetProperty("version").GetByte(),
                Level = rec.GetProperty("level").GetByte(),
                Task = rec.GetProperty("task").GetUInt16(),
                Opcode = rec.GetProperty("opcode").GetByte(),
                Keywords = ulong.Parse(rec.GetProperty("keywords").GetString()!.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                ActivityId = rec.GetProperty("activityId").GetString(),
                ExecutionProcessId = rec.GetProperty("execution").GetProperty("processId").GetUInt32(),
                ExecutionThreadId = rec.GetProperty("execution").GetProperty("threadId").GetUInt32(),
                Channel = rec.GetProperty("channel").GetString()!,
                Computer = rec.GetProperty("computer").GetString()!,
                UserId = rec.GetProperty("userId").GetString(),
                PayloadKind = userData ? EventPayloadKind.UserData : EventPayloadKind.EventData,
                UserDataElement = userData ? rec.GetProperty("userDataElement").GetString() : null,
                UserDataNamespace = userData ? rec.GetProperty("userDataNamespace").GetString() : null,
                Data = [.. data],
            };
        }

        if (source == SourceIds.DnsZeek)
        {
            List<string> answers = [];
            foreach (JsonElement a in rec.GetProperty("answers").EnumerateArray())
            {
                answers.Add(a.GetString()!);
            }

            List<TimeSpan> ttls = [];
            foreach (JsonElement t in rec.GetProperty("TTLs").EnumerateArray())
            {
                ttls.Add(ParseSeconds(t.GetString()!));
            }

            return new ZeekDnsRecord
            {
                Source = source,
                Timestamp = stamp,
                Uid = rec.GetProperty("uid").GetString()!,
                OrigHost = rec.GetProperty("id.orig_h").GetString()!,
                OrigPort = rec.GetProperty("id.orig_p").GetInt32(),
                RespHost = rec.GetProperty("id.resp_h").GetString()!,
                RespPort = rec.GetProperty("id.resp_p").GetInt32(),
                Proto = rec.GetProperty("proto").GetString()!,
                TransId = rec.GetProperty("trans_id").GetInt32(),
                Rtt = rec.GetProperty("rtt").GetString() is { } rtt ? ParseSeconds(rtt) : null,
                Query = rec.GetProperty("query").GetString()!,
                QType = rec.GetProperty("qtype").GetInt32(),
                QTypeName = rec.GetProperty("qtype_name").GetString()!,
                RCode = rec.TryGetProperty("rcode", out JsonElement rcode) ? rcode.GetInt32() : null,
                RCodeName = rec.GetProperty("rcode_name").GetString(),
                RecursionDesired = rec.GetProperty("RD").GetBoolean(),
                RecursionAvailable = rec.TryGetProperty("RA", out JsonElement ra) ? ra.GetBoolean() : null,
                Answers = [.. answers],
                Ttls = [.. ttls],
                Rejected = rec.GetProperty("rejected").GetBoolean(),
            };
        }

        if (source == SourceIds.FirewallPfSense)
        {
            return new FirewallLogRecord
            {
                Source = source,
                Timestamp = stamp,
                Host = rec.GetProperty("host").GetString()!,
                ProcessId = rec.GetProperty("pid").GetInt32(),
                RuleNumber = rec.GetProperty("rule").GetInt32(),
                Tracker = rec.GetProperty("tracker").GetInt64(),
                Interface = rec.GetProperty("interface").GetString()!,
                Reason = rec.GetProperty("reason").GetString()!,
                Action = rec.GetProperty("action").GetString()!,
                Direction = rec.GetProperty("direction").GetString()!,
                Ttl = rec.GetProperty("ttl").GetInt32(),
                IpId = rec.GetProperty("ipId").GetInt32(),
                ProtocolName = rec.GetProperty("protocol").GetString()!,
                Length = rec.GetProperty("length").GetInt32(),
                SourceIp = rec.GetProperty("src").GetString()!,
                DestinationIp = rec.GetProperty("dst").GetString()!,
                SourcePort = rec.GetProperty("srcPort").GetInt32(),
                DestinationPort = rec.GetProperty("dstPort").GetInt32(),
                DataLength = rec.GetProperty("dataLength").GetInt32(),
                TcpFlags = rec.GetProperty("tcpFlags").GetString(),
                TcpSequence = rec.TryGetProperty("tcpSeq", out JsonElement seq) ? seq.GetInt64() : null,
                TcpWindow = rec.TryGetProperty("tcpWindow", out JsonElement window) ? window.GetInt32() : null,
                TcpOptions = rec.GetProperty("tcpOptions").GetString(),
            };
        }

        throw new InvalidDataException("Unknown source in canonical record: " + source);
    }

    private static TimeSpan ParseSeconds(string text)
    {
        int dot = text.IndexOf('.', StringComparison.Ordinal);
        long seconds = long.Parse(dot < 0 ? text : text[..dot], CultureInfo.InvariantCulture);
        long micros = dot < 0 ? 0 : long.Parse(text[(dot + 1)..], CultureInfo.InvariantCulture);
        return TimeSpan.FromTicks((seconds * 1_000_000 + micros) * 10);
    }
}
