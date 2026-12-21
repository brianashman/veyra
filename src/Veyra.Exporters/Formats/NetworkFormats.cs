using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Veyra.Core.Primitives;
using Veyra.Core.Telemetry;
using Veyra.Core.Time;

namespace Veyra.Exporters.Formats;

/// <summary>Zeek tab-separated <c>dns.log</c> with the standard header block.</summary>
internal sealed class ZeekTsvWriter : IFormatWriter
{
    private const string Fields = "ts\tuid\tid.orig_h\tid.orig_p\tid.resp_h\tid.resp_p\tproto\ttrans_id\trtt\tquery\tqclass\tqclass_name\tqtype\tqtype_name\trcode\trcode_name\tAA\tTC\tRD\tRA\tZ\tanswers\tTTLs\trejected";
    private const string Types = "time\tstring\taddr\tport\taddr\tport\tenum\tcount\tinterval\tstring\tcount\tstring\tcount\tstring\tcount\tstring\tbool\tbool\tbool\tbool\tcount\tvector[string]\tvector[interval]\tbool";

    private readonly StreamWriter _writer;
    private readonly SimInstant _close;

    public ZeekTsvWriter(Stream stream, SimInstant open, SimInstant close)
    {
        _close = close;
        _writer = Text.Open(stream);
        _writer.Write("#separator \\x09\n#set_separator\t,\n#empty_field\t(empty)\n#unset_field\t-\n#path\tdns\n#open\t");
        _writer.Write(Stamp(open));
        _writer.Write("\n#fields\t");
        _writer.Write(Fields);
        _writer.Write("\n#types\t");
        _writer.Write(Types);
        _writer.Write('\n');
    }

    public static string Stamp(SimInstant instant) => instant.ToDateTimeUtc().ToString("yyyy-MM-dd-HH-mm-ss", CultureInfo.InvariantCulture);

    public void Write(in FormatRecord record)
    {
        if (record.Record is not ZeekDnsRecord z)
        {
            return;
        }

        StringBuilder line = new(256);
        line.Append(Text.EpochMicros(z.Timestamp)).Append('\t').Append(z.Uid).Append('\t').Append(z.OrigHost).Append('\t').Append(Text.Num(z.OrigPort)).Append('\t')
            .Append(z.RespHost).Append('\t').Append(Text.Num(z.RespPort)).Append('\t').Append(z.Proto).Append('\t').Append(Text.Num(z.TransId)).Append('\t')
            .Append(z.Rtt is { } rtt ? Text.Seconds6(rtt) : "-").Append('\t').Append(z.Query).Append("\t1\tC_INTERNET\t").Append(Text.Num(z.QType)).Append('\t').Append(z.QTypeName).Append('\t')
            .Append(z.RCode is { } rc ? Text.Num(rc) : "-").Append('\t').Append(z.RCodeName ?? "-").Append("\tF\tF\t").Append(z.RecursionDesired ? 'T' : 'F').Append('\t')
            .Append(z.RecursionAvailable is { } ra ? (ra ? 'T' : 'F') : '-').Append("\t0\t");
        if (z.Answers.IsEmpty)
        {
            line.Append('-').Append("\t-");
        }
        else
        {
            line.AppendJoin(',', z.Answers).Append('\t');
            for (int i = 0; i < z.Ttls.Length; i++)
            {
                if (i > 0)
                {
                    line.Append(',');
                }

                line.Append(Text.Seconds6(z.Ttls[i]));
            }
        }

        line.Append('\t').Append(z.Rejected ? 'T' : 'F').Append('\n');
        _writer.Write(line.ToString());
    }

    public void Complete()
    {
        _writer.Write("#close\t");
        _writer.Write(Stamp(_close));
        _writer.Write('\n');
    }

    public void Dispose() => _writer.Dispose();
}

/// <summary>Zeek JSON <c>dns.log</c> (one object per line, <c>ts</c> as epoch seconds).</summary>
internal sealed class ZeekJsonWriter : IFormatWriter
{
    private readonly JsonLineWriter _lines;

    public ZeekJsonWriter(Stream stream) => _lines = new JsonLineWriter(stream);

