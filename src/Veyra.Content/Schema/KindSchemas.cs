using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Veyra.Content.Schema;

/// <summary>The JSON Schemas of the content kinds (content packs §5) and of the <c>veyra.cli/1</c> output envelope, exported by <c>veyra content schema export</c>.</summary>
public static class KindSchemas
{
    private const string BaseUri = "https://schemas.veyra.invalid/v1/";

    private static readonly JsonWriterOptions _options = new() { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.Default };

    private static readonly (string Kind, string[] Required, string[] Optional)[] _kinds =
    [
        ("ContentPack", ["requires"], ["dependencies", "overrides", "attributions", "locales"]),
        ("Dataset", ["file", "columns", "provenance"], ["weightColumn", "limits", "semantic"]),
        ("MisconfigurationCatalog", ["entries"], []),
        ("TimeZoneCatalog", ["zones"], []),
        ("HolidayCalendar", ["region", "holidays"], []),
        ("Catalog", ["type"], ["horizon", "entries", "allowedDomains", "deniedTools", "deniedBrands", "deniedCloudAccounts", "testCardNumbers"]),
        ("AttackCatalog", ["version", "techniques"], ["attribution"]),
        ("ActivityProfile", ["activity"], ["grammars", "distributions", "text"]),
        ("Grammar", ["start", "rules"], []),
        ("TemplateSet", ["outputFormat", "slots", "templates"], ["minimumDistinct3GramRatio"]),
        ("PlatformProfile", ["family", "ephemeralPorts", "clock", "lsassProcessId", "images", "lineage"], []),
        ("SensorProfile", ["source"], ["audit", "events"]),
        ("SensorPosture", ["deployments"], []),
        ("BehaviorProfile", ["base"], ["presence", "day", "web", "errors", "launches", "scanner", "lookups", "reboot"]),
        ("EnvironmentBlueprint", ["industry", "size", "site", "naming", "platform", "hosts", "network", "datasets", "misconfigurations", "behaviors", "sensorPosture"], []),
        ("Scenario", ["family", "difficulty", "objectives", "narrative", "attack", "compatibility", "bindings", "timeline", "expectations", "detections", "tests", "benignTwin"], ["parameters", "worldModifications", "noise"]),
        ("QuestionSet", ["questions"], ["scoring"]),
        ("AnswerKey", ["answers"], ["timeline", "instructorNotes"]),
    ];

    /// <summary>Gets the kinds that have a schema.</summary>
    public static ImmutableArray<string> Kinds { get; } = [.. _kinds.Select(k => k.Kind)];

    /// <summary>Gets the required and optional <c>spec</c> keys of a kind.</summary>
    /// <param name="kind">The content kind.</param>
    /// <returns>The keys, or null for an unknown kind.</returns>
    public static (ImmutableArray<string> Required, ImmutableArray<string> Optional)? SpecKeys(string kind)
    {
        foreach ((string k, string[] required, string[] optional) in _kinds)
        {
            if (k == kind)
            {
                return ([.. required], [.. optional]);
            }
        }

        return null;
    }

