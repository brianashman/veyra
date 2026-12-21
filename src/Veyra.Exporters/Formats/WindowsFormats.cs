using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Veyra.Core.Telemetry;
using nietras.SeparatedValues;

namespace Veyra.Exporters.Formats;

/// <summary>Windows event XML in the Event Viewer "Save All Events As XML" shape: one file per host and channel.</summary>
internal sealed class EvtxXmlWriter : IFormatWriter
{
    private readonly StreamWriter _writer;

    public EvtxXmlWriter(Stream stream)
    {
        _writer = Text.Open(stream);
        _writer.Write("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n<Events>\n");
    }

    public void Write(in FormatRecord record)
    {
        if (record.Record is not WindowsEventRecord e)
        {
            return;
        }

        StreamWriter w = _writer;
        w.Write("<Event xmlns=\"http://schemas.microsoft.com/win/2004/08/events/event\"");
        if (record.Enriched)
        {
            w.Write(" veyra.record_id=\"");
            w.Write(record.Id.ToString());
            w.Write('"');
        }

        w.Write("><System><Provider Name=\"");
        w.Write(Text.XmlEscape(e.Provider.Name));
        w.Write("\" Guid=\"");
        w.Write(Text.Braced(e.Provider.ProviderGuid));
        w.Write("\" /><EventID>");
        w.Write(Text.Num(e.EventId));
        w.Write("</EventID><Version>");
        w.Write(Text.Num(e.Version));
        w.Write("</Version><Level>");
        w.Write(Text.Num(e.Level));
        w.Write("</Level><Task>");
        w.Write(Text.Num(e.Task));
        w.Write("</Task><Opcode>");
        w.Write(Text.Num(e.Opcode));
        w.Write("</Opcode><Keywords>");
        w.Write(Text.Hex(e.Keywords));
        w.Write("</Keywords><TimeCreated SystemTime=\"");
        w.Write(Text.Iso7(e.Timestamp));
        w.Write("\" /><EventRecordID>");
        w.Write(Text.Num(record.Id.Sequence + 1));
        w.Write("</EventRecordID>");
        if (e.ActivityId is { } activity)
        {
            w.Write("<Correlation ActivityID=\"");
            w.Write(activity);
            w.Write("\" />");
        }
        else
        {
            w.Write("<Correlation />");
        }

        w.Write("<Execution ProcessID=\"");
        w.Write(Text.Num(e.ExecutionProcessId));
        w.Write("\" ThreadID=\"");
        w.Write(Text.Num(e.ExecutionThreadId));
        w.Write("\" /><Channel>");
        w.Write(Text.XmlEscape(e.Channel));
        w.Write("</Channel><Computer>");
        w.Write(Text.XmlEscape(e.Computer));
        w.Write("</Computer>");
        if (e.UserId is { } user)
        {
            w.Write("<Security UserID=\"");
            w.Write(user);
            w.Write("\" />");
        }
        else
        {
            w.Write("<Security />");
        }

        w.Write("</System>");
        if (e.PayloadKind == EventPayloadKind.EventData)
        {
            w.Write("<EventData>");
            foreach (System.Collections.Generic.KeyValuePair<string, string> pair in e.Data)
            {
                if (pair.Value.Length == 0)
                {
                    w.Write("<Data Name=\"");
                    w.Write(pair.Key);
                    w.Write("\" />");
                }
                else
                {
                    w.Write("<Data Name=\"");
                    w.Write(pair.Key);
                    w.Write("\">");
                    w.Write(Text.XmlEscape(pair.Value));
                    w.Write("</Data>");
                }
            }

            w.Write("</EventData>");
        }
        else
        {
            w.Write("<UserData><");
            w.Write(e.UserDataElement);
            w.Write(" xmlns=\"");
            w.Write(e.UserDataNamespace);
            w.Write("\">");
            foreach (System.Collections.Generic.KeyValuePair<string, string> pair in e.Data)
            {
                w.Write('<');
                w.Write(pair.Key);
                w.Write('>');
                w.Write(Text.XmlEscape(pair.Value));
                w.Write("</");
                w.Write(pair.Key);
                w.Write('>');
            }

            w.Write("</");
            w.Write(e.UserDataElement);
            w.Write("></UserData>");
        }

        w.Write("</Event>\n");
    }

    public void Complete() => _writer.Write("</Events>\n");

    public void Dispose() => _writer.Dispose();
}

/// <summary>ECS-aligned Windows event JSON lines.</summary>
internal sealed class WinlogJsonlWriter : IFormatWriter
{
    private readonly JsonLineWriter _lines;

    public WinlogJsonlWriter(Stream stream) => _lines = new JsonLineWriter(stream);

