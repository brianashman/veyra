using System;
using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Veyra.Core.Primitives;
using Veyra.Core.Telemetry;

namespace Veyra.Exporters.Formats;

internal readonly record struct FormatRecord(SinkInfo Sink, RecordId Id, TelemetryRecord Record, bool Enriched);

internal interface IFormatWriter : IDisposable
{
    void Write(in FormatRecord record);

    void Complete();
}

internal static class Text
{
    public static readonly UTF8Encoding Utf8 = new(false);

    public static StreamWriter Open(Stream stream) => new(stream, Utf8, 16 * 1024, leaveOpen: false) { NewLine = "\n" };

    public static string Iso7(SimInstant instant)
    {
        DateTime utc = instant.ToDateTimeUtc();
        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
    }

    public static string Hex(ulong value) => "0x" + value.ToString("x", CultureInfo.InvariantCulture);

    public static string Braced(string guid) => guid.StartsWith('{') ? guid : "{" + guid.ToUpperInvariant() + "}";

    public static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    public static string SafeName(string text)
    {
        StringBuilder builder = new(text.Length);
        foreach (char c in text)
        {
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-');
        }

        return builder.ToString();
    }

    public static string XmlEscape(string text)
    {
        if (text.AsSpan().IndexOfAny("&<>\"'\r\n\t".AsSpan()) < 0)
        {
            return text;
        }

        StringBuilder builder = new(text.Length + 16);
        foreach (char c in text)
        {
            switch (c)
            {
                case '&': builder.Append("&amp;"); break;
                case '<': builder.Append("&lt;"); break;
                case '>': builder.Append("&gt;"); break;
                case '"': builder.Append("&quot;"); break;
                case '\'': builder.Append("&apos;"); break;
                case '\r': builder.Append("&#13;"); break;
                default: builder.Append(c); break;
            }
        }

        return builder.ToString();
    }

    public static double EpochSeconds(SimInstant instant) => (instant.UtcTicks - SimInstant.UnixEpoch.UtcTicks) / 10_000_000d;

    /// <summary>Formats epoch seconds with microsecond precision using integer arithmetic only.</summary>
    public static string EpochMicros(SimInstant instant)
    {
        long micros = (instant.UtcTicks - SimInstant.UnixEpoch.UtcTicks) / 10;
        return string.Create(CultureInfo.InvariantCulture, $"{micros / 1_000_000}.{micros % 1_000_000:D6}");
    }

    public static string Seconds6(TimeSpan span)
    {
        long micros = span.Ticks / 10;
        return string.Create(CultureInfo.InvariantCulture, $"{micros / 1_000_000}.{micros % 1_000_000:D6}");
    }
}

/// <summary>Writes one JSON value per line using a reusable buffer.</summary>
internal sealed class JsonLineWriter : IDisposable
{
    private static readonly JsonWriterOptions _options = new() { Indented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, SkipValidation = true };

    private readonly Stream _stream;
    private readonly ArrayBufferWriter<byte> _buffer = new(1024);
    private readonly Utf8JsonWriter _writer;

    public JsonLineWriter(Stream stream)
    {
        _stream = stream;
        _writer = new Utf8JsonWriter(_buffer, _options);
    }

    public Utf8JsonWriter Begin()
    {
        _buffer.Clear();
        _writer.Reset(_buffer);
        return _writer;
    }

    public void End()
    {
        _writer.Flush();
        _stream.Write(_buffer.WrittenSpan);
        _stream.WriteByte((byte)'\n');
    }

    public void Dispose()
    {
        _writer.Dispose();
        _stream.Dispose();
    }
}