    /// <summary>Exports the schema of one content kind.</summary>
    /// <param name="kind">The content kind.</param>
    /// <returns>The JSON Schema text (LF line endings).</returns>
    public static string Export(string kind)
    {
        (ImmutableArray<string> required, ImmutableArray<string> optional) = SpecKeys(kind) ?? throw new ArgumentException("Unknown content kind: " + kind, nameof(kind));
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, _options))
        {
            writer.WriteStartObject();
            writer.WriteString("$schema", JsonSchemaExporter.Draft202012Uri);
            writer.WriteString("$id", BaseUri + KebabCase(kind) + ".json");
            writer.WriteString("title", kind);
            writer.WriteString("description", $"A {kind} document of a Veyra content pack (apiVersion veyra/v1). Files use the restricted YAML profile or JSON with the same structure.");
            writer.WriteString("type", "object");
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteStartArray("required");
            foreach (string name in new[] { "apiVersion", "kind", "metadata", "spec" })
            {
                writer.WriteStringValue(name);
            }

            writer.WriteEndArray();
            writer.WriteStartObject("properties");
            writer.WriteStartObject("apiVersion");
            writer.WriteString("const", "veyra/v1");
            writer.WriteEndObject();
            writer.WriteStartObject("kind");
            writer.WriteString("const", kind);
            writer.WriteEndObject();
            writer.WriteStartObject("metadata");
            writer.WriteString("type", "object");
            writer.WriteStartArray("required");
            writer.WriteStringValue("id");
            writer.WriteEndArray();
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteStartObject("properties");
            writer.WriteStartObject("id");
            writer.WriteString("type", "string");
            writer.WriteString("pattern", "^[a-z0-9]+(\\.[a-z0-9-]+)+(/[A-Za-z0-9._/-]+)?$");
            writer.WriteEndObject();
            foreach (string name in new[] { "description", "title", "version", "scenario", "summary", "license" })
            {
                writer.WriteStartObject(name);
                writer.WriteString("type", "string");
                writer.WriteEndObject();
            }

            foreach (string name in new[] { "tags", "authors" })
            {
                writer.WriteStartObject(name);
                writer.WriteString("type", "array");
                writer.WriteStartObject("items");
                writer.WriteString("type", "string");
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteStartObject("spec");
            writer.WriteString("type", "object");
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteStartArray("required");
            foreach (string name in required)
            {
                writer.WriteStringValue(name);
            }

            writer.WriteEndArray();
            writer.WriteStartObject("properties");
            foreach (string name in required.Concat(optional))
            {
                writer.WriteStartObject(name);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    /// <summary>Exports the schema of the <c>veyra.cli/1</c> JSON output envelope.</summary>
    /// <returns>The JSON Schema text (LF line endings).</returns>
    public static string ExportCliEnvelope()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, _options))
        {
            writer.WriteStartObject();
            writer.WriteString("$schema", JsonSchemaExporter.Draft202012Uri);
            writer.WriteString("$id", BaseUri + "cli-envelope.json");
            writer.WriteString("title", "veyra.cli/1 output envelope");
            writer.WriteString("description", "The only document on standard output with --output json. Additive changes only within veyra.cli/1.");
            writer.WriteString("type", "object");
            writer.WriteStartArray("required");
            foreach (string name in new[] { "schema", "command", "ok", "data", "diagnostics" })
            {
                writer.WriteStringValue(name);
            }

            writer.WriteEndArray();
            writer.WriteStartObject("properties");
            writer.WriteStartObject("schema");
            writer.WriteString("const", "veyra.cli/1");
            writer.WriteEndObject();
            writer.WriteStartObject("command");
            writer.WriteString("type", "string");
            writer.WriteEndObject();
            writer.WriteStartObject("ok");
            writer.WriteString("type", "boolean");
            writer.WriteEndObject();
            writer.WriteStartObject("data");
            writer.WriteString("type", "object");
            writer.WriteEndObject();
            writer.WriteStartObject("diagnostics");
            writer.WriteString("type", "array");
            writer.WriteStartObject("items");
            writer.WriteString("type", "object");
            writer.WriteStartArray("required");
            foreach (string name in new[] { "code", "severity", "message" })
            {
                writer.WriteStringValue(name);
            }

            writer.WriteEndArray();
            writer.WriteStartObject("properties");
            writer.WriteStartObject("code");
            writer.WriteString("type", "string");
            writer.WriteString("pattern", "^VY[0-9]{4}$");
            writer.WriteEndObject();
            writer.WriteStartObject("severity");
            writer.WriteStartArray("enum");
            foreach (string name in new[] { "info", "warning", "error" })
            {
                writer.WriteStringValue(name);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteStartObject("message");
            writer.WriteString("type", "string");
            writer.WriteEndObject();
            writer.WriteStartObject("help");
            writer.WriteString("type", "string");
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    /// <summary>The file name of a kind's schema.</summary>
    /// <param name="kind">The content kind.</param>
    /// <returns>For example <c>environment-blueprint.json</c>.</returns>
    public static string FileName(string kind) => KebabCase(kind) + ".json";

    private static string KebabCase(string pascal)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < pascal.Length; i++)
        {
            if (char.IsUpper(pascal[i]) && i > 0)
            {
                builder.Append('-');
            }

            builder.Append(char.ToLowerInvariant(pascal[i]));
        }

        return builder.ToString();
    }
}
