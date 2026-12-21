using System;
using System.Collections.Generic;
using System.IO;
using Veyra.Content;

namespace Veyra.Infrastructure;

/// <summary>A content pack stored as a folder. Symbolic links and reparse points are skipped and reported by omission, never followed.</summary>
public sealed class FolderContentSource : IContentSource
{
    private readonly string _root;
    private readonly List<ContentFileInfo> _files = [];

    /// <summary>Initializes a source and indexes the folder.</summary>
    /// <param name="root">The pack folder.</param>
    public FolderContentSource(string root)
    {
        _root = Path.GetFullPath(root);
        foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            _files.Add(new ContentFileInfo(Path.GetRelativePath(_root, file).Replace(Path.DirectorySeparatorChar, '/'), info.Length));
        }

        _files.Sort((a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
    }

    /// <inheritdoc />
    public string DisplayName => _root;

    /// <inheritdoc />
    public IReadOnlyList<ContentFileInfo> ListFiles() => _files;

    /// <inheritdoc />
    public Stream OpenRead(string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        string full = Path.GetFullPath(Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(_root, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("The path leaves the pack folder: " + relativePath);
        }

        return File.OpenRead(full);
    }
}
