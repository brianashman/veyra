using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Veyra.Content;

namespace Veyra.Tests.Veyra.Content;

internal sealed class MemoryContentSource : IContentSource
{
    private readonly Dictionary<string, byte[]> _files;
    private readonly IReadOnlyList<ContentFileInfo> _fileList;

    public MemoryContentSource(string displayName, IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        DisplayName = displayName;
        _files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        List<ContentFileInfo> list = [];

        foreach (KeyValuePair<string, byte[]> pair in files)
        {
            _files.Add(pair.Key, pair.Value);
            list.Add(new ContentFileInfo(pair.Key, pair.Value.LongLength));
        }

        list.Sort(static (a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
        _fileList = list;
    }

    public string DisplayName { get; }

    public IReadOnlyList<ContentFileInfo> ListFiles() => _fileList;

    public Stream OpenRead(string relativePath)
    {
        if (!_files.TryGetValue(relativePath, out byte[]? data))
        {
            throw new FileNotFoundException($"Missing file '{relativePath}'.", relativePath);
        }

        return new MemoryStream(data, writable: false);
    }

    public static MemoryContentSource FromUtf8(string displayName, params (string Path, string Content)[] files)
    {
        List<KeyValuePair<string, byte[]>> pairs = new(files.Length);
        for (int i = 0; i < files.Length; i++)
        {
            pairs.Add(new KeyValuePair<string, byte[]>(files[i].Path, Encoding.UTF8.GetBytes(files[i].Content)));
        }

        return new MemoryContentSource(displayName, pairs);
    }
}
