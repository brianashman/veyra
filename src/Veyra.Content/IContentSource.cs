using System.Collections.Generic;
using System.IO;

namespace Veyra.Content;

/// <summary>
/// A source of pack files (folder, archive, or embedded resources).
/// </summary>
public interface IContentSource
{
    /// <summary>Gets a description of the source for diagnostics, for example a folder or archive name.</summary>
    string DisplayName { get; }

    /// <summary>Lists files with their relative paths (forward slashes) and sizes.</summary>
    /// <returns>The list of files exposed by this source.</returns>
    IReadOnlyList<ContentFileInfo> ListFiles();

    /// <summary>Opens a file for reading.</summary>
    /// <param name="relativePath">The relative path using forward slashes (<c>/</c>).</param>
    /// <returns>A readable stream for the file contents.</returns>
    Stream OpenRead(string relativePath);
}
