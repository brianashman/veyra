using System.Text.Json.Serialization;

namespace Veyra.Content.Locking;

/// <summary>
/// Source-generated JSON serialization context for <c>Veyra.Content</c> (ADR-0010, A-1).
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = false)]
[JsonSerializable(typeof(ContentLock))]
[JsonSerializable(typeof(ContentLockPack))]
[JsonSerializable(typeof(ContentLockItems))]
internal sealed partial class ContentJsonContext : JsonSerializerContext
{
}
