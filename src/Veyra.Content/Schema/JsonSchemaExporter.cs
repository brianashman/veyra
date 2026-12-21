using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Veyra.Content.Schema;

/// <summary>
/// Metadata describing a content kind for JSON Schema 2020-12 envelope export.
/// </summary>
/// <param name="SchemaId">Canonical <c>$id</c> URI for the exported schema.</param>
/// <param name="Kind">Content kind name (for example <c>ContentPack</c> or <c>EnvironmentBlueprint</c>).</param>
/// <param name="Title">Human-readable schema title.</param>
/// <param name="Description">Human-readable schema description.</param>
/// <param name="ApiVersion">Content API version constant (defaults to <see cref="JsonSchemaExporter.DefaultApiVersion"/>).</param>
public sealed record JsonSchemaDefinition(
    string SchemaId,
    string Kind,
    string Title,
    string Description,
    string ApiVersion = JsonSchemaExporter.DefaultApiVersion);

/// <summary>
/// Emits JSON Schema 2020-12 envelopes using <see cref="Utf8JsonWriter"/> with zero reflection
/// (ADR-0010, ADR-0011).
/// </summary>
public static class JsonSchemaExporter
{
    /// <summary>The JSON Schema Draft 2020-12 meta-schema URI.</summary>
    public const string Draft202012Uri = "https://json-schema.org/draft/2020-12/schema";

    /// <summary>The default Veyra content API version string.</summary>
    public const string DefaultApiVersion = "veyra/v1";

    private static readonly JsonWriterOptions _indentedLfWriterOptions = new()
    {
        Indented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.Default,
    };

    /// <summary>
    /// Exports a JSON Schema 2020-12 envelope document as UTF-8 JSON with LF line endings.
    /// </summary>
    /// <param name="definition">The schema metadata definition.</param>
    /// <returns>The JSON Schema string.</returns>
    public static string ExportEnvelope(JsonSchemaDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, _indentedLfWriterOptions))
        {
            WriteEnvelope(writer, definition);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Writes a JSON Schema 2020-12 envelope document to <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The target JSON writer.</param>
    /// <param name="definition">The schema metadata definition.</param>
    public static void WriteEnvelope(Utf8JsonWriter writer, JsonSchemaDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.SchemaId);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Description);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.ApiVersion);

        writer.WriteStartObject();
        writer.WriteString("$schema", Draft202012Uri);
        writer.WriteString("$id", definition.SchemaId);
        writer.WriteString("title", definition.Title);
        writer.WriteString("description", definition.Description);
        writer.WriteString("type", "object");
        writer.WriteBoolean("additionalProperties", false);

        writer.WriteStartArray("required");
        writer.WriteStringValue("apiVersion");
        writer.WriteStringValue("kind");
        writer.WriteStringValue("metadata");
        writer.WriteStringValue("spec");
        writer.WriteEndArray();

        writer.WriteStartObject("properties");

        writer.WriteStartObject("apiVersion");
        writer.WriteString("const", definition.ApiVersion);
        writer.WriteEndObject();

        writer.WriteStartObject("kind");
        writer.WriteString("const", definition.Kind);
        writer.WriteEndObject();

        writer.WriteStartObject("metadata");
        writer.WriteString("type", "object");
        writer.WriteEndObject();

        writer.WriteStartObject("spec");
        writer.WriteString("type", "object");
        writer.WriteEndObject();

        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}
