using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Veyra.Content.Catalog;

/// <summary>The built-in <c>veyra.core</c> pack embedded in this assembly as resources.</summary>
public sealed class EmbeddedContentSource : IContentSource
{
    private readonly Assembly _assembly = typeof(EmbeddedContentSource).Assembly;
    private readonly List<ContentFileInfo> _files = [];

    /// <summary>Initializes the source and indexes the embedded files.</summary>
    public EmbeddedContentSource()
    {
        foreach (string name in _assembly.GetManifestResourceNames())
        {
            if (name.EndsWith(".resources", StringComparison.Ordinal) || name.StartsWith("FxResources", StringComparison.Ordinal))
            {
                continue;
            }

            using Stream stream = _assembly.GetManifestResourceStream(name)!;
            _files.Add(new ContentFileInfo(name, stream.Length));
        }

        _files.Sort((a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
    }

    /// <inheritdoc />
    public string DisplayName => "builtin:veyra.core";

    /// <inheritdoc />
    public IReadOnlyList<ContentFileInfo> ListFiles() => _files;

    /// <inheritdoc />
    public Stream OpenRead(string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        return _assembly.GetManifestResourceStream(relativePath) ?? throw new FileNotFoundException("Not part of the built-in pack: " + relativePath);
    }
}
