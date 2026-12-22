using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Veyra.Cli.Commands;

/// <summary>A named set of `generate` options. Options given on the command line always win over the preset.</summary>
internal sealed record Preset(
    string Name,
    string Purpose,
    string Description,
    string Scenario,
    int Employees,
    int Days,
    int WarmUpDays,
    string? Posture,
    ImmutableArray<string> Exports,
    ImmutableArray<string> Bundles,
    ImmutableArray<string> Parameters,
    ulong? Seed,
    bool BuiltIn);

/// <summary>Built-in presets and the user's own presets (<c>presets.json</c> in the data directory).</summary>
internal static class PresetStore
{
    private const string FileName = "presets.json";

    public static ImmutableArray<Preset> BuiltIn { get; } =
    [
        Make("minimal", "fastest run", "Smallest run: one administrator session, finished in about a second", "admin-discovery-troubleshooting", 8, 3, 1, null, ["native:evtx-xml", "native:zeek-tsv", "native:syslog-file"], [], []),
        Make("password-spray", "sign-in case", "One sign-in investigation, a good first case; includes CSV files that open in a spreadsheet", "rdp-password-spray", 12, 7, 1, null, ["native:evtx-xml", "native:csv-flat", "native:zeek-tsv", "native:syslog-file"], [], []),
        Make("account-lockouts", "lockout case", "Why does this account keep locking?", "stale-mobile-lockouts", 10, 5, 1, null, ["native:evtx-xml", "native:csv-flat", "native:zeek-tsv", "native:syslog-file"], [], []),
        Make("handout-bundles", "ZIPs to share", "Builds a learner ZIP and an instructor ZIP", "rdp-password-spray", 25, 7, 3, null, ["native:evtx-xml", "native:csv-flat", "native:zeek-tsv", "native:syslog-file"], ["learner", "instructor"], []),
        Make("siem-json", "log ingestion", "JSON lines with the richest logging, for loading into your own SIEM or scripts", "rdp-password-spray", 15, 7, 1, "verbose-lab", ["enriched:winlog-jsonl", "enriched:zeek-json", "enriched:syslog-file"], [], []),
        Make("low-visibility", "limited logging", "Default Windows logging only, two weeks of noise and a longer attack", "rdp-password-spray", 40, 14, 3, "windows-default", ["native:evtx-xml", "native:zeek-tsv", "native:syslog-file"], [], ["nights=3"]),
        Make("max-size", "largest run", "The largest supported run: 60 employees for 30 days (about 200 MB)", "rdp-password-spray", 60, 30, 3, null, ["native:evtx-xml", "native:zeek-tsv", "native:syslog-file"], [], []),
    ];

    public static bool IsValidName(string name) => name.Length is > 0 and <= 40 && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-') && name[0] != '-';

    public static ImmutableArray<Preset> All(string dataDirectory) => [.. BuiltIn, .. LoadUser(dataDirectory)];

    public static ImmutableArray<Preset> LoadUser(string dataDirectory)
    {
        string path = Path.Combine(dataDirectory, FileName);
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            return [.. document.RootElement.GetProperty("presets").EnumerateArray().Select(Read).OrderBy(p => p.Name, StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The presets file is damaged: " + path, ex);
        }
    }

    public static void SaveUser(string dataDirectory, IEnumerable<Preset> presets)
    {
        Directory.CreateDirectory(dataDirectory);
        string path = Path.Combine(dataDirectory, FileName);
        string temporary = path + ".tmp";
        using (FileStream stream = File.Create(temporary))
        using (var j = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            j.WriteStartObject();
            j.WriteString("format", "veyra.presets/1");
            j.WriteStartArray("presets");
            foreach (Preset p in presets.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                Write(j, p);
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }

        File.Move(temporary, path, overwrite: true);
    }

    public static void Write(Utf8JsonWriter j, Preset p)
    {
        j.WriteStartObject();
        j.WriteString("name", p.Name);
        j.WriteString("purpose", p.Purpose);
        j.WriteString("description", p.Description);
        j.WriteString("scenario", p.Scenario);
        j.WriteNumber("employees", p.Employees);
        j.WriteNumber("days", p.Days);
        j.WriteNumber("warmUpDays", p.WarmUpDays);
        if (p.Posture is not null)
        {
            j.WriteString("posture", p.Posture);
        }

        WriteList(j, "exports", p.Exports);
        WriteList(j, "bundles", p.Bundles);
        WriteList(j, "parameters", p.Parameters);
        if (p.Seed is { } seed)
        {
            j.WriteNumber("seed", seed);
        }

        j.WriteBoolean("builtIn", p.BuiltIn);
        j.WriteEndObject();
    }

    private static Preset Make(string name, string purpose, string description, string scenario, int employees, int days, int warmUpDays, string? posture, ImmutableArray<string> exports, ImmutableArray<string> bundles, ImmutableArray<string> parameters)
        => new(name, purpose, description, scenario, employees, days, warmUpDays, posture, exports, bundles, parameters, null, true);

    private static void WriteList(Utf8JsonWriter j, string name, ImmutableArray<string> values)
    {
        j.WriteStartArray(name);
        foreach (string value in values)
        {
            j.WriteStringValue(value);
        }

        j.WriteEndArray();
    }

    private static Preset Read(JsonElement e) => new(
        e.GetProperty("name").GetString()!,
        e.TryGetProperty("purpose", out JsonElement purpose) ? purpose.GetString()! : "saved",
        e.GetProperty("description").GetString()!,
        e.GetProperty("scenario").GetString()!,
        e.GetProperty("employees").GetInt32(),
        e.GetProperty("days").GetInt32(),
        e.GetProperty("warmUpDays").GetInt32(),
        e.TryGetProperty("posture", out JsonElement posture) ? posture.GetString() : null,
        ReadList(e, "exports"),
        ReadList(e, "bundles"),
        ReadList(e, "parameters"),
        e.TryGetProperty("seed", out JsonElement seed) ? seed.GetUInt64() : null,
        false);

    private static ImmutableArray<string> ReadList(JsonElement e, string name) => [.. e.GetProperty(name).EnumerateArray().Select(v => v.GetString()!)];
}
