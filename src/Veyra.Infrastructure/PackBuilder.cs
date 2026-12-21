using System;
using System.IO;
using System.IO.Compression;
using Veyra.Content;

namespace Veyra.Infrastructure;

/// <summary>Builds a <c>.veyrapack</c> from a folder: a ZIP with sorted entries and fixed timestamps. The pack digest never depends on archive metadata (content packs §4.3).</summary>
public static class PackBuilder
{
    private static readonly DateTimeOffset _stamp = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Writes the archive.</summary>
    /// <param name="folder">The pack folder.</param>
    /// <param name="archivePath">The archive to create. It must not exist.</param>
    /// <returns>The number of files packed.</returns>
    public static int Build(string folder, string archivePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(archivePath);
        var source = new FolderContentSource(folder);
        using FileStream output = new(archivePath, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        int count = 0;
        foreach (ContentFileInfo file in source.ListFiles())
        {
            ZipArchiveEntry entry = zip.CreateEntry(file.RelativePath, CompressionLevel.Optimal);
            entry.LastWriteTime = _stamp;
            using Stream target = entry.Open();
            using Stream input = source.OpenRead(file.RelativePath);
            input.CopyTo(target);
            count++;
        }

        return count;
    }
}