    public void Write(in FormatRecord record)
    {
        if (record.Record is not WindowsEventRecord e)
        {
            return;
        }

        Utf8JsonWriter j = _lines.Begin();
        j.WriteStartObject();
        j.WriteString("@timestamp", Text.Iso7(e.Timestamp));
        j.WriteStartObject("event");
        j.WriteString("code", Text.Num(e.EventId));
        j.WriteString("provider", e.Provider.Name);
        j.WriteString("kind", "event");
        j.WriteEndObject();
        j.WriteStartObject("host");
        j.WriteString("name", e.Computer);
        j.WriteEndObject();
        j.WriteStartObject("winlog");
        j.WriteString("channel", e.Channel);
        j.WriteString("computer_name", e.Computer);
        j.WriteString("event_id", Text.Num(e.EventId));
        j.WriteString("provider_name", e.Provider.Name);
        j.WriteString("provider_guid", Text.Braced(e.Provider.ProviderGuid));
        j.WriteString("record_id", Text.Num(record.Id.Sequence + 1));
        j.WriteNumber("version", e.Version);
        j.WriteNumber("task", e.Task);
        j.WriteNumber("opcode", e.Opcode);
        j.WriteNumber("level", e.Level);
        j.WriteString("keywords", Text.Hex(e.Keywords));
        if (e.ActivityId is { } activity)
        {
            j.WriteString("activity_id", activity);
        }

        j.WriteStartObject("process");
        j.WriteNumber("pid", e.ExecutionProcessId);
        j.WriteStartObject("thread");
        j.WriteNumber("id", e.ExecutionThreadId);
        j.WriteEndObject();
        j.WriteEndObject();
        if (e.UserId is { } user)
        {
            j.WriteStartObject("user");
            j.WriteString("identifier", user);
            j.WriteEndObject();
        }

        j.WriteStartObject(e.PayloadKind == EventPayloadKind.EventData ? "event_data" : "user_data");
        foreach (System.Collections.Generic.KeyValuePair<string, string> pair in e.Data)
        {
            j.WriteString(pair.Key, pair.Value);
        }

        j.WriteEndObject();
        j.WriteEndObject();
        if (record.Enriched)
        {
            j.WriteStartObject("veyra");
            j.WriteString("record_id", record.Id.ToString());
            j.WriteString("sink", record.Sink.Name);
            j.WriteEndObject();
        }

        j.WriteEndObject();
        _lines.End();
    }

    public void Complete()
    {
    }

    public void Dispose() => _lines.Dispose();
}

/// <summary>One flat CSV per sink, written with Sep. Payload fields are a JSON object in the <c>data</c> column.</summary>
internal sealed class CsvFlatWriter : IFormatWriter
{
    private readonly SepWriter _writer;
    private readonly Stream _stream;

    public CsvFlatWriter(Stream stream)
    {
        _stream = stream;
        _writer = new SepWriterOptions(Sep.New(',')) { WriteHeader = true, DisableColCountCheck = true, Escape = true }.To(new CrDroppingStream(stream));
    }

    public void Write(in FormatRecord record)
    {
        using SepWriter.Row row = _writer.NewRow();
        row["timestamp"].Set(Text.Iso7(record.Record.Timestamp));
        row["source"].Set(record.Record.Source);
        row["host"].Set(record.Sink.Host);
        row["channel"].Set(record.Sink.Channel);
        row["record_id"].Set(Text.Num(record.Id.Sequence + 1));
        switch (record.Record)
        {
            case WindowsEventRecord e:
                row["event_id"].Set(Text.Num(e.EventId));
                row["provider"].Set(e.Provider.Name);
                row["version"].Set(Text.Num(e.Version));
                row["level"].Set(Text.Num(e.Level));
                row["task"].Set(Text.Num(e.Task));
                row["opcode"].Set(Text.Num(e.Opcode));
                row["keywords"].Set(Text.Hex(e.Keywords));
                row["activity_id"].Set(e.ActivityId ?? string.Empty);
                row["process_id"].Set(Text.Num(e.ExecutionProcessId));
                row["thread_id"].Set(Text.Num(e.ExecutionThreadId));
                row["user_id"].Set(e.UserId ?? string.Empty);
                row["data"].Set(DataJson(e));
                break;
            case ZeekDnsRecord z:
                row["summary"].Set(string.Create(CultureInfo.InvariantCulture, $"{z.OrigHost}:{z.OrigPort} -> {z.RespHost}:{z.RespPort} {z.QTypeName} {z.Query} {z.RCodeName ?? "-"} {string.Join(',', z.Answers)}"));
                row["uid"].Set(z.Uid);
                break;
            case FirewallLogRecord f:
                row["summary"].Set(string.Create(CultureInfo.InvariantCulture, $"{f.Action} {f.Direction} {f.ProtocolName} {f.SourceIp}:{f.SourcePort} -> {f.DestinationIp}:{f.DestinationPort} rule {f.RuleNumber} on {f.Interface}"));
                break;
        }

        if (record.Enriched)
        {
            row["veyra.record_id"].Set(record.Id.ToString());
            row["veyra.sink"].Set(record.Sink.Name);
        }
    }

    public void Complete() => _writer.Flush();

    public void Dispose()
    {
        _writer.Dispose();
        _stream.Dispose();
    }

    private static string DataJson(WindowsEventRecord e)
    {
        System.Buffers.ArrayBufferWriter<byte> buffer = new(256);
        using (Utf8JsonWriter j = new(buffer))
        {
            j.WriteStartObject();
            foreach (System.Collections.Generic.KeyValuePair<string, string> pair in e.Data)
            {
                j.WriteString(pair.Key, pair.Value);
            }

            j.WriteEndObject();
        }

        return Text.Utf8.GetString(buffer.WrittenSpan);
    }
}

/// <summary>
/// Drops carriage returns so CSV output has LF line endings on every OS (Sep writes the platform newline). Field values never
/// contain raw CR: payloads are JSON-escaped and all other columns are single-line.
/// </summary>
internal sealed class CrDroppingStream : Stream
{
    private readonly Stream _inner;

    public CrDroppingStream(Stream inner) => _inner = inner;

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

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        int start = 0;
        for (int i = 0; i < buffer.Length; i++)
        {
            if (buffer[i] == (byte)'\r')
            {
                _inner.Write(buffer[start..i]);
                start = i + 1;
            }
        }

        _inner.Write(buffer[start..]);
    }

    public override void Flush() => _inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
