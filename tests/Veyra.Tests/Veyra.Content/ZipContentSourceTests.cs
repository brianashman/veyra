using System.IO;
using System.IO.Compression;
using System.Text;
using AwesomeAssertions;
using Veyra.Content;
using Veyra.Content.Reading;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class ZipContentSourceTests
{
    [Fact]
    public void Open_ValidArchive_ListsAndReadsFiles()
    {
        using MemoryStream zipStream = BuildZip(archive =>
        {
            WriteEntry(archive, "pack.yaml", "apiVersion: veyra/v1\n");
            WriteEntry(archive, "blueprints/small.yaml", "kind: EnvironmentBlueprint\n");
            archive.CreateEntry("blueprints/");
        });

        ZipContentSourceOpenResult result = ZipContentSource.Open(zipStream, "valid.veyrapack");

        result.IsSuccess.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
        using ZipContentSource source = result.Source!;
        source.ListFiles().Should().HaveCount(2);
        source.ListFiles()[0].RelativePath.Should().Be("blueprints/small.yaml");
        source.ListFiles()[1].RelativePath.Should().Be("pack.yaml");

        using Stream fileStream = source.OpenRead("pack.yaml");
        using StreamReader reader = new(fileStream, Encoding.UTF8);
        reader.ReadToEnd().Should().Be("apiVersion: veyra/v1\n");
    }

    [Fact]
    public void Open_InvalidZipBytes_ReportsArchiveInvalid()
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes("not a zip archive"));

        ZipContentSourceOpenResult result = ZipContentSource.Open(stream, "corrupt.veyrapack");

        result.IsSuccess.Should().BeFalse();
        result.Source.Should().BeNull();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.ArchiveInvalid);
    }

    [Theory]
    [InlineData("../escape.yaml", ContentDiagnosticCodes.PathTraversal)]
    [InlineData("a/../../escape.yaml", ContentDiagnosticCodes.PathTraversal)]
    [InlineData("/etc/passwd", ContentDiagnosticCodes.PathAbsolute)]
    [InlineData("C:/windows/win.ini", ContentDiagnosticCodes.PathAbsolute)]
    [InlineData("blueprints/CON.yaml", ContentDiagnosticCodes.PathDeviceName)]
    [InlineData("NUL", ContentDiagnosticCodes.PathDeviceName)]
    [InlineData("COM1.txt", ContentDiagnosticCodes.PathDeviceName)]
    [InlineData("LPT9.yaml", ContentDiagnosticCodes.PathDeviceName)]
    public void Open_MaliciousEntryPath_IsRejected(string entryName, string expectedCode)
    {
        using MemoryStream zipStream = BuildZip(archive =>
        {
            WriteEntry(archive, entryName, "bad: true\n");
        });

        ZipContentSourceOpenResult result = ZipContentSource.Open(zipStream, "evil.veyrapack");

        result.IsSuccess.Should().BeFalse();
        result.Source.Should().BeNull();
        result.Diagnostics.Should().Contain(d => d.Code == expectedCode);
    }

    [Fact]
    public void Open_SymlinkEntry_IsRejected()
    {
        using MemoryStream zipStream = BuildZip(archive =>
        {
            ZipArchiveEntry entry = archive.CreateEntry("link.yaml");
            // POSIX S_IFLNK (0xA000) | 0777 stored in high 16 bits of external attributes.
            entry.ExternalAttributes = unchecked((int)(0xA1FFu << 16));
            using StreamWriter writer = new(entry.Open(), Encoding.UTF8);
            writer.Write("/etc/passwd");
        });

        ZipContentSourceOpenResult result = ZipContentSource.Open(zipStream, "symlink.veyrapack");

        result.IsSuccess.Should().BeFalse();
        result.Source.Should().BeNull();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.ArchiveSymlinkForbidden);
    }

    [Fact]
    public void Open_ExceedingEntryCountLimit_IsRejected()
    {
        using MemoryStream zipStream = BuildZip(archive =>
        {
            WriteEntry(archive, "a.yaml", "a: 1\n");
            WriteEntry(archive, "b.yaml", "b: 2\n");
            WriteEntry(archive, "c.yaml", "c: 3\n");
        });

        ContentLimits limits = ContentLimits.Default with { MaxArchiveEntries = 2 };
        ZipContentSourceOpenResult result = ZipContentSource.Open(zipStream, "many.veyrapack", limits);

        result.IsSuccess.Should().BeFalse();
        result.Source.Should().BeNull();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.ArchiveEntryLimitExceeded);
    }

    [Fact]
    public void Open_CompressionRatioBomb_IsRejected()
    {
        using MemoryStream zipStream = BuildZip(archive =>
        {
            ZipArchiveEntry entry = archive.CreateEntry("bomb.yaml", CompressionLevel.SmallestSize);
            using Stream stream = entry.Open();
            byte[] zeros = new byte[200_000];
            stream.Write(zeros, 0, zeros.Length);
        });

        ZipContentSourceOpenResult result = ZipContentSource.Open(zipStream, "bomb.veyrapack");

        result.IsSuccess.Should().BeFalse();
        result.Source.Should().BeNull();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.ArchiveCompressionRatioExceeded);
    }

    [Fact]
    public void Open_UncompressedSizeLimit_IsRejected()
    {
        using MemoryStream zipStream = BuildZip(archive =>
        {
            WriteEntry(archive, "a.yaml", new string('x', 60));
            WriteEntry(archive, "b.yaml", new string('y', 60));
        });

        ContentLimits limits = ContentLimits.Default with { MaxPackUncompressedBytes = 100 };
        ZipContentSourceOpenResult result = ZipContentSource.Open(zipStream, "big.veyrapack", limits);

        result.IsSuccess.Should().BeFalse();
        result.Source.Should().BeNull();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.ArchiveSizeLimitExceeded);
    }

    [Fact]
    public void Open_DuplicateEntry_IsRejected()
    {
        using MemoryStream zipStream = BuildZip(archive =>
        {
            WriteEntry(archive, "pack.yaml", "first: 1\n");
            WriteEntry(archive, "pack.yaml", "second: 2\n");
        });

        ZipContentSourceOpenResult result = ZipContentSource.Open(zipStream, "dup.veyrapack");

        result.IsSuccess.Should().BeFalse();
        result.Source.Should().BeNull();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.ArchiveDuplicateEntry);
    }

    private static MemoryStream BuildZip(System.Action<ZipArchive> populate)
    {
        MemoryStream stream = new();
        using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            populate(archive);
        }

        stream.Position = 0;
        return stream;
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }
}
