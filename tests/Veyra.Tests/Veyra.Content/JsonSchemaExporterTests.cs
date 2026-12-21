using System.Text.Json;
using AwesomeAssertions;
using Veyra.Content.Schema;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class JsonSchemaExporterTests
{
    [Fact]
    public void ExportEnvelope_ProducesValidDraft202012SchemaWithLfLineEndings()
    {
        JsonSchemaDefinition definition = new(
            "https://veyra.invalid/schemas/content-pack.schema.json",
            "ContentPack",
            "Content Pack Manifest",
            "Manifest describing a Veyra content pack.");

        string json = JsonSchemaExporter.ExportEnvelope(definition);

        json.Should().NotContain("\r");
        using var doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        root.GetProperty("$schema").GetString().Should().Be(JsonSchemaExporter.Draft202012Uri);
        root.GetProperty("$id").GetString().Should().Be(definition.SchemaId);
        root.GetProperty("title").GetString().Should().Be(definition.Title);
        root.GetProperty("description").GetString().Should().Be(definition.Description);
        root.GetProperty("type").GetString().Should().Be("object");
        root.GetProperty("additionalProperties").GetBoolean().Should().BeFalse();
        root.GetProperty("properties").GetProperty("apiVersion").GetProperty("const").GetString().Should().Be("veyra/v1");
        root.GetProperty("properties").GetProperty("kind").GetProperty("const").GetString().Should().Be("ContentPack");
    }
}
