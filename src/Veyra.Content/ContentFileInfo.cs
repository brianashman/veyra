namespace Veyra.Content;

/// <summary>
/// Describes a single file exposed by an <see cref="IContentSource"/>.
/// </summary>
/// <param name="RelativePath">Normalized relative path using forward slashes (<c>/</c>).</param>
/// <param name="SizeBytes">Uncompressed file size in bytes.</param>
public sealed record ContentFileInfo(string RelativePath, long SizeBytes);