    public void Write(in FormatRecord record)
    {
        if (record.Record is not ZeekDnsRecord z)
        {
            return;
        }

        Utf8JsonWriter j = _lines.Begin();
        j.WriteStartObject();
        j.WritePropertyName("ts");
        j.WriteRawValue(Text.EpochMicros(z.Timestamp));
        j.WriteString("uid", z.Uid);
        j.WriteString("id.orig_h", z.OrigHost);
        j.WriteNumber("id.orig_p", z.OrigPort);
        j.WriteString("id.resp_h", z.RespHost);
        j.WriteNumber("id.resp_p", z.RespPort);
        j.WriteString("proto", z.Proto);
        j.WriteNumber("trans_id", z.TransId);
        if (z.Rtt is { } rtt)
        {
            j.WritePropertyName("rtt");
            j.WriteRawValue(Text.Seconds6(rtt));
        }

        j.WriteString("query", z.Query);
        j.WriteNumber("qclass", 1);
        j.WriteString("qclass_name", "C_INTERNET");
        j.WriteNumber("qtype", z.QType);
        j.WriteString("qtype_name", z.QTypeName);
        if (z.RCode is { } rc)
        {
            j.WriteNumber("rcode", rc);
            j.WriteString("rcode_name", z.RCodeName);
        }

        j.WriteBoolean("AA", false);
        j.WriteBoolean("TC", false);
        j.WriteBoolean("RD", z.RecursionDesired);
        if (z.RecursionAvailable is { } ra)
        {
            j.WriteBoolean("RA", ra);
        }

        j.WriteNumber("Z", 0);
        if (!z.Answers.IsEmpty)
        {
            j.WriteStartArray("answers");
            foreach (string answer in z.Answers)
            {
                j.WriteStringValue(answer);
            }

            j.WriteEndArray();
            j.WriteStartArray("TTLs");
            foreach (TimeSpan ttl in z.Ttls)
            {
                j.WriteRawValue(Text.Seconds6(ttl));
            }

            j.WriteEndArray();
        }

        j.WriteBoolean("rejected", z.Rejected);
        if (record.Enriched)
        {
            j.WriteString("veyra.record_id", record.Id.ToString());
            j.WriteString("veyra.sink", record.Sink.Name);
        }

        j.WriteEndObject();
        _lines.End();
    }

    public void Complete()
    {
    }

    public void Dispose() => _lines.Dispose();
}

/// <summary>pfSense syslog file (RFC 3164 framing, local device time) carrying <c>filterlog</c> CSV.</summary>
internal sealed class PfSenseSyslogWriter : IFormatWriter
{
    private static readonly string[] _months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private readonly StreamWriter _writer;
    private readonly TimeZoneRules _zone;

    public PfSenseSyslogWriter(Stream stream, TimeZoneRules zone)
    {
        _writer = Text.Open(stream);
        _zone = zone;
    }

    public void Write(in FormatRecord record)
    {
        if (record.Record is not FirewallLogRecord f)
        {
            return;
        }

        (DateOnly date, TimeOnly time, _) = _zone.ToLocal(f.Timestamp);
        bool tcp = f.ProtocolName == "tcp";
        StringBuilder line = new(256);
        line.Append("<134>").Append(_months[date.Month - 1]).Append(' ').Append(date.Day.ToString(CultureInfo.InvariantCulture).PadLeft(2, ' ')).Append(' ')
            .Append(time.Hour.ToString("00", CultureInfo.InvariantCulture)).Append(':').Append(time.Minute.ToString("00", CultureInfo.InvariantCulture)).Append(':').Append(time.Second.ToString("00", CultureInfo.InvariantCulture))
            .Append(' ').Append(f.Host).Append(" filterlog[").Append(Text.Num(f.ProcessId)).Append("]: ")
            .Append(Text.Num(f.RuleNumber)).Append(",,,").Append(Text.Num(f.Tracker)).Append(',').Append(f.Interface).Append(',').Append(f.Reason).Append(',').Append(f.Action).Append(',').Append(f.Direction)
            .Append(",4,0x0,,").Append(Text.Num(f.Ttl)).Append(',').Append(Text.Num(f.IpId)).Append(",0,").Append(tcp ? "DF" : "none").Append(',').Append(tcp ? "6,tcp" : "17,udp").Append(',').Append(Text.Num(f.Length)).Append(',')
            .Append(f.SourceIp).Append(',').Append(f.DestinationIp).Append(',').Append(Text.Num(f.SourcePort)).Append(',').Append(Text.Num(f.DestinationPort)).Append(',').Append(Text.Num(f.DataLength));
        if (tcp)
        {
            line.Append(',').Append(f.TcpFlags).Append(',').Append(Text.Num(f.TcpSequence ?? 0)).Append(",,").Append(Text.Num(f.TcpWindow ?? 0)).Append(",,").Append(f.TcpOptions);
        }

        line.Append('\n');
        _writer.Write(line.ToString());
    }

    public void Complete() => _writer.Flush();

    public void Dispose() => _writer.Dispose();
}
