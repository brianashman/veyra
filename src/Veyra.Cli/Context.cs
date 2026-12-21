using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Spectre.Console;

namespace Veyra.Cli;

/// <summary>Exit codes of the CLI contract.</summary>
internal static class ExitCodes
{
    public const int Success = 0;
    public const int Failed = 1;
    public const int Usage = 2;
    public const int ValidationFailed = 3;
    public const int NotFound = 4;
    public const int Refused = 5;
    public const int Cancelled = 130;
}

/// <summary>A diagnostic reported with a result (<c>veyra.cli/1</c> shape).</summary>
internal sealed record CliDiagnostic(string Code, string Severity, string Message, string? Help = null);

/// <summary>Global options and result rendering shared by all commands.</summary>
internal sealed class CliContext
{
    private static readonly JsonWriterOptions _jsonOptions = new() { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly List<CliDiagnostic> _diagnostics = [];

    public CliContext(string dataDir, bool json, bool noColor, bool noInput, bool yes, string progress, bool quiet)
    {
        DataDirectory = dataDir;
        Json = json;
        NoInput = noInput;
        Yes = yes;
        Progress = progress;
        Quiet = quiet;
        Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = noColor || json || System.Console.IsOutputRedirected ? AnsiSupport.No : AnsiSupport.Detect,
            ColorSystem = noColor || json || System.Console.IsOutputRedirected ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect,
            Out = new AnsiConsoleOutput(System.Console.Out),
        });
        if (System.Console.IsOutputRedirected)
        {
            Console.Profile.Width = 240; // files and pipes have no width; do not wrap at 80
        }
    }

    /// <summary>Writes a line exactly as given: no markup and no wrapping, so that paths can be copied.</summary>
    public static void Line(string text = "") => System.Console.Out.WriteLine(text);

    public string DataDirectory { get; }

    public bool Json { get; }

    public bool NoInput { get; }

    public bool Yes { get; }

    public string Progress { get; }

    public bool Quiet { get; }

    public IAnsiConsole Console { get; }

    public string RunsDirectory => Path.Combine(DataDirectory, "runs");

    public string CatalogPath => Path.Combine(DataDirectory, "catalog.db");

    public void Diagnostic(CliDiagnostic diagnostic) => _diagnostics.Add(diagnostic);

    /// <summary>Writes a progress line to standard error unless disabled.</summary>
    public void Step(string message)
    {
        if (Progress is "none" || Quiet)
        {
            return;
        }

        if (Progress == "json")
        {
            System.Console.Error.WriteLine("{\"schema\":\"veyra.progress/1\",\"stage\":" + JsonSerializer.Serialize(message, CliJson.Default.String) + "}");
        }
        else
        {
            System.Console.Error.WriteLine(message);
        }
    }

    /// <summary>Completes a command with a result document (JSON) or human text.</summary>
    public int Ok(string command, Action<Utf8JsonWriter> data, Action human, int exitCode = ExitCodes.Success)
    {
        if (Json)
        {
            WriteEnvelope(command, ok: exitCode == ExitCodes.Success, data);
        }
        else
        {
            human();
            foreach (CliDiagnostic d in _diagnostics)
            {
                System.Console.Error.WriteLine(d.Severity + " " + d.Code + ": " + d.Message);
            }
        }

        return exitCode;
    }

    /// <summary>Completes a command with an error.</summary>
    public int Fail(string command, int exitCode, string code, string message, string? help = null)
    {
        _diagnostics.Add(new CliDiagnostic(code, "error", message, help));
        if (Json)
        {
            WriteEnvelope(command, ok: false, _ => { });
        }
        else
        {
            System.Console.Error.WriteLine("error " + code + ": " + message);
            if (help is not null)
            {
                System.Console.Error.WriteLine("help: " + help);
            }
        }

        return exitCode;
    }

    private void WriteEnvelope(string command, bool ok, Action<Utf8JsonWriter> data)
    {
        ArrayBufferWriter<byte> buffer = new(1024);
        using (Utf8JsonWriter j = new(buffer, _jsonOptions))
        {
            j.WriteStartObject();
            j.WriteString("schema", "veyra.cli/1");
            j.WriteString("command", command);
            j.WriteBoolean("ok", ok);
            j.WritePropertyName("data");
            j.WriteStartObject();
            data(j);
            j.WriteEndObject();
            j.WriteStartArray("diagnostics");
            foreach (CliDiagnostic d in _diagnostics)
            {
                j.WriteStartObject();
                j.WriteString("code", d.Code);
                j.WriteString("severity", d.Severity);
                j.WriteString("message", d.Message);
                if (d.Help is not null)
                {
                    j.WriteString("help", d.Help);
                }

                j.WriteEndObject();
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }

        using Stream stdout = System.Console.OpenStandardOutput();
        stdout.Write(buffer.WrittenSpan);
        stdout.WriteByte((byte)'\n');
    }
}

/// <summary>Minimal source-generated serializer context for the few plain strings the CLI serializes.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class CliJson : System.Text.Json.Serialization.JsonSerializerContext
{
}

internal static class Text
{
    public static string Escape(string value) => Markup.Escape(value);

    public static string Utf8Lossless(string value) => Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(value));
}
